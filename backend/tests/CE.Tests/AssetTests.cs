using CE.Infrastructure.Assets;
using CE.Infrastructure.Catalogs;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Documents;

namespace CE.Tests;

[Collection("pg")]
public class AssetTests(PostgresFixture pg)
{
    private static DateOnly D(int m, int d) => new(2026, m, d);

    private static async Task<(Books B, AssetService Svc, Guid Asset, Guid Supplier)> SetupAsync(TestDb t, string method, decimal? rate, decimal? life, DateOnly commissioned)
    {
        var b = await Books.CreateAsync(t);
        var cat = new CatalogService(t.Db, b.S);
        var a = new CatalogItem { Base = { KindCode = "fixed_asset", Name = "Utilaj test" } };
        a["inventory_no"] = "INV-001"; a["method"] = method; a["annual_rate"] = rate; a["useful_life_months"] = life;
        a["commissioning_date"] = commissioned; a["depreciation_account_id"] = b.A("124.3"); a["expense_account_id"] = b.A("713.2");
        a = await cat.SaveAsync(b.CompanyId, "fixed_asset", a);
        var sup = await b.NewAnalyticAsync("counterparty", "Furnizor SRL");
        return (b, new AssetService(t.Db, b.S), a.Base.Id, sup.Id);
    }

    private static AssetDocument Doc(Books b, string type, DateOnly date, params AssetLine[] lines) =>
        new() { Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = type, DocDate = date }, Lines = [.. lines] };

    [Fact]
    public async Task Commissioning_monthly_depreciation_no_duplicates_and_disposal()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, svc, asset, sup) = await SetupAsync(t, "rate", 20m, null, D(1, 15));
        await svc.SaveAsync(Doc(b, DocumentTypes.AssetCommissioning, D(1, 15),
            new AssetLine { AssetId = asset, AssetAccountId = b.A("123.3"), SourceAccountId = b.A("521.1"), SourceSc1 = sup, Amount = 12000 }), post: true);

        Assert.Empty(await svc.CalculateDepreciationAsync(b.CompanyId, D(1, 31)));   // începe din luna următoare
        var feb = await svc.CalculateDepreciationAsync(b.CompanyId, D(2, 28));
        var line = Assert.Single(feb);
        Assert.Equal((200m, b.A("124.3"), b.A("713.2")), (line.Amount, line.DepreciationAccountId!.Value, line.ExpenseAccountId!.Value));   // 12000 × 20% / 12

        await svc.SaveAsync(Doc(b, DocumentTypes.Depreciation, D(2, 28), feb.ToArray()), post: true);
        Assert.Empty(await svc.CalculateDepreciationAsync(b.CompanyId, D(2, 28)));
        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(Doc(b, DocumentTypes.Depreciation, D(2, 27), line.Clone()), post: true));
        Assert.Contains("deja calculată", ex.Errors[0]);

        var reg = Assert.Single(await svc.RegisterAsync(b.CompanyId, D(2, 28)));
        Assert.Equal((12000m, 200m, 11800m, "INV-001"), (reg.Cost, reg.Accumulated, reg.BookValue, reg.InventoryNo));

        await svc.SaveAsync(Doc(b, DocumentTypes.AssetDisposal, D(3, 10),
            new AssetLine { AssetId = asset, AssetAccountId = b.A("123.3"), DepreciationAccountId = b.A("124.3"), ExpenseAccountId = b.A("721.2") }), post: true);
        var j = await b.Reports.EntryJournalAsync(b.CompanyId, D(3, 10), D(3, 10));
        Assert.Contains(j, e => e.DebitAccount == "124.3" && e.CreditAccount == "123.3" && e.Amount == 200m);
        Assert.Contains(j, e => e.DebitAccount == "721.2" && e.CreditAccount == "123.3" && e.Amount == 11800m && e.Quantity == 1);
        reg = Assert.Single(await svc.RegisterAsync(b.CompanyId, D(3, 31)));
        Assert.Equal((0m, 0m, "ieșit"), (reg.Cost, reg.Accumulated, reg.Status));
        Assert.Empty(await svc.CalculateDepreciationAsync(b.CompanyId, D(4, 30)));
        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, D(1, 1), D(12, 31));
        Assert.Equal(tb.Total.ClosingDt, tb.Total.ClosingCt);
    }

    [Fact]
    public async Task Useful_life_method_caps_last_month()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, svc, asset, sup) = await SetupAsync(t, "life", null, 3m, D(1, 5));
        await svc.SaveAsync(Doc(b, DocumentTypes.AssetCommissioning, D(1, 5),
            new AssetLine { AssetId = asset, AssetAccountId = b.A("123.3"), SourceAccountId = b.A("521.1"), SourceSc1 = sup, Amount = 1000 }), post: true);
        var amounts = new List<decimal>();
        for (var m = 2; m <= 5; m++)
        {
            var end = new DateOnly(2026, m, 1).AddMonths(1).AddDays(-1);
            var lines = await svc.CalculateDepreciationAsync(b.CompanyId, end);
            amounts.Add(lines.Sum(l => l.Amount));
            if (lines.Count > 0) await svc.SaveAsync(Doc(b, DocumentTypes.Depreciation, end, lines.ToArray()), post: true);
        }
        Assert.Equal([333.33m, 333.33m, 333.34m, 0m], amounts);   // 1000 / 3, ultima lună = restul
    }
}
