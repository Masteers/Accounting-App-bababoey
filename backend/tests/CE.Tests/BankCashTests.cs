using CE.Infrastructure.BankCash;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Tests;

[Collection("pg")]
public class BankCashTests(PostgresFixture pg)
{
    private static DateOnly D(int m, int d) => new(2026, m, d);

    private sealed record Ctx(Books B, BankCashService Svc, BankCashReports Rep, Guid Bank, Guid Client, Guid Supplier);

    private static async Task<Ctx> SetupAsync(TestDb t)
    {
        var b = await Books.CreateAsync(t);
        var bank = await b.NewAnalyticAsync("bank_account", "Cont curent MDL");
        var client = await b.NewAnalyticAsync("counterparty", "Client SRL");
        var supplier = await b.NewAnalyticAsync("counterparty", "Furnizor SRL");
        return new Ctx(b, new BankCashService(t.Db, b.S), new BankCashReports(t.Db, b.S), bank.Id, client.Id, supplier.Id);
    }

    private static BankStatement Statement(Ctx x, DateOnly date, params BankLine[] lines) => new()
    {
        Header = new DocumentHeader { CompanyId = x.B.CompanyId, DocDate = date }, BankAccountId = x.B.A("242.1"), BankItemId = x.Bank, Lines = [.. lines],
    };

    private static CashOrder Cash(Ctx x, bool receipt, DateOnly date, string corr, decimal amount, Guid? sc1 = null, string person = "Ion Popescu") => new()
    {
        Header = new DocumentHeader { CompanyId = x.B.CompanyId, DocDate = date, DocType = receipt ? DocumentTypes.CashReceipt : DocumentTypes.CashPayment },
        CashAccountId = x.B.A("241.1"), CorrAccountId = x.B.A(corr), Subconto = [sc1, null, null], Amount = amount, Person = person, Basis = "test",
    };

    [Fact]
    public async Task Bank_and_cash_documents_post_and_reports_agree()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var x = await SetupAsync(t);
        var co = x.B.CompanyId;

        var st = await x.Svc.SaveBankStatementAsync(Statement(x, D(3, 2),
            new BankLine { Direction = 1, CorrAccountId = x.B.A("221.1"), Subconto = [x.Client, null, null], Amount = 5000, PaymentNo = "17" },
            new BankLine { Direction = -1, CorrAccountId = x.B.A("521.1"), Subconto = [x.Supplier, null, null], Amount = 1200 }), post: true);
        Assert.Equal(DocumentStatus.Posted, st.Header.Status);
        Assert.Equal("000001", st.Header.Number);
        Assert.Equal(3800m, await x.Svc.BalanceAtAsync(co, x.B.A("242.1"), x.Bank, D(3, 3)));
        Assert.Equal(0m, await x.Svc.BalanceAtAsync(co, x.B.A("242.1"), Guid.NewGuid(), D(3, 3)));   // alt cont bancar

        // retragere numerar în casă, apoi plată furnizorului
        var r = await x.Svc.SaveCashOrderAsync(Cash(x, true, D(3, 2), "242.1", 1000, x.Bank, "Casier"), post: true);
        Assert.Equal("000001", r.Header.Number);
        var p = await x.Svc.SaveCashOrderAsync(Cash(x, false, D(3, 2), "521.1", 500, x.Supplier), post: true);
        Assert.Equal("000001", p.Header.Number);   // numerotare separată pentru plăți
        Assert.Equal(500m, await x.Svc.BalanceAtAsync(co, x.B.A("241.1"), null, D(3, 3)));

        // plată peste sold: refuzată, nimic salvat
        var ex = await Assert.ThrowsAsync<DomainException>(() => x.Svc.SaveCashOrderAsync(Cash(x, false, D(3, 2), "521.1", 800, x.Supplier), post: true));
        Assert.Contains("Sold insuficient", ex.Message);
        await using (var c = await t.Db.OpenAsync())
            Assert.Equal(1, await c.ExecuteScalarAsync<int>("select count(*) from doc.document where doc_type='cash_payment'"));

        var book = await x.Rep.CashBookAsync(co, x.B.A("241"), D(3, 1), D(3, 31));
        Assert.Equal(4, book.Count);
        Assert.Equal((1000m, 0m), (book[1].Receipt, book[1].Payment));
        Assert.Equal("DI 000001", book[1].Number);
        Assert.Equal("Casier", book[1].Person);
        Assert.Equal((1000m, 500m), (book[3].Receipt, book[3].Payment));

        var act = await x.Rep.ReconciliationActAsync(co, x.Supplier, D(3, 1), D(3, 31));
        Assert.Equal(2, act.Rows.Count);
        Assert.Equal((0m, 1700m, 0m, 1700m), (act.Opening, act.TurnoverDt, act.TurnoverCt, act.Closing));
        var actClient = await x.Rep.ReconciliationActAsync(co, x.Client, D(3, 1), D(3, 31));
        Assert.Equal(-5000m, actClient.Closing);
        var actApril = await x.Rep.ReconciliationActAsync(co, x.Supplier, D(4, 1), D(4, 30));
        Assert.Equal(1700m, actApril.Opening);

        var sb = await x.Rep.SubcontoBalanceAsync(co, x.B.A("521"), 1, D(3, 1), D(3, 31));
        Assert.Equal(-1700m, Assert.Single(sb.Rows).ClosingCt);   // pasiv cu sold debitor (avans dat) → minus în Ct
        Assert.Equal("Furnizor SRL", sb.Rows[0].Name);

        // modificarea extrasului contabilizat: doar cu recontabilizare
        st.Lines[0].Amount = 5100;
        await Assert.ThrowsAsync<DomainException>(() => x.Svc.SaveBankStatementAsync(st, post: false));
        st = await x.Svc.SaveBankStatementAsync(st, post: true);
        Assert.Equal(2900m, await x.Svc.BalanceAtAsync(co, x.B.A("242.1"), x.Bank, D(3, 3)));   // 5100 − 1200 − 1000 (retragerea în casă)
        Assert.Equal(0, await x.B.Posting.RecalculateTurnoverAsync(co));

        await using (var c = await t.Db.OpenAsync())
            await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("update doc.cash_order set amount = 1"));
    }

    [Fact]
    public async Task Currency_statement_converts_at_rate()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var x = await SetupAsync(t);
        var doc = Statement(x, D(3, 5), new BankLine { Direction = 1, CorrAccountId = x.B.A("221.2"), Subconto = [x.Client, null, null], CurrencyAmount = 100 });
        doc.BankAccountId = x.B.A("243.1");
        await Assert.ThrowsAsync<ValidationException>(() => x.Svc.SaveBankStatementAsync(doc, post: true));   // lipsesc valuta și cursul
        doc.CurrencyCode = "EUR";
        doc.Rate = 20.1312m;
        var saved = await x.Svc.SaveBankStatementAsync(doc, post: true);
        Assert.Equal(2013.12m, saved.Lines[0].Amount);
        var j = await x.B.Reports.EntryJournalAsync(x.B.CompanyId, D(3, 1), D(3, 31));
        Assert.Equal(("EUR", 100m, 2013.12m), (Assert.Single(j).CurrencyCode, j[0].CurrencyAmount, j[0].Amount));
    }

    [Fact]
    public async Task Payment_order_validation_and_save()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var x = await SetupAsync(t);
        var po = new PaymentOrder
        {
            Header = new DocumentHeader { CompanyId = x.B.CompanyId, DocDate = D(3, 10) }, PayerBankItemId = x.Bank,
            BeneficiaryId = x.Supplier, BeneficiaryName = "Furnizor SRL", Amount = 1200, VatAmount = 200, Purpose = "Plata pentru marfă",
        };
        var ex = await Assert.ThrowsAsync<ValidationException>(() => x.Svc.SavePaymentOrderAsync(po));
        Assert.Contains(ex.Errors, e => e.Contains("IBAN"));
        po.BeneficiaryIban = "md24 ag00 0225 1000 1310 4168";
        var saved = await x.Svc.SavePaymentOrderAsync(po);
        Assert.Equal("MD24AG000225100013104168", saved.BeneficiaryIban);
        Assert.Equal(DocumentStatus.Draft, saved.Header.Status);
        Assert.Equal("O mie două sute de lei 00 bani", AmountInWords.Lei(saved.Amount));
    }
}
