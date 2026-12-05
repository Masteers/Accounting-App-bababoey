using CE.Infrastructure.BankCash;
using CE.Infrastructure.PdfImport;
using CE.Infrastructure.Services;
using CE.Infrastructure.Stock;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Documents;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Copierea documentelor (F9, 1C „Копировать”), codul fiscal la crearea firmei, balanța pe cont pe subconto
/// și refacerea destinației plății din extrasele MAIB.
/// </summary>
[Collection("pg")]
public class CopyCompanySheetTests(PostgresFixture pg)
{
    private static DateOnly D(int m, int d) => new(2026, m, d);

    private static DocumentHeader CopyHeader(DocumentHeader h, Guid sourceId, DateOnly date) => new()
    {
        CompanyId = h.CompanyId, DocType = h.DocType == DocumentTypes.Import1C ? DocumentTypes.ManualOperation : h.DocType,
        DocDate = date, Comment = h.Comment, CopiedFromId = sourceId, SourceType = h.SourceType,
    };

    private static async Task<int> EntriesAsync(TestDb t, Guid doc)
    {
        await using var c = await t.Db.OpenAsync();
        return await c.ExecuteScalarAsync<int>("select count(*)::int from acc.entry where document_id=@doc", new { doc });
    }

    [Fact]
    public async Task Copy_of_purchase_and_sale_is_a_new_independent_draft_of_the_same_type()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var companies = new CompanyService(t.Db, b.S);
        var co = await companies.GetAsync(b.CompanyId);
        co.IsVatPayer = true; co.VatCode = "1234567";
        await companies.SaveAsync(co);
        var item = await b.NewAnalyticAsync("item", "Marfa A");
        var wh = await b.NewAnalyticAsync("accountable", "Depozit");
        var supplier = await b.NewAnalyticAsync("counterparty", "Furnizor SRL");
        var client = await b.NewAnalyticAsync("counterparty", "Client SRL");
        var svc = new StockService(t.Db, b.S);

        var receipt = await svc.SaveAsync(new StockDocument
        {
            Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = DocumentTypes.GoodsReceipt, DocDate = D(3, 1), Comment = "factura AAA123" },
            WarehouseId = wh.Id, CounterpartyId = supplier.Id, SettlementAccountId = b.A("521.1"), VatAccountId = b.A("534.4"),
            Lines = [new StockLine { ItemId = item.Id, AccountId = b.A("217.1"), Quantity = 10, Price = 100, VatRate = 20 }],
        }, post: true);
        var receiptEntries = await EntriesAsync(t, receipt.Header.Id);
        var stockBefore = await svc.BalanceAsync(b.CompanyId, b.A("217.1"), item.Id, wh.Id, D(3, 31));

        // copia: același tip, aceleași date, antet nou
        var src = await svc.GetAsync(b.CompanyId, receipt.Header.Id);
        src.Header = CopyHeader(src.Header, receipt.Header.Id, D(3, 20));
        var copy = await svc.SaveAsync(src, post: false);
        Assert.NotEqual(receipt.Header.Id, copy.Header.Id);
        Assert.NotEqual(receipt.Header.Number, copy.Header.Number);
        Assert.Equal(DocumentStatus.Draft, copy.Header.Status);
        Assert.Equal(DocumentTypes.GoodsReceipt, copy.Header.DocType);
        Assert.Equal(D(3, 20), copy.Header.DocDate);
        Assert.Equal(receipt.Header.Id, copy.Header.CopiedFromId);
        Assert.Equal((supplier.Id, wh.Id, "factura AAA123"), (copy.CounterpartyId, copy.WarehouseId, copy.Header.Comment));
        var l = Assert.Single(copy.Lines);
        Assert.Equal((item.Id, 10m, 100m, 20m), (l.ItemId, l.Quantity, l.Price, l.VatRate));
        Assert.Equal((1000m, 200m, 1200m), (copy.NetTotal, copy.VatTotal, copy.Total));
        // fără înregistrări și fără mișcări de stoc; originalul nu se schimbă
        Assert.Equal(0, await EntriesAsync(t, copy.Header.Id));
        Assert.Equal(receiptEntries, await EntriesAsync(t, receipt.Header.Id));
        Assert.Equal(stockBefore, await svc.BalanceAsync(b.CompanyId, b.A("217.1"), item.Id, wh.Id, D(3, 31)));

        // modificarea copiei nu modifică originalul
        copy.Lines[0].Quantity = 3;
        await svc.SaveAsync(copy, post: false);
        Assert.Equal(10m, (await svc.GetAsync(b.CompanyId, receipt.Header.Id)).Lines[0].Quantity);

        // vânzarea se copiază ca vânzare
        var sale = await svc.SaveAsync(new StockDocument
        {
            Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = DocumentTypes.SalesInvoice, DocDate = D(3, 10) },
            WarehouseId = wh.Id, CounterpartyId = client.Id, SettlementAccountId = b.A("221.1"), VatAccountId = b.A("534.4"),
            Lines = [new StockLine { ItemId = item.Id, AccountId = b.A("217.1"), RevenueAccountId = b.A("611.2"), CostAccountId = b.A("711.2"), Quantity = 2, Price = 300, VatRate = 20 }],
        }, post: true);
        var s2 = await svc.GetAsync(b.CompanyId, sale.Header.Id);
        s2.Header = CopyHeader(s2.Header, sale.Header.Id, D(3, 21));
        var saleCopy = await svc.SaveAsync(s2, post: false);
        Assert.Equal(DocumentTypes.SalesInvoice, saleCopy.Header.DocType);
        Assert.Equal((600m, 120m, 720m), (saleCopy.NetTotal, saleCopy.VatTotal, saleCopy.Total));
        Assert.Equal(0, await EntriesAsync(t, saleCopy.Header.Id));

        // o achiziție nu se transformă în vânzare prin copiere
        var wrong = await svc.GetAsync(b.CompanyId, receipt.Header.Id);
        wrong.Header = CopyHeader(wrong.Header, receipt.Header.Id, D(3, 22));
        wrong.Header.DocType = DocumentTypes.SalesInvoice;
        wrong.CounterpartyId = client.Id; wrong.SettlementAccountId = b.A("221.1");
        foreach (var x in wrong.Lines) { x.RevenueAccountId = b.A("611.2"); x.CostAccountId = b.A("711.2"); }
        var ex = await Assert.ThrowsAsync<DomainException>(() => svc.SaveAsync(wrong, post: false));
        Assert.Contains("același tip", ex.Message);

        // jurnalele: copiile apar în același jurnal, necontabilizate, cu trimitere la original
        var list = await new CE.Infrastructure.Accounting.DocumentJournal(t.Db, b.S).ListAsync(b.CompanyId, D(3, 1), D(3, 31), null);
        var rc = list.Single(x => x.Id == copy.Header.Id);
        Assert.Equal((Journals.Purchases, false, receipt.Header.Id), (rc.Journal, rc.IsPosted, rc.CopiedFromId));
        Assert.Equal(Journals.Sales, list.Single(x => x.Id == saleCopy.Header.Id).Journal);

        // auditul înregistrează copierea
        await using var c = await t.Db.OpenAsync();
        Assert.Equal(2, await c.ExecuteScalarAsync<int>("select count(*)::int from audit.log where action='copy' and object_type='document'"));
    }

    [Fact]
    public async Task Copy_of_a_1C_imported_purchase_stays_in_purchases_as_a_draft()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var supplier = await b.NewAnalyticAsync("counterparty", "Watson Auto Group SRL");
        // un document ca cele aduse de importul 1C: tipul import_1c, tipul 1C de origine, contabilizat
        var op = await b.Ops.SaveAsync(b.Op(D(10, 9), Books.L(b.A("217.1"), b.A("521.1"), 770m, csc: [supplier.Id], content: "Recepția mărfurilor")));
        await using (var c = await t.Db.OpenAsync())
            await c.ExecuteAsync("update doc.document set doc_type='import_1c', source_type='ПоступлениеТМЦ', number='AAZ7658681' where id=@id", new { id = op.Header.Id });
        await b.Posting.PostAsync(b.CompanyId, op.Header.Id);

        var src = await b.Ops.GetAsync(b.CompanyId, op.Header.Id);
        Assert.Equal("ПоступлениеТМЦ", src.Header.SourceType);
        var copy = await b.Ops.SaveAsync(new ManualOperation { Header = CopyHeader(src.Header, src.Header.Id, D(10, 30)), Lines = src.Lines.Select(x => x.Clone()).ToList() });
        Assert.Equal(DocumentTypes.ManualOperation, copy.Header.DocType);
        Assert.Equal("ПоступлениеТМЦ", copy.Header.SourceType);
        Assert.Equal(DocumentStatus.Draft, copy.Header.Status);
        Assert.Equal(770m, copy.Header.Total);
        Assert.Equal(0, await EntriesAsync(t, copy.Header.Id));

        var docs = await new CE.Infrastructure.Accounting.DocumentJournal(t.Db, b.S).ListAsync(b.CompanyId, D(10, 1), D(10, 31), null);
        var orig = docs.Single(x => x.Id == op.Header.Id);
        var cp = docs.Single(x => x.Id == copy.Header.Id);
        Assert.Equal(Journals.Purchases, orig.Journal);
        Assert.Equal(Journals.Purchases, cp.Journal);   // nu ajunge în „Operațiuni” sau „neclasificate”
        Assert.Contains("copie", cp.TypeName);
        Assert.Equal("Watson Auto Group SRL", cp.Partner);

        // contabilizată separat, copia își face propriile înregistrări; originalul rămâne cum era
        await b.Posting.PostAsync(b.CompanyId, copy.Header.Id);
        Assert.Equal(1, await EntriesAsync(t, copy.Header.Id));
        Assert.Equal(1, await EntriesAsync(t, op.Header.Id));
    }

    [Fact]
    public void Catalog_copy_does_not_take_unique_identifiers()
    {
        string[] Unique(string kind) => CatalogRegistry.Get(kind).Fields.Where(f => f.Unique).Select(f => f.Column).ToArray();
        Assert.Equal(["fiscal_code", "vat_code", "iban"], Unique("counterparty"));
        Assert.Equal(["iban"], Unique("bank_account"));
        Assert.Equal(["barcode"], Unique("item"));   // unitatea, tipul, cota TVA și prețul se copiază
        Assert.Contains("idnp", Unique("employee"));
        Assert.Contains("inventory_no", Unique("fixed_asset"));
    }

    [Fact]
    public async Task New_company_requires_a_13_digit_IDNO_and_rejects_duplicates()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var svc = new CompanyService(t.Db, await t.SessionAsync());
        var missing = await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(new Company { Name = "Fără cod SRL", LegalForm = "SRL" }));
        Assert.Contains(missing.Errors, e => e.Contains("obligatoriu"));
        var shortCode = await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(new Company { Name = "Cod scurt SRL", LegalForm = "SRL", FiscalCode = "101960005593" }));
        Assert.Contains(shortCode.Errors, e => e.Contains("13 cifre"));

        var g = await svc.SaveAsync(new Company { Name = "Gristefauto SRL", LegalForm = "SRL", FiscalCode = "1019600055939" });
        Assert.Equal("1019600055939", (await svc.GetAsync(g.Id)).FiscalCode);
        var dup = await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(new Company { Name = "Altă denumire SRL", LegalForm = "SRL", FiscalCode = "1019600055939" }));
        Assert.Contains(dup.Errors, e => e.Contains("Gristefauto SRL"));

        // fără formă juridică (ex. firmă de test) codul rămâne opțional; duplicarea nu copiază codul
        await svc.SaveAsync(new Company { Name = "Fără formă" });
        var copy = await svc.DuplicateAsync(g.Id, "Gristefauto copie");
        Assert.Null(copy.FiscalCode);

        Assert.True(FiscalCodes.HasValidCheckDigit("1019600055939"));
        Assert.True(FiscalCodes.HasValidCheckDigit("1002600003778"));   // BC „MAIB” SA
        Assert.False(FiscalCodes.HasValidCheckDigit("1019600055938"));
        Assert.NotNull(FiscalCodes.CheckDigitWarning("1019600055938"));
    }

    [Fact]
    public async Task Account_sheet_by_partner_and_contract_like_1C()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var a = await b.NewAnalyticAsync("counterparty", "Agentia Nationala");
        var w = await b.NewAnalyticAsync("counterparty", "Watson Auto SRL");
        var ca = await b.NewAnalyticAsync("contract", "contract standard");
        var cw = await b.NewAnalyticAsync("contract", "contract standard W");
        await b.PostAsync(D(9, 5), Books.L(b.A("221.1"), b.A("611.2"), 15405m, dsc: [a.Id, ca.Id]));
        await b.PostAsync(D(9, 6), Books.L(b.A("242.1"), b.A("221.1"), 365m, csc: [w.Id, cw.Id]));      // avans: sold negativ
        await b.PostAsync(D(10, 7), Books.L(b.A("242.1"), b.A("221.1"), 15405m, csc: [a.Id, ca.Id]));
        await b.PostAsync(D(10, 8), Books.L(b.A("221.1"), b.A("611.2"), 3295m, dsc: [w.Id, cw.Id]));

        var sheet = await new BankCashReports(t.Db, b.S).AccountSheetAsync(b.CompanyId, b.A("221.1"), 2, D(10, 1), D(10, 31));
        Assert.Equal(["counterparty", "contract"], sheet.Kinds);
        var agentia = sheet.Rows.Single(r => r.Level == 1 && r.Value == a.Id);
        Assert.Equal((15405m, 0m, 0m, 15405m, 0m, 0m), (agentia.OpeningDt, agentia.OpeningCt, agentia.TurnoverDt, agentia.TurnoverCt, agentia.ClosingDt, agentia.ClosingCt));
        var watson = sheet.Rows.Single(r => r.Level == 1 && r.Value == w.Id);
        // cont activ: soldul negativ se arată la Dt, cu minus (ca în 1C)
        Assert.Equal((-365m, 0m, 3295m, 0m, 2930m, 0m), (watson.OpeningDt, watson.OpeningCt, watson.TurnoverDt, watson.TurnoverCt, watson.ClosingDt, watson.ClosingCt));
        Assert.Single(sheet.Rows, r => r.Level == 2 && r.Path[0] == w.Id && r.Value == cw.Id);
        // „Итого развернутое”: 15405 Dt / 365 Ct; „Итого”: 15040 Dt
        Assert.Equal((15405m, 365m), (sheet.ExpandedTotal.OpeningDt, sheet.ExpandedTotal.OpeningCt));
        Assert.Equal((15040m, 0m), (sheet.Total.OpeningDt, sheet.Total.OpeningCt));
        Assert.Equal((3295m, 15405m, 2930m), (sheet.Total.TurnoverDt, sheet.Total.TurnoverCt, sheet.Total.ClosingDt));
        // aceleași totaluri ca balanța de verificare
        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, D(10, 1), D(10, 31), 2);
        var row = tb.Rows.Single(r => r.Code == "221.1");
        Assert.Equal((row.OpeningDt - row.OpeningCt, row.TurnoverDt, row.TurnoverCt), (sheet.Total.OpeningDt, sheet.Total.TurnoverDt, sheet.Total.TurnoverCt));
    }

    [Fact]
    public void Bank_purpose_chunks_are_rejoined()
    {
        Assert.Equal("Plata pentru Servicii conform Factura/Cont de plata/Invoice Nr.1 din 30-01-2026",
            PdfValues.RejoinChunks("Plata pentru Servicii conform Factu ra/Cont de plata/Invoice Nr.1 din 3 0-01-2026"));
        Assert.Equal("Plata pentru Marfuri/Produse conform Factura/Cont de plata/Invoice Nr. EBD000731250 din 10-12-2025",
            PdfValues.RejoinChunks("Plata pentru Marfuri/Produse confor m Factura/Cont de plata/Invoice Nr. EBD000731250 din 10-12-2025"));
        var ips = PdfValues.RejoinChunks("/P/2925,00/M//1019600055939/GRISTEF AUTO S.R.L.//Prime de asigurare obl igatorie de asistenta medicala in f orma de contributie procentuala la salariu si la alte recompense achit ate de angajati asigurarea medical a/")!;
        Assert.StartsWith("/P/2925,00/M//1019600055939/GRISTEFAUTO S.R.L.//Prime de asigurare obligatorie de asistenta medicala in forma de contributie procentuala la salariu si la alte recompense achitate", ips);
        // textele scurte sau nerupte rămân neschimbate
        Assert.Equal("Com.Plati PJ Intra.Internet-Banking", PdfValues.RejoinChunks("Com.Plati PJ Intra.Internet-Banking"));
        Assert.Equal("Plata pentru reparatii auto", PdfValues.RejoinChunks("Plata pentru reparatii auto"));
    }
}
