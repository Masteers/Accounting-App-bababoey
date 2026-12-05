using System.Text;
using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Catalogs;
using CE.Infrastructure.PdfImport;
using CE.Infrastructure.Services;
using CE.Infrastructure.Stock;
using CE.Infrastructure.BankCash;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Documents;
using CE.Platform.PdfImport;
using Dapper;
using Npgsql;

namespace CE.Tests;

/// <summary>
/// Testul obligatoriu al importului din PDF pe documentele reale ale firmei Gristefauto SRL (cele 16 cazuri din cerință).
/// Documentele nu sunt în depozit (sunt confidențiale): testul rulează doar dacă CE_GRISTEFAUTO_DOCS indică folderul lor.
/// Raportul detaliat (valori extrase vs. valorile din PDF) se scrie în CE_PDF_IMPORT_REPORT (implicit în folderul temporar).
/// </summary>
[Collection("pg")]
public sealed class PdfImportTests(PostgresFixture pg)
{
    private static readonly string? Docs = PdfRecognitionReport.Docs;
    private readonly StringBuilder _log = new();

    private static string F(string name) => Path.Combine(Docs!, name);
    private static string Scans => Path.Combine(Docs!, "facturi scan");

    private void Case(int n, string title) => _log.AppendLine().AppendLine($"## {n}. {title}");
    private void Line(string s) => _log.AppendLine(s);

    /// <summary>Compară un câmp extras cu valoarea citită manual din PDF; rezultatul intră în raport.</summary>
    private int _ok, _bad;
    private void Cmp(string doc, string field, object? actual, object? expected)
    {
        var a = Norm(actual); var e = Norm(expected);
        var ok = a == e;
        if (ok) _ok++; else _bad++;
        Line($"| {doc} | {field} | {e} | {a} | {(ok ? "✔" : "✖ DIFERĂ")} |");
    }

    private static string Norm(object? v) => v switch
    {
        null => "(lipsă)",
        decimal d => d.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("dd.MM.yyyy"),
        _ => v.ToString()!.Trim(),
    };

    /// <summary>
    /// Документы → Импорт документов: fiecare categorie (Банк / Поступления / Реализации) creează documentul real în jurnalul ei,
    /// cu datele din PDF; un PDF de alt tip este refuzat; formularul de verificare nu salvează nimic; repetarea nu creează duplicate.
    /// </summary>
    [Fact]
    public async Task Import_by_category_creates_real_documents_in_the_right_journal()
    {
        if (string.IsNullOrEmpty(Docs) || !File.Exists(F("EBO000017472.pdf"))) return;
        await using var t = await pg.CreateDatabaseAsync();
        var admin = await t.SessionAsync();
        var co = await new CompanyService(t.Db, admin).SaveAsync(new Company { Name = "Gristefauto SRL", LegalForm = "SRL", FiscalCode = "1019600055939", IsVatPayer = false });
        var catalogs = new CatalogService(t.Db, admin);
        var warehouse = await catalogs.SaveAsync(co.Id, "accountable", new CatalogItem
        {
            Base = new AnalyticItem { KindCode = "accountable", Name = "Depozit" }, Values = { ["place_kind"] = "warehouse" },
        });
        var svc = new PdfImportService(t.Db, admin, new WindowsOcrEngine());
        var stock = new StockService(t.Db, admin);
        var journal = new DocumentJournal(t.Db, admin);
        _log.AppendLine("# Импорт документов — test pe categorii (documente reale Gristefauto SRL)").AppendLine($"Rulat: {DateTime.Now:dd.MM.yyyy HH:mm}");

        async Task<PdfImportDetail> Load(string file, string category)
        {
            var id = await svc.UploadAsync(co.Id, Path.GetFileName(file), await File.ReadAllBytesAsync(file), category);
            return await svc.RecognizeAsync(co.Id, id);
        }
        async Task<DocumentListItem> InJournal(Guid docId) =>
            (await journal.ListAsync(co.Id, new DateOnly(2020, 1, 1), new DateOnly(2027, 12, 31), null)).Single(j => j.Id == docId);
        async Task<int> Partners(string code)
        {
            await using var c = new NpgsqlConnection(t.ConnectionString);
            return await c.ExecuteScalarAsync<int>("select count(*)::int from ref.counterparty p join ref.analytic a on a.id=p.id where a.company_id=@co and p.fiscal_code=@code",
                new { co = co.Id, code });
        }

        // ---------------------------------------------------------- categoria greșită: factura de achiziție încărcată la „Реализации”
        Case(1, "PDF de alt tip decât categoria aleasă");
        var wrong = await Load(F("EBO000017472.pdf"), PdfImportCategories.Sales);
        var catErr = wrong.Checks.Single(c => c.Group == "Categorie");
        Line($"EBO000017472 încărcat la „Реализации”: [{catErr.Severity}] {catErr.Message}");
        Assert.Equal(CheckSeverity.Error, catErr.Severity);
        var wrongPreview = await svc.PreviewAsync(co.Id, wrong.Item.Id);
        Assert.False(wrongPreview.CanCreate);
        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateDocumentsAsync(co.Id, wrong.Item.Id));
        Assert.Empty((await svc.GetAsync(co.Id, wrong.Item.Id)).Documents);
        Assert.Equal(0, await Partners("1011600029422"));   // nici partenerul nu a fost creat
        await svc.DeleteAsync(co.Id, wrong.Item.Id);       // utilizatorul îl șterge și îl încarcă în categoria corectă
        Line("Documentul nu a fost creat; importul a fost șters și fișierul reîncărcat la „Поступления”.");

        // ---------------------------------------------------------- Поступления: factura de achiziție
        Case(2, "Импорт поступлений — factura EBO000017472 (AD AUTO TOTAL)");
        var pin = await Load(F("EBO000017472.pdf"), PdfImportCategories.Purchase);
        Assert.DoesNotContain(pin.Checks, c => c.Group == "Categorie");
        var pp = await svc.PreviewAsync(co.Id, pin.Item.Id);
        Line("Formularul de verificare:\n```\n" + PdfImportConfirm(pp) + "\n```");
        var pd = Assert.Single(pp.Documents);
        Assert.Equal(DocumentTypes.GoodsReceipt, pd.DocType);
        Assert.Equal(Journals.NameOf(Journals.Purchases), pd.Journal);
        Assert.Equal("1011600029422", pd.PartnerFiscalCode);
        Assert.Equal(3, pd.Lines.Count);
        Assert.Equal(6971.91m, pd.Total);
        Assert.Equal("Depozit", pd.Warehouse);
        Assert.Contains(pp.NewCatalogItems, x => x.StartsWith("Partener:"));
        Assert.Equal(0, await Partners("1011600029422"));   // formularul de verificare doar propune, nu creează
        Assert.True(pp.CanCreate, string.Join("; ", pp.Errors.Concat(pp.Unresolved)));
        var pinDone = await svc.CreateDocumentsAsync(co.Id, pin.Item.Id);
        var pinDoc = Assert.Single(pinDone.Documents);
        var pj = await InJournal(pinDoc.DocumentId);
        Line($"Creat: {pj.TypeName} nr. {pj.Number} din {pj.DocDate:dd.MM.yyyy}, {pj.Partner}, {pj.Total:0.00}, jurnalul „{Journals.NameOf(pj.Journal)}”, {(pj.IsPosted ? "contabilizat" : "necontabilizat")}");
        Assert.Equal(Journals.Purchases, pj.Journal);
        Assert.False(pj.IsPosted);
        Assert.Equal(1, await Partners("1011600029422"));
        var receipt = await stock.GetAsync(co.Id, pinDoc.DocumentId);
        Assert.Equal("EBO000017472", receipt.PartnerDocNo);
        Assert.Equal(3, receipt.Lines.Count);
        Assert.Equal(6971.91m, receipt.Total);
        // documentul se poate deschide și modifica normal, apoi contabiliza („Провести”)
        receipt.Header.Comment = "Verificat după import";
        receipt = await stock.SaveAsync(receipt, post: false);
        Assert.Equal("Verificat după import", (await stock.GetAsync(co.Id, pinDoc.DocumentId)).Header.Comment);
        Assert.Equal(pin.Item.Id, await svc.FindByDocumentAsync(co.Id, pinDoc.DocumentId));   // PDF-ul original se deschide din document
        Assert.Equal(await File.ReadAllBytesAsync(F("EBO000017472.pdf")), await svc.GetFileAsync(co.Id, pin.Item.Id));
        await svc.PostAsync(co.Id, pin.Item.Id);
        Assert.True((await InJournal(pinDoc.DocumentId)).IsPosted);
        Line("Documentul a fost modificat (comentariu), salvat, apoi contabilizat cu „Провести”; PDF-ul original se deschide din document.");

        // ---------------------------------------------------------- Реализации: factura de vânzare
        Case(3, "Импорт реализаций — factura EBK000795271");
        var sale = await Load(F("EBK000795271.pdf"), PdfImportCategories.Sales);
        Assert.DoesNotContain(sale.Checks, c => c.Group == "Categorie");
        var sp = await svc.PreviewAsync(co.Id, sale.Item.Id);
        Line("Formularul de verificare:\n```\n" + PdfImportConfirm(sp) + "\n```");
        var sd = Assert.Single(sp.Documents);
        Assert.Equal(DocumentTypes.SalesInvoice, sd.DocType);
        Assert.Equal(Journals.NameOf(Journals.Sales), sd.Journal);
        Assert.Equal(5934.00m, sd.Total);
        Assert.Equal("1012601000085", sd.PartnerFiscalCode);
        if (sp.CanCreate)
        {
            var saleDone = await svc.CreateDocumentsAsync(co.Id, sale.Item.Id);
            var sj = await InJournal(Assert.Single(saleDone.Documents).DocumentId);
            Line($"Creat: {sj.TypeName} nr. {sj.Number} din {sj.DocDate:dd.MM.yyyy}, {sj.Partner}, {sj.Total:0.00}, jurnalul „{Journals.NameOf(sj.Journal)}”");
            Assert.Equal(Journals.Sales, sj.Journal);
            Assert.Equal(5934.00m, sj.Total);
        }
        else
        {
            // contul de venit al serviciului nu se ghicește: utilizatorul îl completează în formularul documentului
            Line("De completat în formular: " + string.Join(" | ", sp.Unresolved));
            var draft = await svc.BuildDraftAsync(co.Id, sale.Item.Id);
            var accounts = (await new ChartService(t.Db, admin).ListAsync(co.Id)).ToDictionary(a => a.Code);
            var s = Assert.Single(draft.Stock);
            foreach (var l in s.Lines.Where(l => l.RevenueAccountId is null)) l.RevenueAccountId = accounts["611.3"].Id;
            s.WarehouseId ??= warehouse.Base.Id;
            var saved = await stock.SaveAsync(s, post: false);
            await svc.LinkDocumentAsync(co.Id, sale.Item.Id, saved.Header.Id);
            var sj = await InJournal(saved.Header.Id);
            Line($"Completat și salvat: {sj.TypeName} nr. {sj.Number}, {sj.Total:0.00}, jurnalul „{Journals.NameOf(sj.Journal)}”");
            Assert.Equal(Journals.Sales, sj.Journal);
        }

        // ---------------------------------------------------------- Банк: extrasul bancar
        Case(4, "Импорт банковских документов — extrasul MAIB 09.02.2026");
        // regula firmei: în 1C, Gristefauto trece comisioanele bancare pe 713.8.2 (setarea din fișa firmei)
        await new CompanySettingService(t.Db, admin).SetAsync(co.Id, CompanySettingKeys.BankCommissionAccount, new DateOnly(2000, 1, 1), "713.8.2");
        Line("Setarea firmei: contul comisioanelor bancare = 713.8.2 (ca în baza 1C a firmei).");
        var st = await Load(F("2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf"), PdfImportCategories.Bank);
        Assert.DoesNotContain(st.Checks, c => c.Group == "Categorie");
        var bp = await svc.PreviewAsync(co.Id, st.Item.Id);
        Line("Formularul de verificare:\n```\n" + PdfImportConfirm(bp) + "\n```");
        Assert.All(bp.Documents, d => Assert.Equal(Journals.NameOf(Journals.Bank), d.Journal));
        var txLines = bp.Documents.SelectMany(d => d.Lines).ToList();
        Assert.Equal(st.Recognition!.Transactions.Count, txLines.Count);   // fiecare tranzacție — rândul ei
        Assert.Equal(1, txLines.Count(l => l.Direction == "Поступление на расчетный счет"));
        Assert.Equal(17, txLines.Count(l => l.Direction == "Списание с расчетного счета"));
        Assert.All(txLines, l => Assert.False(string.IsNullOrEmpty(l.Accounts)));
        // destinația plății citită complet: cuvintele rupte de bancă la 35 de caractere sunt refăcute
        Assert.DoesNotContain(txLines, l => l.Text.Contains("Factu ra") || l.Text.Contains("confor m") || l.Text.Contains("obl igatorie"));
        Assert.Contains(txLines, l => l.Text.Contains("conform Factura/Cont de plata/Invoice Nr.1 din 30-01-2026"));
        Assert.Contains(txLines, l => l.Text.Contains("GRISTEFAUTO S.R.L.//Prime de asigurare obligatorie de asistenta medicala in forma"));
        // „Com.Plati…” / „Comision…” → contul comisioanelor din setarea firmei
        var commissions = txLines.Where(l => l.Text.Contains("Com.Plati") || l.Text.Contains("Com. Plati") || l.Text.Contains("Comision admin")).ToList();
        Assert.Equal(9, commissions.Count);
        Assert.All(commissions, l => Assert.Equal("713.8.2", l.Accounts));
        if (bp.CanCreate)
        {
            var stDone = await svc.CreateDocumentsAsync(co.Id, st.Item.Id);
            foreach (var d in stDone.Documents)
            {
                var j = await InJournal(d.DocumentId);
                Assert.Equal(Journals.Bank, j.Journal);
                Line($"Creat: {j.TypeName} nr. {j.Number} din {j.DocDate:dd.MM.yyyy}, {j.Total:0.00}, jurnalul „{Journals.NameOf(j.Journal)}”");
            }
            Assert.Equal(52970.92m, stDone.Documents.Sum(x => x.Total));
        }
        else Line("De completat: " + string.Join(" | ", bp.Unresolved));

        // ---------------------------------------------------------- repetarea nu creează duplicate
        Case(5, "Importul repetat");
        var again = await Assert.ThrowsAsync<ValidationException>(() => Load(F("EBO000017472.pdf"), PdfImportCategories.Purchase));
        Line("Același PDF încărcat din nou: " + again.Errors[0]);
        await Assert.ThrowsAsync<DomainException>(() => svc.CreateDocumentsAsync(co.Id, pin.Item.Id));
        Line("„Создать документ” pe un import deja creat: refuzat.");
        Assert.Equal(1, await Partners("1011600029422"));
        Assert.Equal(2, (await svc.ListAsync(co.Id, PdfImportCategories.Sales)).Count + (await svc.ListAsync(co.Id, PdfImportCategories.Purchase)).Count);

        var report = Environment.GetEnvironmentVariable("CE_PDF_IMPORT_REPORT") is { Length: > 0 } rp
            ? Path.Combine(Path.GetDirectoryName(rp)!, "import_categories_report.md") : Path.Combine(Path.GetTempPath(), "import_categories_report.md");
        await File.WriteAllTextAsync(report, _log.ToString());
    }

    private static string PdfImportConfirm(PdfCreationPreview p) => CE.Tests.PreviewText.Of(p);

    [Fact]
    public async Task Import_real_Gristefauto_documents_all_16_cases()
    {
        if (string.IsNullOrEmpty(Docs) || !File.Exists(F("EBO000017472.pdf"))) return;   // fără documentele reale testul nu are ce verifica
        await using var t = await pg.CreateDatabaseAsync();
        var admin = await t.SessionAsync();
        var co = await new CompanyService(t.Db, admin).SaveAsync(new Company
        {
            Name = "Gristefauto SRL", LegalForm = "SRL", FiscalCode = "1019600055939", IsVatPayer = false,
        });
        var catalogs = new CatalogService(t.Db, admin);
        var warehouse = await catalogs.SaveAsync(co.Id, "accountable", new CatalogItem
        {
            Base = new AnalyticItem { KindCode = "accountable", Name = "Depozit" }, Values = { ["place_kind"] = "warehouse" },
        });
        var ocr = new WindowsOcrEngine();
        var svc = new PdfImportService(t.Db, admin, ocr);
        var accounts = (await new ChartService(t.Db, admin).ListAsync(co.Id)).ToDictionary(a => a.Code);
        _log.AppendLine("# Testul importului din PDF pe documentele reale Gristefauto SRL").AppendLine($"Rulat: {DateTime.Now:dd.MM.yyyy HH:mm}; OCR: {ocr.Description}");

        async Task<PdfImportDetail> Load(string file)
        {
            var id = await svc.UploadAsync(co.Id, Path.GetFileName(file), await File.ReadAllBytesAsync(file));
            return await svc.RecognizeAsync(co.Id, id);
        }

        // ------------------------------------------------------------ 1. extras bancar
        Case(1, "Încărcarea unui PDF bancar (extras MAIB 09.02.2026)");
        var stFile = F("2026_02_09_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf");
        var stBytes = await File.ReadAllBytesAsync(stFile);
        var stId = await svc.UploadAsync(co.Id, Path.GetFileName(stFile), stBytes);
        var loaded = await svc.GetAsync(co.Id, stId);
        Assert.Equal(PdfImportStatus.Loaded, loaded.Item.Status);
        Assert.Equal(stBytes, await svc.GetFileAsync(co.Id, stId));
        var st = await svc.RecognizeAsync(co.Id, stId);
        var r = st.Recognition!;
        Line($"Stare după încărcare: {loaded.Item.StatusName}; după recunoaștere: {st.Item.StatusName}; verificare: {st.Item.VerificationState}");
        Line("| Document | Câmp | În PDF | Extras | Rezultat |\n|---|---|---|---|---|");
        Cmp("Extras 09.02.2026", "Tip", r.Kind, PdfDocKinds.BankStatement);
        Cmp("Extras 09.02.2026", "Titular IDNO", r.Holder.FiscalCode, "1019600055939");
        Cmp("Extras 09.02.2026", "IBAN", r.Holder.Iban, "MD46AG000000022513859416");
        Cmp("Extras 09.02.2026", "Banca (IDNO)", r.Supplier.FiscalCode, "1002600003778");
        Cmp("Extras 09.02.2026", "Sold inițial", r.OpeningBalance, 73398.16m);
        Cmp("Extras 09.02.2026", "Total intrări", r.Transactions.Where(x => x.Direction > 0).Sum(x => x.Amount), 10000.00m);
        Cmp("Extras 09.02.2026", "Total ieșiri", r.Transactions.Where(x => x.Direction < 0).Sum(x => x.Amount), 42970.92m);
        Cmp("Extras 09.02.2026", "Sold final", r.ClosingBalance, 40427.24m);
        Cmp("Extras 09.02.2026", "Nr. tranzacții", r.Transactions.Count, 18);
        Assert.Equal(PdfDocKinds.BankStatement, r.Kind);
        Assert.Equal(18, r.Transactions.Count);
        Assert.DoesNotContain(st.Checks, c => c.Group == "Sume și TVA" && c.Severity == CheckSeverity.Error);

        // ------------------------------------------------------------ 2-3. încasare și plată
        Case(2, "Identificarea unei încasări");
        var inflow = r.Transactions.Single(x => x.Direction > 0);
        Line($"Încasare: {inflow.Date:dd.MM.yyyy} {inflow.Amount} de la {inflow.CounterpartyName} (IDNO {inflow.CounterpartyFiscalCode}), categoria {inflow.Category}, „{inflow.Purpose}”");
        Assert.Equal(10000.00m, inflow.Amount);
        Case(3, "Identificarea unei plăți");
        var outs = r.Transactions.Where(x => x.Direction < 0).ToList();
        foreach (var g in outs.GroupBy(x => x.Category)) Line($"Plăți „{g.Key}”: {g.Count()} în sumă de {g.Sum(x => x.Amount):0.00}");
        var partnerPay = outs.First(x => x.Category == "partner");
        Line($"Exemplu: {partnerPay.Date:dd.MM.yyyy} −{partnerPay.Amount} către {partnerPay.CounterpartyName} (IDNO {partnerPay.CounterpartyFiscalCode}, IBAN {partnerPay.CounterpartyIban}), doc. {partnerPay.DocNumber}");
        Assert.True(outs.Count == 17 && outs.All(x => x.Amount > 0));
        Assert.Contains(outs, x => x.Category == "commission");

        // ------------------------------------------------------------ 4. factură de intrare
        Case(4, "Încărcarea unei facturi de intrare (e-Factura EBO000017472)");
        var pin = await Load(F("EBO000017472.pdf"));
        var p = pin.Recognition!;
        Line("| Document | Câmp | În PDF | Extras | Rezultat |\n|---|---|---|---|---|");
        Cmp("EBO000017472", "Tip", p.Kind, PdfDocKinds.PurchaseInvoice);
        Cmp("EBO000017472", "Seria, nr.", p.DocNumber, "EBO000017472");
        Cmp("EBO000017472", "Cumpărător IDNO", p.Buyer.FiscalCode, "1019600055939");
        Cmp("EBO000017472", "Fără TVA", p.NetTotal, 5809.93m);
        Cmp("EBO000017472", "TVA", p.VatTotal, 1161.98m);
        Cmp("EBO000017472", "Total", p.Total, 6971.91m);
        Line($"Furnizor: {p.Supplier.Name} | IDNO {p.Supplier.FiscalCode} | TVA {p.Supplier.VatCode} | {p.Supplier.Address} | {p.Supplier.Iban}; data {p.DocDate:dd.MM.yyyy}, livrare {p.DeliveryDate:dd.MM.yyyy}; rânduri: {p.Lines.Count}");
        Assert.Equal(PdfDocKinds.PurchaseInvoice, p.Kind);
        Assert.Equal(6971.91m, p.Total);

        // ------------------------------------------------------------ 5. factură de ieșire
        Case(5, "Încărcarea unei facturi de ieșire (e-Factura emisă de Gristefauto)");
        PdfImportDetail? sale = null;
        foreach (var name in new[] { "EBK000795271.pdf", "EBL000781959.pdf", "EBH000624694.pdf", "EBK000167302.pdf", "EBM000419643.pdf" })
        {
            if (!File.Exists(F(name))) continue;
            var d = await Load(F(name));
            Line($"{name}: {d.Item.KindName}, nr. {d.Item.DocNumber}, {d.Item.DocDate:dd.MM.yyyy}, cumpărător {d.Item.PartnerName} ({d.Item.PartnerFiscalCode}), total {d.Item.Amount}, TVA {d.Item.VatAmount}; {d.Item.VerificationState}");
            if (sale is null && d.Recognition!.Kind == PdfDocKinds.SalesInvoice && d.Checks.All(c => c.Severity != CheckSeverity.Error)) sale = d;
        }
        Assert.NotNull(sale);
        Assert.Equal(PdfDocKinds.SalesInvoice, sale!.Recognition!.Kind);
        Assert.Matches("^[A-Z]{3}[0-9]{9}$", sale.Recognition.DocNumber!);
        Assert.Equal("1019600055939", sale.Recognition.Supplier.FiscalCode);

        // ------------------------------------------------------------ 6. PDF scanat
        Case(6, "Recunoașterea PDF-urilor scanate (OCR local)");
        if (Directory.Exists(Scans) && ocr.IsAvailable)
        {
            foreach (var f in Directory.GetFiles(Scans, "*.pdf").OrderBy(x => x))
            {
                var d = await Load(f);
                var rr = d.Recognition;
                Line($"{Path.GetFileName(f)}: text={rr?.TextSource}, tip={d.Item.KindName}, nr={rr?.DocNumber}, data={rr?.DocDate:dd.MM.yyyy}, total={rr?.Total}, " +
                     $"furnizor={rr?.Supplier.Name}/{rr?.Supplier.FiscalCode}, cumpărător={rr?.Buyer.Name}/{rr?.Buyer.FiscalCode}, rânduri={rr?.Lines.Count}; {d.Item.VerificationState}; {d.Error}");
                Assert.True(rr is null || rr.TextSource is "ocr" or "mixed" or "text");
                if (rr is not null && rr.TextSource != "text") Assert.Contains(d.Checks, c => c.Message.Contains("OCR"));
            }
        }
        else Line("OCR indisponibil sau folderul „facturi scan” lipsește: caz NETESTAT.");

        // ------------------------------------------------------------ 7-8. TVA și produse
        Case(7, "Extragerea TVA-ului");
        var vatOk = p.Lines.All(l => l.VatRate == 20m && Math.Abs(decimal.Round(l.Amount * 0.2m, 2) - l.VatAmount) <= 0.01m);
        Line($"EBO000017472: cote {string.Join(", ", p.Lines.Select(l => l.VatRate?.ToString("0.##") ?? "-").Distinct())}; TVA pe rânduri {p.Lines.Sum(l => l.VatAmount):0.00} = TVA total {p.VatTotal:0.00}");
        Assert.True(vatOk);
        Assert.Equal(p.VatTotal, p.Lines.Sum(l => l.VatAmount));
        var pro = await Load(F("Счет на оплату № 10999 от 25.05.2026.pdf"));
        Line($"Счет на оплату № 10999 (prețuri cu TVA inclus): total {pro.Recognition!.Total}, TVA inclus {pro.Recognition.VatTotal}");
        Line("| Document | Câmp | În PDF | Extras | Rezultat |\n|---|---|---|---|---|");
        Cmp("Счет 10999", "Total", pro.Recognition.Total, 5419.00m);
        Cmp("Счет 10999", "TVA inclus", pro.Recognition.VatTotal, 903.17m);
        Cmp("Счет 10999", "Tip", pro.Recognition.Kind, PdfDocKinds.Proforma);

        Case(8, "Extragerea produselor din tabele");
        var two = await Load(F("EBF000435712.pdf"));
        foreach (var l in two.Recognition!.Lines) Line($"EBF000435712: {l.Name} | {l.Unit} | {l.Quantity} × {l.Price} = {l.Amount} + TVA {l.VatRate}% {l.VatAmount} = {l.Total}");
        foreach (var l in p.Lines) Line($"EBO000017472: {l.Name} | {l.Unit} | {l.Quantity} × {l.Price} = {l.Amount} + TVA {l.VatRate}% {l.VatAmount} = {l.Total}");
        Line("| Document | Câmp | În PDF | Extras | Rezultat |\n|---|---|---|---|---|");
        Cmp("EBF000435712", "Nr. rânduri", two.Recognition.Lines.Count, 2);
        Cmp("EBF000435712", "Fără TVA", two.Recognition.NetTotal, 1554.98m);
        Cmp("EBF000435712", "TVA", two.Recognition.VatTotal, 311.00m);
        Cmp("EBF000435712", "Total", two.Recognition.Total, 1865.98m);
        Assert.Equal(2, two.Recognition.Lines.Count);
        Assert.All(p.Lines, l => Assert.False(string.IsNullOrWhiteSpace(l.Name)));

        // ------------------------------------------------------------ 9. totaluri
        Case(9, "Verificarea totalurilor");
        Assert.Contains(pin.Checks, c => c.Severity == CheckSeverity.Ok && c.Message.Contains("suma rândurilor"));
        foreach (var c in pin.Checks.Where(c => c.Group == "Sume și TVA")) Line($"EBO000017472 [{c.Severity}] {c.Message}");
        // totalul alterat (ca la o citire greșită) trebuie semnalat ca eroare
        await using (var c = new NpgsqlConnection(t.ConnectionString))
        {
            await c.OpenAsync();
            await c.ExecuteAsync("update imp.pdf_import set recognition = jsonb_set(recognition, '{Total}', '6971.19') where id=@id", new { id = two.Item.Id });
        }
        var tampered = await svc.VerifyAsync(co.Id, two.Item.Id);
        var totErr = tampered.Checks.FirstOrDefault(c => c.Severity == CheckSeverity.Error && c.Group == "Sume și TVA");
        Line($"Total alterat 6971.19 în EBF000435712 → {totErr?.Message}");
        Assert.NotNull(totErr);
        Assert.Equal(PdfImportStatus.NeedsReview, tampered.Item.Status);
        Assert.Equal(FieldStatus.Mismatch, tampered.Recognition!.Field("total")!.Status);
        await svc.RecognizeAsync(co.Id, two.Item.Id);   // re-recunoașterea refac valorile din PDF-ul original

        // ------------------------------------------------------------ 10. parteneri
        Case(10, "Identificarea partenerilor (după codul fiscal)");
        foreach (var c in pin.Checks.Where(c => c.Group == "Partener")) Line($"[{c.Severity}] {c.Message}");
        Assert.NotNull(p.Supplier.FiscalCode);
        Assert.True(PdfValues.IdnoValid(p.Supplier.FiscalCode!));

        // ------------------------------------------------------------ 12. creare documente (și 16. documente incomplete)
        Case(12, "Crearea documentelor în baza de date");
        var created = new List<(string What, Guid ImportId)>();
        async Task<PdfImportDetail> CreateOrComplete(PdfImportDetail d, string what)
        {
            try
            {
                var res = await svc.CreateDocumentsAsync(co.Id, d.Item.Id);
                Line($"{what}: creat automat — " + string.Join("; ", res.Documents.Select(x => $"{x.TypeName} nr. {x.Number} din {x.DocDate:dd.MM.yyyy}, {x.Total:0.00}")));
                created.Add((what, d.Item.Id));
                return res;
            }
            catch (ValidationException ex) when (ex.Errors[0].StartsWith("Documentul nu poate fi creat automat"))
            {
                // cazul 16: date care nu pot fi deduse sigur — utilizatorul completează documentul pregătit, apoi îl salvează
                Line($"{what}: NU s-a creat automat; de completat: " + string.Join(" | ", ex.Errors.Skip(1)));
                var draft = await svc.BuildDraftAsync(co.Id, d.Item.Id);
                Guid? docId = null;
                foreach (var s in draft.Stock)
                {
                    foreach (var l in s.Lines.Where(l => l.AccountId is null)) l.AccountId = accounts["714.7"].Id;   // „utilizatorul” alege contul de cheltuieli
                    s.WarehouseId ??= warehouse.Base.Id;
                    docId = (await new StockService(t.Db, admin).SaveAsync(s, post: false)).Header.Id;
                    await svc.LinkDocumentAsync(co.Id, d.Item.Id, docId.Value);
                }
                foreach (var b in draft.Bank)
                {
                    foreach (var l in b.Lines.Where(l => l.CorrAccountId is null)) l.CorrAccountId = accounts["714.7"].Id;
                    docId = (await new BankCashService(t.Db, admin).SaveBankStatementAsync(b, post: false)).Header.Id;
                    await svc.LinkDocumentAsync(co.Id, d.Item.Id, docId.Value);
                }
                Assert.NotNull(docId);
                created.Add((what, d.Item.Id));
                var res = await svc.GetAsync(co.Id, d.Item.Id);
                Line($"{what}: completat și salvat din formularul pregătit — " + string.Join("; ", res.Documents.Select(x => $"{x.TypeName} nr. {x.Number}, {x.Total:0.00}")));
                return res;
            }
        }
        var pinDoc = await CreateOrComplete(pin, "Factura de intrare EBO000017472");
        Assert.Single(pinDoc.Documents);
        Assert.Equal(6971.91m, pinDoc.Documents[0].Total);
        Assert.False(pinDoc.Documents[0].Posted);
        var saleDoc = await CreateOrComplete(sale, $"Factura de ieșire {sale.Recognition.DocNumber}");
        Assert.Equal(sale.Recognition.Total, saleDoc.Documents.Sum(x => x.Total));
        var stDoc = await CreateOrComplete(st, "Extrasul 09.02.2026");
        Line($"Extrasul 09.02.2026 → {stDoc.Documents.Count} extrase (câte unul pe zi), total rânduri {stDoc.Documents.Sum(x => x.Total):0.00}");
        Assert.Equal(52970.92m, stDoc.Documents.Sum(x => x.Total));
        await using (var c = new NpgsqlConnection(t.ConnectionString))
        {
            await c.OpenAsync();
            var refs = await c.ExecuteScalarAsync<int>("select count(*) from doc.document where company_id=@co and external_ref like 'PDF:%'", new { co = co.Id });
            var parties = await c.QueryAsync<(string Code, int N)>("""
                select p.fiscal_code, count(*)::int from ref.counterparty p join ref.analytic a on a.id=p.id where a.company_id=@co group by 1 having count(*) > 1
                """, new { co = co.Id });
            Line($"Documente cu legătura PDF (external_ref): {refs}; parteneri cu IDNO dublat în nomenclator: {parties.Count()}");
            Assert.Empty(parties);
        }

        // ------------------------------------------------------------ 11. duplicate
        Case(11, "Detectarea documentelor duplicate");
        var dupFile = await Assert.ThrowsAsync<ValidationException>(() => svc.UploadAsync(co.Id, "copie.pdf", stBytes));
        Line("Același fișier încărcat din nou: " + dupFile.Errors[0]);
        // aceeași factură dintr-un alt fișier (alt hash) — deja înregistrată
        var copyName = new[] { "EBI000923902 (1).pdf", "EBG000791376 (1).pdf", "EBE000577133 (1).pdf" }.FirstOrDefault(n => File.Exists(F(n)));
        if (copyName is not null && File.ReadAllBytes(F(copyName)).SequenceEqual(File.ReadAllBytes(F(copyName.Replace(" (1)", ""))))) Line($"{copyName} este identic octet cu octet cu originalul.");
        await Assert.ThrowsAsync<ValidationException>(() => Load(F("EBO000017472.pdf")));   // a doua încărcare a aceleiași facturi
        // extrasul următor (01.03.2026) acoperă și zilele deja înregistrate
        var st2 = await Load(F("2026_03_01_MD46AG000000022513859416_CURRENT_ACCOUNT_STATEMENT_RO.pdf"));
        foreach (var c in st2.Checks.Where(c => c.Group == "Duplicate")) Line($"Extras 01.03.2026 [{c.Severity}] {c.Message}");
        var excluded = st2.Recognition!.Transactions.Count(x => x.Note?.StartsWith("Deja") == true);
        Line($"Extras 01.03.2026: {st2.Recognition.Transactions.Count} tranzacții, dintre care {excluded} deja înregistrate (din extrasul 09.02.2026)");
        Assert.Contains(st2.Checks, c => c.Group == "Duplicate");
        // ordinul de plată și factura: același număr de la același partener, a doua oară
        var po = await Load(F("FT261453967383_1_payment_order.pdf"));
        Line("| Document | Câmp | În PDF | Extras | Rezultat |\n|---|---|---|---|---|");
        Cmp("FT261453967383", "Tip", po.Recognition!.Kind, PdfDocKinds.PaymentOrder);
        Cmp("FT261453967383", "Nr.", po.Recognition.DocNumber, "78");
        Cmp("FT261453967383", "Suma", po.Recognition.Total, 5419.00m);
        Cmp("FT261453967383", "Plătitor IBAN", po.Recognition.Holder.Iban, "MD46AG000000022513859416");
        Line($"Beneficiar: {po.Recognition.Beneficiary.Name} | {po.Recognition.Beneficiary.FiscalCode} | {po.Recognition.Beneficiary.Iban}; destinația: {po.Recognition.Field("purpose")?.Value}");
        var poDoc = await CreateOrComplete(po, "Ordinul de plată nr. 78");
        Assert.Equal(5419.00m, poDoc.Documents.Single().Total);
        var po2 = await Load(F("FT261881508700_93_1_D_payment_order.pdf"));
        Cmp("FT261881508700", "Nr.", po2.Recognition!.DocNumber, "93");
        Cmp("FT261881508700", "Suma", po2.Recognition.Total, 18180.32m);
        var reverify = await svc.VerifyAsync(co.Id, two.Item.Id);
        Line($"EBF000435712 după re-recunoaștere: {reverify.Item.VerificationState}");

        // ------------------------------------------------------------ 13. jurnale
        Case(13, "Afișarea documentelor în jurnalele existente");
        var journal = await new DocumentJournal(t.Db, admin).ListAsync(co.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), null);
        var ids = created.SelectMany(x => svc.GetAsync(co.Id, x.ImportId).Result.Documents.Select(d => d.DocumentId)).ToHashSet();
        var shown = journal.Where(j => ids.Contains(j.Id)).ToList();
        foreach (var j in shown.Take(12)) Line($"Jurnal: {j.TypeName} nr. {j.Number} din {j.DocDate:dd.MM.yyyy} | {j.Partner} | {j.Total:0.00} | {(j.IsPosted ? "contabilizat" : "necontabilizat")} | {j.Comment}");
        Assert.Equal(ids.Count, shown.Count);

        // ------------------------------------------------------------ 14. PDF original din document
        Case(14, "Deschiderea PDF-ului original din documentul contabil");
        var anyDoc = pinDoc.Documents[0].DocumentId;
        var back = await svc.FindByDocumentAsync(co.Id, anyDoc);
        Assert.Equal(pin.Item.Id, back);
        Assert.Equal(await File.ReadAllBytesAsync(F("EBO000017472.pdf")), await svc.GetFileAsync(co.Id, back!.Value));
        var img = await svc.RenderPageAsync(co.Id, back.Value, 1, 1.0);
        Line($"Documentul {pinDoc.Documents[0].Number} → importul {back} → PDF original identic octet cu octet; pagina 1 randată {img.Width}×{img.Height} px");
        Assert.True(img.Width > 100 && img.Height > 100);

        // ------------------------------------------------------------ 15. contabilizare
        Case(15, "Confirmarea și contabilizarea documentelor");
        var op = await t.SessionAsync(Permissions.Roles.Operator);
        await t.GrantAsync(admin, op, co.Id);
        await Assert.ThrowsAsync<AccessDeniedException>(() => new PdfImportService(t.Db, op, null).PostAsync(co.Id, pin.Item.Id));
        Line("Operatorul (fără dreptul de contabilizare) este refuzat la „Провести”.");
        foreach (var (what, id) in created.Where(x => !x.What.StartsWith("Ordinul")))
        {
            var res = await svc.PostAsync(co.Id, id);
            Line($"{what}: {res.Item.AccountingState} ({res.Item.StatusName})");
            Assert.Equal(PdfImportStatus.Posted, res.Item.Status);
            Assert.All(res.Documents, d => Assert.True(d.Posted));
        }
        await Assert.ThrowsAsync<DomainException>(() => svc.PostAsync(co.Id, po.Item.Id));
        Line("Ordinul de plată nu se contabilizează (plata se înregistrează din extras) — refuz corect.");
        var tb = await new ReportService(t.Db, admin).TrialBalanceAsync(co.Id, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        Line($"Balanța de verificare 2026: rulaj debit {tb.Total.TurnoverDt:0.00} = rulaj credit {tb.Total.TurnoverCt:0.00}");
        Assert.Equal(tb.Total.TurnoverDt, tb.Total.TurnoverCt);
        Assert.True(tb.Total.TurnoverDt > 0);

        // ------------------------------------------------------------ 16. incomplete și erori
        Case(16, "Gestionarea documentelor incomplete și a erorilor");
        var draftInv = await Load(F("14131d13-4ca0-424b-96b6-0988687428c0.pdf"));
        foreach (var c in draftInv.Checks.Where(c => c.Severity == CheckSeverity.Error)) Line($"Ciornă e-Factura fără număr: {c.Message}");
        Assert.Contains(draftInv.Checks, c => c.Severity == CheckSeverity.Error && c.Message.Contains("ciornă"));
        var refused = await Assert.ThrowsAsync<ValidationException>(() => svc.CreateDocumentsAsync(co.Id, draftInv.Item.Id));
        Line("Crearea documentului din ciornă: refuzată — " + refused.Errors[0]);
        var foreignFile = Directory.GetFiles(Docs!, "*MD55AG000000022513561561*.pdf").OrderBy(x => x).FirstOrDefault();
        if (foreignFile is not null)
        {
            var fd = await Load(foreignFile);
            Line($"Extrasul altei firme ({Path.GetFileName(foreignFile)}): {fd.Item.KindName}; " + fd.Checks.First(c => c.Group == "Firma").Message);
            Assert.Equal(PdfDocKinds.Foreign, fd.Item.DocKind);
            await Assert.ThrowsAsync<ValidationException>(() => svc.CreateDocumentsAsync(co.Id, fd.Item.Id));
        }
        var notPdf = await Assert.ThrowsAsync<ValidationException>(() => svc.UploadAsync(co.Id, "x.pdf", Encoding.UTF8.GetBytes("nu este pdf")));
        Line("Fișier care nu este PDF: " + notPdf.Errors[0]);
        var viewer = await t.SessionAsync(Permissions.Roles.Viewer);
        await t.GrantAsync(admin, viewer, co.Id);
        await Assert.ThrowsAsync<AccessDeniedException>(() => new PdfImportService(t.Db, viewer, null).UploadAsync(co.Id, "a.pdf", stBytes));
        await Assert.ThrowsAsync<AccessDeniedException>(() => new PdfImportService(t.Db, viewer, null).GetFileAsync(co.Id, stId));
        Line("Utilizatorul cu drept doar de vizualizare: nu poate încărca și nu poate deschide PDF-urile (refuz).");
        await Assert.ThrowsAsync<DomainException>(() => svc.DeleteAsync(co.Id, pin.Item.Id));
        await Assert.ThrowsAsync<DomainException>(() => svc.RecognizeAsync(co.Id, pin.Item.Id));
        Line("Importul cu documente create nu se poate șterge și nu se poate re-recunoaște (PDF-ul original rămâne).");
        await using (var c = new NpgsqlConnection(t.ConnectionString))
        {
            await c.OpenAsync();
            var audit = await c.QueryAsync<(string Action, int N)>("select action, count(*)::int from audit.log where object_type='pdf_import' group by 1 order by 1");
            Line("Jurnalul de audit (pdf_import): " + string.Join(", ", audit.Select(a => $"{a.Action}={a.N}")));
            Assert.Contains(audit, a => a.Action == "open_file");
            Assert.Contains(audit, a => a.Action == "post_documents");
        }

        _log.AppendLine().AppendLine($"Comparații câmp cu câmp: {_ok} corecte, {_bad} diferențe.");
        var outPath = Environment.GetEnvironmentVariable("CE_PDF_IMPORT_REPORT") ?? Path.Combine(Path.GetTempPath(), "pdf_import_test_report.md");
        await File.WriteAllTextAsync(outPath, _log.ToString());
        Assert.Equal(0, _bad);
    }
}

/// <summary>Textul formularului de verificare (aceleași informații ca fereastra „Проверка документа”), pentru raportul testului.</summary>
internal static class PreviewText
{
    public static string Of(PdfCreationPreview p)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Tip PDF: {PdfDocKinds.NameOf(p.Kind)}; categoria: {PdfImportCategories.NameOf(p.Category)}; se creează în: {p.Target}");
        foreach (var d in p.Documents)
        {
            sb.AppendLine($"{d.TypeName} nr. {d.Number} din {d.Date:dd.MM.yyyy} — jurnalul {d.Journal}; partener {d.Partner} ({d.PartnerFiscalCode}); depozit {d.Warehouse}; " +
                          $"fără TVA {d.Net:0.00}, TVA {d.Vat:0.00}, total {d.Total:0.00}; {d.Accounts}");
            foreach (var l in d.Lines)
                sb.AppendLine($"   {l.Direction} {l.Text} | {l.Unit} | {l.Quantity} × {l.Price} = {l.Amount:0.00} | TVA {l.VatRate} {l.Vat:0.00} | total {l.Total:0.00} | conturi {l.Accounts}");
        }
        sb.AppendLine($"PDF: total {p.PdfTotal:0.00}, TVA {p.PdfVat:0.00}");
        foreach (var x in p.Differences) sb.AppendLine("Diferență: " + x);
        foreach (var x in p.NewCatalogItems) sb.AppendLine("Nou în nomenclator: " + x);
        foreach (var x in p.Errors) sb.AppendLine("EROARE: " + x);
        foreach (var x in p.Unresolved) sb.AppendLine("De completat: " + x);
        foreach (var x in p.Warnings) sb.AppendLine("Avertisment: " + x);
        foreach (var x in p.Notes) sb.AppendLine("Notă: " + x);
        return sb.ToString().TrimEnd();
    }
}
