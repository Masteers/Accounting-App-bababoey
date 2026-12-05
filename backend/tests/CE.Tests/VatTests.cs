using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Services;
using CE.Infrastructure.Stock;
using CE.Infrastructure.Vat;
using CE.Platform.Catalogs;
using CE.Platform.Documents;

namespace CE.Tests;

[Collection("pg")]
public class VatTests(PostgresFixture pg)
{
    private static DateOnly D(int m, int d) => new(2026, m, d);

    [Fact]
    public async Task Registers_and_summary_by_rate_with_account_control()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var companies = new CompanyService(t.Db, b.S);
        var co = await companies.GetAsync(b.CompanyId);
        co.IsVatPayer = true; co.VatCode = "1234567";
        await companies.SaveAsync(co);
        var cat = new CatalogService(t.Db, b.S);
        var sup = new CatalogItem { Base = { KindCode = "counterparty", Name = "Furnizor SRL" } };
        sup["fiscal_code"] = "1000000000011"; sup["vat_code"] = "7654321";
        sup = await cat.SaveAsync(b.CompanyId, "counterparty", sup);
        var cli = await b.NewAnalyticAsync("counterparty", "Client SRL");
        var item = await b.NewAnalyticAsync("item", "Marfa");
        var wh = await b.NewAnalyticAsync("accountable", "Depozit");
        var stock = new StockService(t.Db, b.S);

        StockDocument Doc(string type, DateOnly date, params StockLine[] lines) => new()
        {
            Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = type, DocDate = date }, WarehouseId = wh.Id, VatAccountId = b.A("534.4"),
            CounterpartyId = type == DocumentTypes.GoodsReceipt ? sup.Base.Id : cli.Id,
            SettlementAccountId = b.A(type == DocumentTypes.GoodsReceipt ? "521.1" : "221.1"), Lines = [.. lines],
        };
        StockLine In(decimal q, decimal p, decimal r) => new() { ItemId = item.Id, AccountId = b.A("217.1"), Quantity = q, Price = p, VatRate = r };
        StockLine Out(decimal q, decimal p, decimal r, bool exempt = false) => new()
        {
            ItemId = item.Id, AccountId = b.A("217.1"), RevenueAccountId = b.A("611.2"), CostAccountId = b.A("711.2"), Quantity = q, Price = p, VatRate = r, VatExempt = exempt,
        };

        var r1 = Doc(DocumentTypes.GoodsReceipt, D(5, 2), In(10, 100, 20), In(5, 50, 8));
        r1.PartnerDocNo = "AAB 0001"; r1.PartnerDocDate = D(5, 1);
        await stock.SaveAsync(r1, post: true);
        var s1 = Doc(DocumentTypes.SalesInvoice, D(5, 10), Out(4, 150, 20));
        s1.FiscalInvoiceNo = "eaa 1234567";
        var saved = await stock.SaveAsync(s1, post: true);
        Assert.Equal("EAA 1234567", saved.FiscalInvoiceNo);
        await stock.SaveAsync(Doc(DocumentTypes.SalesInvoice, D(5, 11), Out(1, 200, 20, exempt: true)), post: true);
        await stock.SaveAsync(Doc(DocumentTypes.SalesInvoice, D(5, 12), Out(1, 999, 20)), post: false);   // necontabilizată: nu intră
        // o operație manuală pe 534.4 (ex. ajustare): apare ca „alte documente”
        await b.PostAsync(D(5, 20), Books.L(b.A("221.1"), b.A("534.4"), 50, [cli.Id]));

        var vat = new VatReports(t.Db, b.S);
        var sales = await vat.SalesRegisterAsync(b.CompanyId, D(5, 1), D(5, 31));
        Assert.Equal(2, sales.Count);
        Assert.Equal(("EAA 1234567", 600m, 120m), (sales[0].InvoiceNo, sales[0].Base20, sales[0].Vat20));
        Assert.Equal((200m, 0m), (sales[1].BaseExempt, sales[1].TotalVat));

        var purchases = await vat.PurchaseRegisterAsync(b.CompanyId, D(5, 1), D(5, 31));
        var p = Assert.Single(purchases);
        Assert.Equal(("AAB 0001", D(5, 1), "1000000000011", "7654321"), (p.InvoiceNo, p.InvoiceDate, p.PartnerFiscalCode, p.PartnerVatCode));
        Assert.Equal((1000m, 200m, 250m, 20m), (p.Base20, p.Vat20, p.Base8, p.Vat8));

        var s = await vat.SummaryAsync(b.CompanyId, D(5, 1), D(5, 31));
        Assert.Equal((120m, 200m, 220m, -100m), (s.SalesVat, s.SalesBaseExempt, s.DeductibleVat, s.VatPayable));
        Assert.Equal((170m, 220m, 50m, 0m), (s.AccountCredit, s.AccountDebit, s.OtherCredit, s.OtherDebit));
        Assert.Contains(s.Notes, n => n.Contains("alte documente"));
        Assert.DoesNotContain(s.Notes, n => n.Contains("seria și numărul facturii fiscale"));   // factura fără serie e scutită (fără TVA)
    }
}
