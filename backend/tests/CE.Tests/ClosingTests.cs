using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Closing;
using CE.Platform.Common;
using CE.Platform.Documents;

namespace CE.Tests;

[Collection("pg")]
public class ClosingTests(PostgresFixture pg)
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static ClosingDocument Doc(Books b, string type, DateOnly date) =>
        new() { Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = type, DocDate = date } };

    [Fact]
    public async Task Year_end_closing_statements_and_result_transfer()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var cli = await b.NewAnalyticAsync("counterparty", "Client");
        var sup = await b.NewAnalyticAsync("counterparty", "Furnizor");
        var inc = await b.NewAnalyticAsync("income", "Servicii");
        await b.PostAsync(D(2026, 3, 1), Books.L(b.A("221.1"), b.A("611.3"), 1500, [cli.Id], [inc.Id]));
        await b.PostAsync(D(2026, 4, 1), Books.L(b.A("713.5"), b.A("521.1"), 400, csc: [sup.Id]));
        await b.PostAsync(D(2026, 12, 20), Books.L(b.A("731.2"), b.A("534.1.1"), 100));

        var fin = new FinancialReports(t.Db, b.S);
        Assert.True(await fin.EnsureDefaultsAsync(b.CompanyId) > 20);
        Assert.Equal(0, await fin.EnsureDefaultsAsync(b.CompanyId));
        var before = await fin.ComputeAsync(b.CompanyId, "BS", D(2026, 1, 1), D(2026, 12, 30));
        var r = before.Rows.ToDictionary(x => x.Code);
        Assert.Equal((1500m, 1500m, 0m), (r["TA"].Current, r["TP"].Current, r["DIF"].Current));
        Assert.Equal(1000m, r["CX"].Current);   // rezultatul încă neînchis

        var svc = new ClosingService(t.Db, b.S);
        var closing = Doc(b, DocumentTypes.PeriodClosing, D(2026, 12, 31));
        var preview = await svc.PreviewAsync(closing);
        Assert.Equal(4, preview.Count);
        Assert.Contains(preview, e => e.DebitAccount == "611.3" && e.CreditAccount == "351" && e.Amount == 1500 && e.DebitSubconto == "Servicii");
        Assert.Contains(preview, e => e.DebitAccount == "351" && e.CreditAccount == "333.1" && e.Amount == 1000);
        await svc.SaveAsync(closing, post: true);

        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 12, 31), D(2026, 12, 31), maxLevel: 1);
        Assert.DoesNotContain(tb.Rows, x => x.Code[0] is '6' or '7' && (x.ClosingDt != 0 || x.ClosingCt != 0));
        Assert.Equal(1000m, tb.Rows.Single(x => x.Code == "333").ClosingCt);
        Assert.DoesNotContain(tb.Rows, x => x.Code == "351" && (x.ClosingDt != 0 || x.ClosingCt != 0));
        await Assert.ThrowsAsync<DomainException>(() => svc.SaveAsync(Doc(b, DocumentTypes.PeriodClosing, D(2026, 12, 31)), post: true));   // nimic de închis

        var pl = (await fin.ComputeAsync(b.CompanyId, "PL", D(2026, 1, 1), D(2026, 12, 31))).Rows.ToDictionary(x => x.Code);
        Assert.Equal((1500m, 400m, 1100m, 100m, 1000m), (pl["V"].Current, pl["C"].Current, pl["RB"].Current, pl["731"].Current, pl["RN"].Current));
        var bs = (await fin.ComputeAsync(b.CompanyId, "BS", D(2026, 1, 1), D(2026, 12, 31))).Rows.ToDictionary(x => x.Code);
        Assert.Equal((1500m, 1500m, 0m, 0m), (bs["TA"].Current, bs["TP"].Current, bs["DIF"].Current, bs["TA"].Previous));

        await svc.SaveAsync(Doc(b, DocumentTypes.ResultTransfer, D(2027, 1, 1)), post: true);
        var tb27 = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2027, 1, 1), D(2027, 1, 1), maxLevel: 2);
        Assert.Equal(1000m, tb27.Rows.Single(x => x.Code == "332.1").ClosingCt);

        var corr = await fin.CorrespondenceAsync(b.CompanyId, D(2026, 1, 1), D(2026, 12, 31));
        Assert.Equal(1500m, corr.Single(x => x.Debit == "611" && x.Credit == "351").Amount);
        var ledger = await fin.GeneralLedgerAsync(b.CompanyId, b.A("221"), 2026);
        Assert.Equal(12, ledger.Count);
        Assert.Equal((1500m, 1500m), (ledger[2].TurnoverDt, ledger[11].ClosingDt));

        var ex = await Assert.ThrowsAsync<ValidationException>(() => fin.SaveLineAsync(b.CompanyId, new ReportLine { Report = "BS", Code = "X", Name = "X", Formula = "BAL211" }));
        Assert.Contains("invalid", ex.Errors[0]);
    }

    [Fact]
    public async Task Fx_revaluation_at_bnm_rate()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var bank = await b.NewAnalyticAsync("bank_account", "Cont EUR");
        var cli = await b.NewAnalyticAsync("counterparty", "Client UE");
        await b.PostAsync(D(2026, 6, 10), Books.L(b.A("243.1"), b.A("221.2"), 1950, [bank.Id], [cli.Id], cur: "EUR", curAmount: 100));
        var svc = new ClosingService(t.Db, b.S);
        var ex = await Assert.ThrowsAsync<DomainException>(() => svc.PreviewAsync(Doc(b, DocumentTypes.FxRevaluation, D(2026, 6, 30))));
        Assert.Contains("EUR", ex.Message);
        await new CurrencyService(t.Db, b.S).SetRateAsync(new CE.Application.CurrencyRate("EUR", D(2026, 6, 30), 20m, 1, "test"));
        await svc.SaveAsync(Doc(b, DocumentTypes.FxRevaluation, D(2026, 6, 30)), post: true);
        var j = await b.Reports.EntryJournalAsync(b.CompanyId, D(2026, 6, 30), D(2026, 6, 30));
        Assert.Contains(j, e => e.DebitAccount == "243.1" && e.CreditAccount == "622.1" && e.Amount == 50 && e.CurrencyCode == "EUR");
        Assert.Contains(j, e => e.DebitAccount == "722.1" && e.CreditAccount == "221.2" && e.Amount == 50);
        await Assert.ThrowsAsync<DomainException>(() => svc.PreviewAsync(Doc(b, DocumentTypes.FxRevaluation, D(2026, 6, 30))));   // deja la cursul zilei
    }
}
