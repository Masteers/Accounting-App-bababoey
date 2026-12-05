using CE.Infrastructure.Accounting;
using CE.Infrastructure.BankCash;
using CE.Infrastructure.Services;
using CE.Infrastructure.Stock;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Documents;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Scenariul contabil complet al unei luni, pe date de test (nu provin din bazele 1C):
/// achiziție → stoc, vânzare → ieșire din stoc, încasări și plăți prin bancă și casă, solduri, jurnale,
/// anularea și recontabilizarea fără dublarea efectelor, apoi cazurile de eroare.
/// </summary>
[Collection("pg")]
public class ScenarioTests(PostgresFixture pg)
{
    private static DateOnly D(int d) => new(2026, 5, d);

    [Fact]
    public async Task Month_of_purchases_sales_bank_and_cash_is_consistent_end_to_end()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var co = b.CompanyId;
        var companies = new CompanyService(t.Db, b.S);
        var company = await companies.GetAsync(co);
        company.IsVatPayer = true; company.VatCode = "1234567";
        await companies.SaveAsync(company);
        var stock = new StockService(t.Db, b.S);
        var money = new BankCashService(t.Db, b.S);
        var journal = new DocumentJournal(t.Db, b.S);
        var item = (await b.NewAnalyticAsync("item", "Marfa test")).Id;
        var depot = (await b.NewAnalyticAsync("accountable", "Depozit test")).Id;
        var supplier = (await b.NewAnalyticAsync("counterparty", "Furnizor test")).Id;
        var client = (await b.NewAnalyticAsync("counterparty", "Client test")).Id;
        var bank = (await b.NewAnalyticAsync("bank_account", "Cont curent test")).Id;

        StockDocument Doc(string type, DateOnly date, Guid partner, string settle, params StockLine[] lines) => new()
        {
            Header = new DocumentHeader { CompanyId = co, DocType = type, DocDate = date }, CounterpartyId = partner, WarehouseId = depot,
            SettlementAccountId = b.A(settle), VatAccountId = b.A("534.4"), Lines = [.. lines],
        };
        async Task<(decimal Q, decimal A)> Stock() => await stock.BalanceAsync(co, b.A("217.1"), item, depot, D(31));
        async Task<decimal> Bal(string acc, Guid? sc = null) => await money.BalanceAtAsync(co, b.A(acc), sc, D(31));
        async Task<int> Entries(Guid doc)
        {
            await using var c = await t.Db.OpenAsync();
            return await c.ExecuteScalarAsync<int>("select count(*) from acc.entry where document_id=@doc", new { doc });
        }

        // 1–3. factura de achiziție: 10 × 100 + TVA 20% → stoc 10 / 1 000; datorie furnizor 1 200; TVA de dedus 200
        var receipt = await stock.SaveAsync(Doc(DocumentTypes.GoodsReceipt, D(4), supplier, "521.1",
            new StockLine { ItemId = item, AccountId = b.A("217.1"), Quantity = 10, Price = 100, VatRate = 20 }), post: true);
        Assert.Equal(DocumentStatus.Posted, receipt.Header.Status);
        Assert.Equal((10m, 1000m), await Stock());
        Assert.Equal(-1200m, await Bal("521.1", supplier));
        Assert.Equal(200m, await Bal("534.4"));

        // 4–5. factura de vânzare: 4 × 150 + TVA → ieșire la cost mediu 4 × 100; creanță client 720
        var sale = await stock.SaveAsync(Doc(DocumentTypes.SalesInvoice, D(10), client, "221.1",
            new StockLine { ItemId = item, AccountId = b.A("217.1"), RevenueAccountId = b.A("611.2"), CostAccountId = b.A("711.2"), Quantity = 4, Price = 150, VatRate = 20 }), post: true);
        Assert.Equal((6m, 600m), await Stock());
        Assert.Equal(720m, await Bal("221.1", client));
        Assert.Equal(80m, await Bal("534.4"));   // 200 de dedus − 120 colectat

        // 6–7. bancă: încasare de la client 720, plată furnizorului 500 (un singur extras)
        var st = await money.SaveBankStatementAsync(new BankStatement
        {
            Header = new DocumentHeader { CompanyId = co, DocDate = D(12) }, BankAccountId = b.A("242.1"), BankItemId = bank,
            Lines =
            [
                new BankLine { Direction = 1, CorrAccountId = b.A("221.1"), Subconto = [client, null, null], Amount = 720 },
                new BankLine { Direction = -1, CorrAccountId = b.A("521.1"), Subconto = [supplier, null, null], Amount = 500 },
            ],
        }, post: true);
        Assert.Equal(220m, await Bal("242.1", bank));
        Assert.Equal(0m, await Bal("241.1"));   // banca nu atinge casa

        // 8–9. casă: încasare de la client 100 (avans), plată furnizorului 60
        CashOrder Cash(string type, string corr, Guid partner, decimal amount) => new()
        {
            Header = new DocumentHeader { CompanyId = co, DocType = type, DocDate = D(15) }, CashAccountId = b.A("241.1"), CorrAccountId = b.A(corr),
            Subconto = [partner, null, null], Amount = amount, Person = "Persoană test", Basis = "test",
        };
        var cin = await money.SaveCashOrderAsync(Cash(DocumentTypes.CashReceipt, "221.1", client, 100), post: true);
        var cout = await money.SaveCashOrderAsync(Cash(DocumentTypes.CashPayment, "521.1", supplier, 60), post: true);
        Assert.Equal(40m, await Bal("241.1"));
        Assert.Equal(220m, await Bal("242.1", bank));   // casa nu atinge banca

        // 10. soldurile de decontări
        Assert.Equal(-100m, await Bal("221.1", client));    // avans primit
        Assert.Equal(-640m, await Bal("521.1", supplier));  // 1 200 − 500 − 60

        // 11. jurnalele: fiecare document apare o singură dată, în categoria lui, cu coloanele de bani
        var docs = await journal.ListAsync(co, D(1), D(31), null);
        Assert.Equal(5, docs.Count);
        Assert.Equal(5, docs.Select(d => d.Id).Distinct().Count());
        var bankRow = docs.Single(d => d.DocType == DocumentTypes.BankStatement);
        Assert.Equal((720m, 500m, "Încasări și plăți", "Cont curent test"), (bankRow.Inflow, bankRow.Outflow, bankRow.Operation, bankRow.MoneyAccount));
        var cashIn = docs.Single(d => d.Id == cin.Header.Id);
        Assert.Equal((100m, 0m, "Client test"), (cashIn.Inflow, cashIn.Outflow, cashIn.Partner));
        Assert.StartsWith("Încasare", cashIn.Operation);
        Assert.StartsWith("241.1", cashIn.MoneyAccount);
        var cashOut = docs.Single(d => d.Id == cout.Header.Id);
        Assert.Equal((0m, 60m), (cashOut.Inflow, cashOut.Outflow));
        var saleRow = docs.Single(d => d.DocType == DocumentTypes.SalesInvoice);
        Assert.Equal(("Client test", "Depozit test", "MDL", 720m), (saleRow.Partner, saleRow.Warehouse, saleRow.Currency, saleRow.Total));
        Assert.All(docs, d => Assert.False(string.IsNullOrEmpty(d.Author)));

        // 12–13. anularea și recontabilizarea vânzării: efectele dispar complet și revin o singură dată
        var saleEntries = await Entries(sale.Header.Id);
        Assert.True(saleEntries > 0);
        await b.Posting.UnpostAsync(co, sale.Header.Id);
        Assert.Equal(0, await Entries(sale.Header.Id));
        Assert.Equal((10m, 1000m), await Stock());
        Assert.Equal(-820m, await Bal("221.1", client));   // rămân doar încasările: −720 prin bancă, −100 prin casă
        await b.Posting.PostAsync(co, sale.Header.Id);
        await b.Posting.PostAsync(co, sale.Header.Id);   // a doua contabilizare nu dublează nimic
        Assert.Equal(saleEntries, await Entries(sale.Header.Id));
        Assert.Equal((6m, 600m), await Stock());
        Assert.Equal(-100m, await Bal("221.1", client));
        Assert.Equal(0, await b.Posting.RecalculateTurnoverAsync(co));   // rulajele lunare coincid cu înregistrările

        // 15. balanța: total debit = total credit
        await using (var c = await t.Db.OpenAsync())
        {
            var (dt, ct) = await c.QuerySingleAsync<(decimal, decimal)>(
                "select coalesce(sum(dt),0), coalesce(sum(ct),0) from acc.turnover where company_id=@co", new { co });
            Assert.Equal(dt, ct);
        }

        // erori: stoc insuficient — documentul nu se contabilizează
        var tooMuch = Doc(DocumentTypes.SalesInvoice, D(20), client, "221.1",
            new StockLine { ItemId = item, AccountId = b.A("217.1"), RevenueAccountId = b.A("611.2"), CostAccountId = b.A("711.2"), Quantity = 50, Price = 150, VatRate = 20 });
        await Assert.ThrowsAnyAsync<DomainException>(() => stock.SaveAsync(tooMuch, post: true));
        Assert.Equal((6m, 600m), await Stock());

        // erori: document incomplet (fără furnizor)
        var incomplete = Doc(DocumentTypes.GoodsReceipt, D(20), supplier, "521.1",
            new StockLine { ItemId = item, AccountId = b.A("217.1"), Quantity = 1, Price = 10, VatRate = 20 });
        incomplete.CounterpartyId = null;
        await Assert.ThrowsAnyAsync<DomainException>(() => stock.SaveAsync(incomplete, post: true));

        // erori: referință inexistentă (articol care nu există)
        var ghost = Doc(DocumentTypes.GoodsReceipt, D(20), supplier, "521.1",
            new StockLine { ItemId = Guid.NewGuid(), AccountId = b.A("217.1"), Quantity = 1, Price = 10, VatRate = 20 });
        await Assert.ThrowsAnyAsync<Exception>(() => stock.SaveAsync(ghost, post: true));

        // erori: perioadă închisă — nici documente noi, nici anularea celor existente
        await b.Periods.CloseThroughAsync(co, new DateOnly(2026, 5, 1));
        var late = Doc(DocumentTypes.GoodsReceipt, D(25), supplier, "521.1",
            new StockLine { ItemId = item, AccountId = b.A("217.1"), Quantity = 1, Price = 10, VatRate = 20 });
        await Assert.ThrowsAnyAsync<DomainException>(() => stock.SaveAsync(late, post: true));
        await Assert.ThrowsAnyAsync<DomainException>(() => b.Posting.UnpostAsync(co, receipt.Header.Id));
        Assert.Equal((6m, 600m), await Stock());

        // nimic din erori nu a rămas salvat contabilizat
        Assert.Equal(5, (await journal.ListAsync(co, D(1), D(31), null)).Count(d => d.IsPosted));
    }
}
