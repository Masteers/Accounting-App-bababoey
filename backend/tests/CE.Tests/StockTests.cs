using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Services;
using CE.Infrastructure.Stock;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Documents;
using Dapper;

namespace CE.Tests;

[Collection("pg")]
public class StockTests(PostgresFixture pg)
{
    private static DateOnly D(int m, int d) => new(2026, m, d);

    private sealed record Ctx(Books B, StockService Svc, Guid Item, Guid Central, Guid Shop, Guid Supplier, Guid Client);

    private static async Task<Ctx> SetupAsync(TestDb t, bool vatPayer = true)
    {
        var b = await Books.CreateAsync(t);
        var companies = new CompanyService(t.Db, b.S);
        var co = await companies.GetAsync(b.CompanyId);
        co.IsVatPayer = vatPayer;
        co.VatCode = vatPayer ? "1234567" : null;
        await companies.SaveAsync(co);
        var item = await b.NewAnalyticAsync("item", "Marfa A");
        var central = await b.NewAnalyticAsync("accountable", "Depozit central");
        var shop = await b.NewAnalyticAsync("accountable", "Magazin");
        var supplier = await b.NewAnalyticAsync("counterparty", "Furnizor SRL");
        var client = await b.NewAnalyticAsync("counterparty", "Client SRL");
        return new Ctx(b, new StockService(t.Db, b.S), item.Id, central.Id, shop.Id, supplier.Id, client.Id);
    }

    private static StockDocument Doc(Ctx x, string type, DateOnly date, params StockLine[] lines)
    {
        var d = new StockDocument
        {
            Header = new DocumentHeader { CompanyId = x.B.CompanyId, DocType = type, DocDate = date }, WarehouseId = x.Central, Lines = [.. lines],
            VatAccountId = x.B.A("534.4"),
        };
        switch (type)
        {
            case DocumentTypes.GoodsReceipt: d.CounterpartyId = x.Supplier; d.SettlementAccountId = x.B.A("521.1"); break;
            case DocumentTypes.SalesInvoice: d.CounterpartyId = x.Client; d.SettlementAccountId = x.B.A("221.1"); break;
            case DocumentTypes.StockTransfer: d.WarehouseToId = x.Shop; break;
            case DocumentTypes.StockWriteOff: d.CorrAccountId = x.B.A("714.4"); d.WarehouseId = x.Shop; break;
            case DocumentTypes.InventoryCount: d.CorrAccountId = x.B.A("612.4"); d.ShortageAccountId = x.B.A("714.4"); break;
        }
        return d;
    }

    private static StockLine In(Ctx x, decimal q, decimal p, decimal vat = 20) => new() { ItemId = x.Item, AccountId = x.B.A("217.1"), Quantity = q, Price = p, VatRate = vat };
    private static StockLine Sale(Ctx x, decimal q, decimal p) => new()
    {
        ItemId = x.Item, AccountId = x.B.A("217.1"), RevenueAccountId = x.B.A("611.2"), CostAccountId = x.B.A("711.2"), Quantity = q, Price = p, VatRate = 20,
    };
    private static StockLine Out(Ctx x, decimal q) => new() { ItemId = x.Item, AccountId = x.B.A("217.1"), Quantity = q };

    private static async Task<(decimal Q, decimal A)> Bal(Ctx x, Guid wh, DateOnly d) =>
        await x.Svc.BalanceAsync(x.B.CompanyId, x.B.A("217.1"), x.Item, wh, d);

    [Fact]
    public async Task Weighted_average_cost_through_full_cycle()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var x = await SetupAsync(t);
        var r1 = await x.Svc.SaveAsync(Doc(x, DocumentTypes.GoodsReceipt, D(3, 1), In(x, 10, 100)), post: true);
        Assert.Equal((1000m, 200m, 1200m), (r1.NetTotal, r1.VatTotal, r1.Total));
        await x.Svc.SaveAsync(Doc(x, DocumentTypes.GoodsReceipt, D(3, 5), In(x, 10, 130)), post: true);
        Assert.Equal((20m, 2300m), await Bal(x, x.Central, D(3, 5)));

        var inv = await x.Svc.SaveAsync(Doc(x, DocumentTypes.SalesInvoice, D(3, 10), Sale(x, 5, 200)), post: true);
        var j = await x.B.Reports.EntryJournalAsync(x.B.CompanyId, D(3, 10), D(3, 10));
        Assert.Contains(j, e => e.DebitAccount == "221.1" && e.CreditAccount == "611.2" && e.Amount == 1000m);
        Assert.Contains(j, e => e.DebitAccount == "221.1" && e.CreditAccount == "534.4" && e.Amount == 200m);
        Assert.Contains(j, e => e.DebitAccount == "711.2" && e.CreditAccount == "217.1" && e.Amount == 575m && e.Quantity == 5);

        await x.Svc.SaveAsync(Doc(x, DocumentTypes.StockTransfer, D(3, 11), Out(x, 5)), post: true);
        Assert.Equal((10m, 1150m), await Bal(x, x.Central, D(3, 11)));
        Assert.Equal((5m, 575m), await Bal(x, x.Shop, D(3, 11)));

        await x.Svc.SaveAsync(Doc(x, DocumentTypes.StockWriteOff, D(3, 12), Out(x, 1)), post: true);
        Assert.Equal((4m, 460m), await Bal(x, x.Shop, D(3, 12)));

        // inventariere: central faptic 9 (lipsă 1), magazin faptic 5 (plus 1 la costul mediu)
        await x.Svc.SaveAsync(Doc(x, DocumentTypes.InventoryCount, D(3, 15), new StockLine { ItemId = x.Item, AccountId = x.B.A("217.1"), Quantity = 9 }), post: true);
        var shopInv = Doc(x, DocumentTypes.InventoryCount, D(3, 15), new StockLine { ItemId = x.Item, AccountId = x.B.A("217.1"), Quantity = 5 });
        shopInv.WarehouseId = x.Shop;
        await x.Svc.SaveAsync(shopInv, post: true);
        Assert.Equal((9m, 1035m), await Bal(x, x.Central, D(3, 31)));
        Assert.Equal((5m, 575m), await Bal(x, x.Shop, D(3, 31)));

        // stoc insuficient: refuzat, nimic salvat
        var ex = await Assert.ThrowsAsync<DomainException>(() => x.Svc.SaveAsync(Doc(x, DocumentTypes.SalesInvoice, D(3, 20), Sale(x, 50, 200)), post: true));
        Assert.Contains("Stoc insuficient", ex.Message);
        Assert.Contains("Marfa A", ex.Message);

        var balance = await x.Svc.StockBalanceAsync(x.B.CompanyId, x.B.A("217"), D(3, 31));
        Assert.Equal(2, balance.Count);
        Assert.Contains(balance, r => r.Warehouse == "Depozit central" && r.Quantity == 9 && r.Amount == 1035 && r.AveragePrice == 115);

        var card = await x.Svc.ItemCardAsync(x.B.CompanyId, x.B.A("217.1"), x.Item, x.Central, D(3, 1), D(3, 31));
        Assert.Equal(7, card.Count);   // sold inițial, 2 intrări, vânzare, transfer, lipsă, total
        Assert.Equal((20m, 2300m, 11m, 1265m, 9m, 1035m), (card[^1].InQty, card[^1].InAmount, card[^1].OutQty, card[^1].OutAmount, card[^1].BalanceQty, card[^1].BalanceAmount));

        var sales = await x.Svc.SalesRegisterAsync(x.B.CompanyId, D(3, 1), D(3, 31));
        Assert.Equal((1000m, 200m, 1200m), (Assert.Single(sales).Net, sales[0].Vat, sales[0].Total));
        Assert.Equal(inv.Header.Number, sales[0].Number);

        var tb = await x.B.Reports.TrialBalanceAsync(x.B.CompanyId, D(3, 1), D(3, 31));
        Assert.Equal(tb.Total.ClosingDt, tb.Total.ClosingCt);
        Assert.Equal(0, await x.B.Posting.RecalculateTurnoverAsync(x.B.CompanyId));
    }

    [Fact]
    public async Task Backdated_receipt_breaks_sequence_and_restore_recomputes_cost()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var x = await SetupAsync(t);
        await x.Svc.SaveAsync(Doc(x, DocumentTypes.GoodsReceipt, D(3, 1), In(x, 10, 100)), post: true);
        await x.Svc.SaveAsync(Doc(x, DocumentTypes.GoodsReceipt, D(3, 5), In(x, 10, 130)), post: true);
        await x.Svc.SaveAsync(Doc(x, DocumentTypes.SalesInvoice, D(3, 10), Sale(x, 5, 200)), post: true);
        Assert.Null(await x.Svc.SequenceBrokenFromAsync(x.B.CompanyId));

        await x.Svc.SaveAsync(Doc(x, DocumentTypes.GoodsReceipt, D(3, 8), In(x, 10, 145)), post: true);
        Assert.Equal(D(3, 8), await x.Svc.SequenceBrokenFromAsync(x.B.CompanyId));

        Assert.Equal(1, await x.Svc.RestoreSequenceAsync(x.B.CompanyId));
        Assert.Null(await x.Svc.SequenceBrokenFromAsync(x.B.CompanyId));
        var j = await x.B.Reports.EntryJournalAsync(x.B.CompanyId, D(3, 10), D(3, 10), debitAccountId: x.B.A("711.2"));
        Assert.Equal(625m, Assert.Single(j).Amount);   // (1000 + 1300 + 1450) / 30 × 5
        Assert.Equal((25m, 3125m), await Bal(x, x.Central, D(3, 31)));
    }

    [Fact]
    public async Task Non_vat_payer_capitalises_vat_and_prices_with_vat_split_correctly()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var x = await SetupAsync(t, vatPayer: false);
        await x.Svc.SaveAsync(Doc(x, DocumentTypes.GoodsReceipt, D(4, 1), In(x, 10, 100)), post: true);
        Assert.Equal((10m, 1200m), await Bal(x, x.Central, D(4, 1)));   // TVA inclusă în cost

        var d = Doc(x, DocumentTypes.SalesInvoice, D(4, 2), Sale(x, 1, 120));
        d.PricesIncludeVat = true;
        var saved = await x.Svc.SaveAsync(d, post: false);
        Assert.Equal((100m, 20m), (saved.Lines[0].Amount, saved.Lines[0].VatAmount));
        Assert.Equal(DocumentStatus.Draft, saved.Header.Status);

        var bad = Doc(x, DocumentTypes.StockTransfer, D(4, 3), Out(x, 1));
        bad.WarehouseToId = x.Central;
        var ex = await Assert.ThrowsAsync<ValidationException>(() => x.Svc.SaveAsync(bad, post: true));
        Assert.Contains(ex.Errors, e => e.Contains("destinație coincide"));
    }
}
