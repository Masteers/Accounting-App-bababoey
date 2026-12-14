using System.Text.RegularExpressions;
using CE.Platform.Common;
using CE.Platform.PdfImport;
using Dapper;
using Npgsql;
using static CE.Infrastructure.PdfImport.PdfValues;

namespace CE.Infrastructure.PdfImport;

/// <summary>Datele firmei curente folosite la verificare.</summary>
internal sealed class CompanyFacts
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? FiscalCode { get; set; }
    public string? VatCode { get; set; }
    public bool IsVatPayer { get; set; }
    public List<string> Ibans { get; set; } = [];

    public CompanyIdentity Identity => new(Name, FiscalCode, Ibans);

    public static async Task<CompanyFacts> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId)
    {
        var f = await c.QuerySingleAsync<CompanyFacts>("select id, name, fiscal_code, vat_code, is_vat_payer from core.company where id=@companyId", new { companyId }, tx);
        f.FiscalCode = string.IsNullOrWhiteSpace(f.FiscalCode) ? null : f.FiscalCode.Trim();
        f.Ibans = (await c.QueryAsync<string>("""
            select upper(replace(b.iban, ' ', '')) from ref.bank_account b join ref.analytic a on a.id = b.id
             where a.company_id=@companyId and not a.is_marked_deleted and b.iban is not null
            """, new { companyId }, tx)).ToList();
        return f;
    }
}

/// <summary>
/// Verificările unui document recunoscut: firma (după IDNO/IBAN), partenerii (după codul fiscal), sumele și TVA (cu toleranțe de rotunjire),
/// datele și perioada, numărul, duplicatele (alte importuri și documentele deja înregistrate). Erorile blochează crearea documentului.
/// </summary>
internal static class PdfImportVerifier
{
    private const string Company = "Firma";
    private const string Partner = "Partener";
    private const string Sums = "Sume și TVA";
    private const string Dates = "Date și număr";
    private const string Dup = "Duplicate";
    private const string Read = "Recunoaștere";

    public static async Task<List<ImportCheck>> VerifyAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid importId, CompanyFacts co, RecognitionResult r,
        string fileSha256)
    {
        var checks = new List<ImportCheck>();
        void Add(string g, string s, string m, string? f = null) => checks.Add(new ImportCheck(g, s, m, f));

        // ---------------------------------------------------------------- recunoaștere
        if (r.TextSource == "ocr") Add(Read, CheckSeverity.Warning, "Documentul a fost citit prin OCR (scanat): verificați toate câmpurile cu documentul original.");
        else if (r.TextSource == "mixed") Add(Read, CheckSeverity.Warning, "Unele pagini au fost citite prin OCR: verificați câmpurile marcate.");
        var low = r.Fields.Where(f => f.Value is not null && f.Confidence < 0.6).ToList();
        if (low.Count > 0) Add(Read, CheckSeverity.Warning, $"{low.Count} câmpuri au încredere scăzută: " + string.Join(", ", low.Select(f => f.Label)) + ".");
        foreach (var w in r.Warnings) Add(Read, CheckSeverity.Info, w);

        // ---------------------------------------------------------------- firma
        if (co.FiscalCode is null)
            Add(Company, CheckSeverity.Error, "Firma curentă nu are cod fiscal (IDNO) în fișa firmei: documentele nu pot fi atribuite în siguranță. Completați Справочник → Организации.");
        switch (r.Kind)
        {
            case PdfDocKinds.Foreign:
                Add(Company, CheckSeverity.Error, "Documentul nu aparține firmei curente: " + r.KindReason);
                break;
            case PdfDocKinds.Unknown:
                Add(Company, CheckSeverity.Error, "Tipul documentului nu a fost recunoscut: " + (r.KindReason ?? "format necunoscut") + ".");
                break;
            default:
                Add(Company, CheckSeverity.Ok, r.KindReason ?? "Firma identificată.");
                break;
        }
        var ours = r.Kind switch
        {
            PdfDocKinds.PurchaseInvoice => r.Buyer,
            PdfDocKinds.SalesInvoice => r.Supplier,
            PdfDocKinds.BankStatement or PdfDocKinds.PaymentOrder => co.Identity.IsCompany(r.Holder) ? r.Holder : co.Identity.IsCompany(r.Beneficiary) ? r.Beneficiary : null,
            PdfDocKinds.Proforma => co.Identity.IsCompany(r.Buyer) ? r.Buyer : co.Identity.IsCompany(r.Supplier) ? r.Supplier : null,
            _ => null,
        };
        if (ours is not null)
        {
            if (ours.Iban is not null && co.Ibans.Count > 0 && !co.Ibans.Contains(ours.Iban))
                Add(Company, CheckSeverity.Warning, $"IBAN-ul firmei din document ({ours.Iban}) nu există în conturile bancare ale firmei.", "iban");
            else if (ours.Iban is not null && co.Ibans.Contains(ours.Iban))
                Add(Company, CheckSeverity.Ok, $"IBAN-ul firmei {ours.Iban} corespunde contului bancar din nomenclator.");
            if (ours.FiscalCode is not null && co.FiscalCode is not null && ours.FiscalCode != co.FiscalCode)
                Add(Company, CheckSeverity.Error, $"Codul fiscal din document ({ours.FiscalCode}) diferă de codul firmei ({co.FiscalCode}).");
        }

        // ---------------------------------------------------------------- partener
        var partner = PartnerOf(r);
        if (partner is not null && r.Kind is PdfDocKinds.PurchaseInvoice or PdfDocKinds.SalesInvoice or PdfDocKinds.PaymentOrder or PdfDocKinds.Proforma)
        {
            var role = r.Kind == PdfDocKinds.SalesInvoice ? "Cumpărătorul" : r.Kind == PdfDocKinds.PaymentOrder ? "Beneficiarul" : "Furnizorul";
            if (partner.FiscalCode is null)
                Add(Partner, r.Kind == PdfDocKinds.Proforma ? CheckSeverity.Warning : CheckSeverity.Error,
                    $"{role}: codul fiscal nu a fost găsit. Partenerul nu se identifică doar după denumire — completați codul fiscal.", "partner_fiscal_code");
            else
            {
                if (!IdnoValid(partner.FiscalCode))
                    Add(Partner, CheckSeverity.Warning, $"{role}: cifra de control a codului fiscal {partner.FiscalCode} nu corespunde (cod greșit sau citit incorect).", "partner_fiscal_code");
                var found = await FindCounterpartiesAsync(c, tx, co.Id, partner.FiscalCode);
                if (found.Count == 1)
                {
                    var p = found[0];
                    Add(Partner, CheckSeverity.Ok, $"{role} există în nomenclator: {p.Name} (cod {p.Code}, IDNO {partner.FiscalCode}).");
                    if (partner.Name is not null && NormName(p.Name) != NormName(partner.Name) && NormName(p.FullName) != NormName(partner.Name))
                        Add(Partner, CheckSeverity.Info, $"Denumirea din document („{partner.Name}”) diferă de cea din nomenclator („{p.Name}”); se folosește partenerul găsit după IDNO.");
                    if (partner.Iban is not null && p.Iban is not null && p.Iban != partner.Iban)
                        Add(Partner, CheckSeverity.Info, $"IBAN-ul partenerului din document ({partner.Iban}) diferă de cel din nomenclator ({p.Iban}).");
                }
                else if (found.Count > 1)
                    Add(Partner, CheckSeverity.Warning, $"În nomenclator există {found.Count} parteneri cu IDNO {partner.FiscalCode}: " + string.Join(", ", found.Select(x => $"{x.Name} ({x.Code})")) +
                        ". Se va folosi primul; eliminați dublurile din Справочник → Контрагенты.");
                else
                    Add(Partner, CheckSeverity.Info, $"{role} {partner.Name} (IDNO {partner.FiscalCode}) nu există în nomenclator: va fi creat la crearea documentului.");
            }
            if (partner.Iban is not null && !IbanValid(partner.Iban))
                Add(Partner, CheckSeverity.Warning, $"IBAN-ul {partner.Iban} are cifrele de control greșite.", "partner_iban");
        }

        // ---------------------------------------------------------------- sume
        switch (r.Kind)
        {
            case PdfDocKinds.PurchaseInvoice or PdfDocKinds.SalesInvoice or PdfDocKinds.Proforma:
                CheckInvoiceSums(r, co, Add);
                break;
            case PdfDocKinds.BankStatement:
                CheckStatementSums(r, Add);
                break;
            case PdfDocKinds.PaymentOrder:
                if (r.Total is not > 0) Add(Sums, CheckSeverity.Error, "Suma ordinului de plată nu a fost găsită.", "total");
                else
                {
                    var words = r.Field("amount_words")?.Value;
                    if (words is not null)
                    {
                        var expected = AmountInWords.Number((long)decimal.Truncate(r.Total.Value));
                        if (Squash(words).Contains(Squash(expected)))
                            { Add(Sums, CheckSeverity.Ok, $"Suma {Money(r.Total)} corespunde sumei în litere."); Verified(r, "total"); }
                        else Add(Sums, CheckSeverity.Info, $"Suma în litere („{words}”) nu a putut fi comparată exact cu {Money(r.Total)}.");
                    }
                }
                break;
        }

        // ---------------------------------------------------------------- date, perioadă, număr
        var date = r.Kind == PdfDocKinds.BankStatement ? r.PeriodTo ?? r.DocDate : r.DocDate;
        if (date is null) Add(Dates, CheckSeverity.Error, "Data documentului nu a fost găsită.", "doc_date");
        else
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            if (date > today.AddDays(1)) Add(Dates, CheckSeverity.Error, $"Data documentului ({Iso(date)}) este în viitor.", "doc_date");
            else if (date < today.AddYears(-5)) Add(Dates, CheckSeverity.Warning, $"Data documentului ({Iso(date)}) este mai veche de 5 ani.", "doc_date");
            var accDates = r.Kind == PdfDocKinds.BankStatement ? r.Transactions.Select(t => t.Date).Distinct().ToList()
                : [r.DeliveryDate ?? date.Value];
            foreach (var d in accDates)
                if (await c.ExecuteScalarAsync<bool>("select core.is_period_closed(@co, @d)", new { co = co.Id, d }, tx))
                    Add(Dates, CheckSeverity.Error, $"Perioada {d:MM.yyyy} este închisă: documentul nu poate fi înregistrat la data {Iso(d)}.", "doc_date");
            if (r.DeliveryDate is not null && r.DocDate is not null && r.DeliveryDate != r.DocDate)
                Add(Dates, CheckSeverity.Info, $"Data livrării ({Iso(r.DeliveryDate)}) diferă de data eliberării ({Iso(r.DocDate)}); documentul se înregistrează la data livrării.");
            if (r.Kind == PdfDocKinds.BankStatement && r.PeriodFrom is { } pf && r.PeriodTo is { } pt)
            {
                var outside = r.Transactions.Where(t => t.Date < pf || t.Date > pt).ToList();
                if (outside.Count > 0) Add(Dates, CheckSeverity.Warning, $"{outside.Count} tranzacții au data în afara perioadei extrasului ({Iso(pf)} – {Iso(pt)}).");
            }
        }
        if (r.Kind is PdfDocKinds.PurchaseInvoice or PdfDocKinds.SalesInvoice)
        {
            if (r.DocNumber is null)
                Add(Dates, CheckSeverity.Error, r.Format?.StartsWith("e-Factura") == true
                    ? "Factura nu are serie și număr: este o ciornă e-Factura neînregistrată la SFS și nu poate fi înregistrată în contabilitate."
                    : "Numărul facturii nu a fost găsit.", "doc_number");
            else if (r.Format?.StartsWith("e-Factura") == true && !InvoiceNoRx.IsMatch(r.DocNumber))
                Add(Dates, CheckSeverity.Warning, $"Numărul {r.DocNumber} nu are formatul e-Factura (3 litere + 9 cifre).", "doc_number");
            else Add(Dates, CheckSeverity.Ok, $"Factura nr. {r.DocNumber} din {Iso(r.DocDate)}.");
        }
        if (r.Kind == PdfDocKinds.PaymentOrder && r.DocNumber is null) Add(Dates, CheckSeverity.Warning, "Numărul ordinului de plată nu a fost găsit (se va numerota automat).", "doc_number");

        // ---------------------------------------------------------------- duplicate
        await CheckDuplicatesAsync(c, tx, importId, co, r, fileSha256, Add);
        return checks;
    }

    private static string Squash(string s) => Regex.Replace(RemoveDiacritics(s.ToLowerInvariant()), @"[^a-z0-9]", "");

    public static PartyInfo? PartnerOf(RecognitionResult r) => r.Kind switch
    {
        PdfDocKinds.PurchaseInvoice or PdfDocKinds.Proforma => r.Supplier,
        PdfDocKinds.SalesInvoice => r.Buyer,
        PdfDocKinds.PaymentOrder => r.Beneficiary,
        _ => null,
    };

    private static void Verified(RecognitionResult r, string key, string? note = null)
    {
        if (r.Field(key) is not { Value: not null } f) return;
        f.Status = FieldStatus.Verified;
        f.Confidence = Math.Max(f.Confidence, f.Source == "ocr" || r.TextSource != "text" ? 0.9 : 0.99);
        if (note is not null) f.Note = note;
    }

    private static void Mismatch(RecognitionResult r, string key, string note)
    {
        if (r.Field(key) is not { } f) return;
        f.Status = FieldStatus.Mismatch;
        f.Confidence = Math.Min(f.Confidence, 0.4);
        f.Note = note;
    }

    private static void CheckInvoiceSums(RecognitionResult r, CompanyFacts co, Action<string, string, string, string?> add)
    {
        if (r.Lines.Count == 0)
        {
            add(Sums, r.Kind == PdfDocKinds.Proforma ? CheckSeverity.Warning : CheckSeverity.Error, "Rândurile facturii nu au fost recunoscute.", null);
            return;
        }
        var lineErrors = 0;
        for (var i = 0; i < r.Lines.Count; i++)
        {
            var l = r.Lines[i];
            var p = $"Rândul {i + 1} ({Short(l.Name)}): ";
            var gross = decimal.Round(l.Quantity * l.Price, 2, MidpointRounding.AwayFromZero);
            var priceTol = 0.011m + Math.Abs(l.Quantity) * 0.005m;   // prețul unitar este rotunjit în document
            var okQty = Math.Abs(gross - (l.Note?.Contains("include TVA") == true ? l.Total : l.Amount)) <= priceTol;
            var okVat = l.VatRate is null ? l.VatAmount == 0 : Math.Abs(decimal.Round(l.Amount * l.VatRate.Value / 100, 2, MidpointRounding.AwayFromZero) - l.VatAmount) <= 0.011m;
            var okTot = Math.Abs(l.Amount + l.VatAmount - l.Total) <= 0.011m;
            if (!okQty) { add(Sums, CheckSeverity.Error, p + $"cantitate × preț = {Money(gross)}, valoarea din document = {Money(l.Amount)}.", null); lineErrors++; }
            if (!okVat) { add(Sums, CheckSeverity.Warning, p + $"TVA {Money(l.VatAmount)} nu corespunde cotei {l.VatRate}% din {Money(l.Amount)}.", null); }
            if (!okTot) { add(Sums, CheckSeverity.Error, p + $"valoare + TVA ({Money(l.Amount + l.VatAmount)}) ≠ total ({Money(l.Total)}).", null); lineErrors++; }
            l.Confidence = okQty && okVat && okTot ? Math.Max(l.Confidence, r.TextSource == "text" ? 0.99 : 0.9) : Math.Min(l.Confidence, 0.5);
            if (!(okQty && okTot)) l.Note = (l.Note is null ? "" : l.Note + " ") + "Calculul rândului nu se verifică.";
        }
        var net = r.Lines.Sum(l => l.Amount);
        var vat = r.Lines.Sum(l => l.VatAmount);
        var tot = r.Lines.Sum(l => l.Total);
        var tol = 0.011m * Math.Max(1, r.Lines.Count);
        if (r.Total is null) add(Sums, CheckSeverity.Error, "Totalul documentului nu a fost găsit.", "total");
        else if (Math.Abs(tot - r.Total.Value) > tol)
        {
            add(Sums, CheckSeverity.Error, $"Suma rândurilor ({Money(tot)}) diferă de totalul documentului ({Money(r.Total)}).", "total");
            Mismatch(r, "total", $"Suma rândurilor: {Money(tot)}.");
        }
        else
        {
            add(Sums, CheckSeverity.Ok, $"Totalul {Money(r.Total)} = suma rândurilor" + (tot != r.Total ? $" (diferență de rotunjire {Money(r.Total - tot)})" : "") + ".", null);
            Verified(r, "total", "Egal cu suma rândurilor.");
        }
        if (r.NetTotal is not null)
        {
            if (Math.Abs(net - r.NetTotal.Value) > tol) { add(Sums, CheckSeverity.Error, $"Valoarea fără TVA a rândurilor ({Money(net)}) diferă de total ({Money(r.NetTotal)}).", "net_total"); Mismatch(r, "net_total", $"Suma rândurilor: {Money(net)}."); }
            else Verified(r, "net_total");
        }
        if (r.VatTotal is not null)
        {
            if (Math.Abs(vat - r.VatTotal.Value) > tol) { add(Sums, CheckSeverity.Error, $"TVA pe rânduri ({Money(vat)}) diferă de TVA totală ({Money(r.VatTotal)}).", "vat_total"); Mismatch(r, "vat_total", $"Suma TVA pe rânduri: {Money(vat)}."); }
            else Verified(r, "vat_total");
        }
        if (r.NetTotal is not null && r.VatTotal is not null && r.Total is not null && Math.Abs(r.NetTotal.Value + r.VatTotal.Value - r.Total.Value) > 0.011m)
            add(Sums, CheckSeverity.Error, $"Totalul fără TVA + TVA ({Money(r.NetTotal + r.VatTotal)}) ≠ total ({Money(r.Total)}).", "total");
        if (lineErrors == 0 && r.Lines.Count > 0) add(Sums, CheckSeverity.Ok, $"{r.Lines.Count} rânduri: cantitate × preț, TVA și totalurile pe rânduri se verifică.", null);

        var rates = r.Lines.Select(l => l.VatRate).Distinct().ToList();
        if (rates.Count > 1) add(Sums, CheckSeverity.Info, "Factura are mai multe cote TVA: " + string.Join(", ", rates.Select(x => x is null ? "„-”" : $"{x:0.##}%")) + ".", null);
        if (r.Kind == PdfDocKinds.PurchaseInvoice && !co.IsVatPayer && vat != 0)
            add(Sums, CheckSeverity.Info, $"Firma nu este plătitoare de TVA: TVA din factură ({Money(vat)}) se include în costul achiziției.", null);
        if (r.Kind == PdfDocKinds.SalesInvoice && !co.IsVatPayer && vat != 0)
            add(Sums, CheckSeverity.Warning, $"Factura emisă de firmă conține TVA ({Money(vat)}), dar în fișa firmei firma nu este plătitoare de TVA. Verificați statutul TVA al firmei.", "vat_total");
        if (r.Kind == PdfDocKinds.SalesInvoice && co.IsVatPayer && vat == 0 && rates.All(x => x is null))
            add(Sums, CheckSeverity.Warning, "Firma este plătitoare de TVA, dar factura emisă nu are TVA („-”).", "vat_total");
        if (r.Discount is > 0) add(Sums, CheckSeverity.Info, $"Reducere: {Money(r.Discount)}.", null);
    }

    private static string Short(string s) => s.Length > 40 ? s[..40] + "…" : s;

    private static void CheckStatementSums(RecognitionResult r, Action<string, string, string, string?> add)
    {
        if (r.Transactions.Count == 0) { add(Sums, CheckSeverity.Warning, "Extrasul nu conține tranzacții (doar solduri).", null); }
        var inflow = r.Transactions.Where(t => t.Direction > 0).Sum(t => t.Amount);
        var outflow = r.Transactions.Where(t => t.Direction < 0).Sum(t => t.Amount);
        decimal? Hdr(string key) => r.Field(key)?.Value is { } v ? Number(v.Replace(".", "")) : null;
        // totalurile tipărite în extras (câmpurile), nu suma calculată din tranzacții
        var hdrIn = Hdr("total_credit");
        var hdrOut = Hdr("total_debit");
        if (hdrIn is not null)
        {
            if (Math.Abs(hdrIn.Value - inflow) > 0.005m) { add(Sums, CheckSeverity.Error, $"Suma încasărilor recunoscute ({Money(inflow)}) diferă de totalul intrărilor din extras ({Money(hdrIn)}).", "total_credit"); Mismatch(r, "total_credit", $"Tranzacții: {Money(inflow)}."); }
            else { add(Sums, CheckSeverity.Ok, $"Încasări: {Money(inflow)} = total intrări din extras.", null); Verified(r, "total_credit"); }
        }
        if (hdrOut is not null)
        {
            if (Math.Abs(hdrOut.Value - outflow) > 0.005m) { add(Sums, CheckSeverity.Error, $"Suma plăților recunoscute ({Money(outflow)}) diferă de totalul ieșirilor din extras ({Money(hdrOut)}).", "total_debit"); Mismatch(r, "total_debit", $"Tranzacții: {Money(outflow)}."); }
            else { add(Sums, CheckSeverity.Ok, $"Plăți: {Money(outflow)} = total ieșiri din extras.", null); Verified(r, "total_debit"); }
        }
        if (r.OpeningBalance is not null && r.ClosingBalance is not null)
        {
            var expected = r.OpeningBalance.Value + inflow - outflow;
            if (Math.Abs(expected - r.ClosingBalance.Value) > 0.005m)
                add(Sums, CheckSeverity.Error, $"Sold inițial {Money(r.OpeningBalance)} + încasări {Money(inflow)} − plăți {Money(outflow)} = {Money(expected)}, dar soldul final din extras este {Money(r.ClosingBalance)}.", "closing_balance");
            else
            {
                add(Sums, CheckSeverity.Ok, $"Sold inițial + încasări − plăți = sold final ({Money(r.ClosingBalance)}).", null);
                Verified(r, "opening_balance"); Verified(r, "closing_balance");
                foreach (var t in r.Transactions) t.Confidence = Math.Max(t.Confidence, r.TextSource == "text" ? 0.99 : 0.9);
            }
        }
        var noPartner = r.Transactions.Count(t => t.Category == "partner" && t.CounterpartyFiscalCode is null);
        if (noPartner > 0) add(Partner, CheckSeverity.Warning, $"{noPartner} tranzacții nu au codul fiscal al partenerului.", null);
        var persons = r.Transactions.Count(t => t.CounterpartyFiscalCode is { } f && f[0] is '2' or '0' && t.Category == "partner");
        if (persons > 0) add(Partner, CheckSeverity.Warning, $"{persons} tranzacții cu persoane fizice (IDNP): alegeți contul corespondent (salarii, decontări cu personalul etc.).", null);
        var comm = r.Transactions.Where(t => t.Category == "commission").ToList();
        if (comm.Count > 0) add(Partner, CheckSeverity.Info, $"{comm.Count} comisioane bancare ({Money(comm.Sum(t => t.Amount))}): cont propus 714.7 „Alte cheltuieli operaționale” — verificați politica contabilă.", null);
        var sal = r.Transactions.Where(t => t.Category == "salary").ToList();
        if (sal.Count > 0) add(Partner, CheckSeverity.Info, $"{sal.Count} plăți salariale ({Money(sal.Sum(t => t.Amount))}): cont propus 531.1 „Datorii salariale”, separat de comisioane; angajatul se asociază doar după IDNP.", null);
        foreach (var t in r.Transactions.Where(t => t.Category is "commission" or "salary" && t.CategoryReason is not null && t.CategoryReason.Contains("verificați")))
            add(Partner, CheckSeverity.Warning, $"{t.Date:dd.MM.yyyy} {Money(t.Amount)}: {t.CategoryReason}.", null);
        var treas = r.Transactions.Where(t => t.Category == "treasury").ToList();
        if (treas.Count > 0) add(Partner, CheckSeverity.Info, $"{treas.Count} plăți la buget ({Money(treas.Sum(t => t.Amount))}): contul se propune după destinația plății (533.x / 534.x).", null);
    }

    private sealed class Cp
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string? FullName { get; set; }
        public string? Iban { get; set; }
    }

    private static async Task<List<Cp>> FindCounterpartiesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, string fiscalCode) =>
        (await c.QueryAsync<Cp>("""
            select a.id, a.code, a.name, p.full_name, p.iban from ref.analytic a join ref.counterparty p on p.id = a.id
             where a.company_id=@companyId and a.kind_code='counterparty' and not a.is_marked_deleted and p.fiscal_code=@fiscalCode
             order by a.code
            """, new { companyId, fiscalCode }, tx)).ToList();

    private sealed class OtherImport
    {
        public Guid Id { get; set; }
        public string FileName { get; set; } = "";
        public DateTime ImportedAt { get; set; }
        public string Status { get; set; } = "";
        public DateTime? DocDate { get; set; }
        public decimal? Amount { get; set; }
        public string? DocKind { get; set; }
    }

    private static async Task CheckDuplicatesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid importId, CompanyFacts co, RecognitionResult r, string sha,
        Action<string, string, string, string?> add)
    {
        var partner = PartnerOf(r);
        if (r.Kind is PdfDocKinds.PurchaseInvoice or PdfDocKinds.SalesInvoice or PdfDocKinds.Proforma or PdfDocKinds.PaymentOrder && r.DocNumber is not null)
        {
            // alte importuri cu același număr și același partener
            var others = (await c.QueryAsync<OtherImport>("""
                select id, file_name, imported_at, status, doc_date, amount, doc_kind from imp.pdf_import
                 where company_id=@co and id<>@importId and doc_number=@no and coalesce(partner_fiscal_code,'')=coalesce(@fc,'') and doc_kind=@kind
                """, new { co = co.Id, importId, no = r.DocNumber, fc = partner?.FiscalCode, kind = r.Kind }, tx)).ToList();
            foreach (var o in others)
            {
                var sameAmount = o.Amount == r.Total;
                var sameDate = o.DocDate is not null && DateOnly.FromDateTime(o.DocDate.Value) == r.DocDate;
                if (sameAmount && sameDate)
                    add(Dup, CheckSeverity.Error, $"Duplicat: același document (nr. {r.DocNumber}, {Iso(r.DocDate)}, {Money(r.Total)}) a fost deja importat din „{o.FileName}” la {o.ImportedAt:dd.MM.yyyy HH:mm} (stare: {PdfImportStatus.NameOf(o.Status)}).", "doc_number");
                else
                    add(Dup, CheckSeverity.Warning, $"Există un alt import cu nr. {r.DocNumber} de la același partener („{o.FileName}”, {Money(o.Amount)}, {(o.DocDate is null ? "" : o.DocDate.Value.ToString("dd.MM.yyyy"))}): " +
                        "document corectat sau reemis? Verificați care variantă este valabilă.", "doc_number");
            }
        }
        if (r.Kind == PdfDocKinds.PurchaseInvoice && r.DocNumber is not null && partner?.FiscalCode is not null)
        {
            var existing = await c.QueryAsync<(string Number, DateTime Date, decimal Total, string Status)>("""
                select d.number, d.doc_date, d.total, d.status from doc.document d join doc.stock_doc s on s.document_id = d.id
                  join ref.counterparty p on p.id = s.counterparty_id
                 where d.company_id=@co and d.doc_type='goods_receipt' and not d.is_marked_deleted and upper(s.partner_doc_no)=upper(@no) and p.fiscal_code=@fc
                """, new { co = co.Id, no = r.DocNumber, fc = partner.FiscalCode }, tx);
            foreach (var e in existing)
                add(Dup, e.Total == r.Total ? CheckSeverity.Error : CheckSeverity.Warning,
                    $"Factura {r.DocNumber} a acestui furnizor este deja înregistrată: recepția nr. {e.Number} din {e.Date:dd.MM.yyyy}, {Money(e.Total)}" +
                    (e.Total == r.Total ? "." : $" (suma diferă: {Money(r.Total)} în PDF — factură corectată?)."), "doc_number");
        }
        if (r.Kind == PdfDocKinds.SalesInvoice && r.DocNumber is not null)
        {
            var existing = await c.QueryAsync<(string Number, DateTime Date, decimal Total)>("""
                select d.number, d.doc_date, d.total from doc.document d join doc.stock_doc s on s.document_id = d.id
                 where d.company_id=@co and d.doc_type='sales_invoice' and not d.is_marked_deleted and upper(s.fiscal_invoice_no)=upper(@no)
                """, new { co = co.Id, no = r.DocNumber }, tx);
            foreach (var e in existing)
                add(Dup, e.Total == r.Total ? CheckSeverity.Error : CheckSeverity.Warning,
                    $"Factura fiscală {r.DocNumber} este deja înregistrată: factura nr. {e.Number} din {e.Date:dd.MM.yyyy}, {Money(e.Total)}.", "doc_number");
        }
        if (r.Kind == PdfDocKinds.PaymentOrder && r.DocNumber is not null && r.DocDate is not null)
        {
            var existing = await c.QueryAsync<(string Number, DateTime Date, decimal Total)>("""
                select d.number, d.doc_date, d.total from doc.document d
                 where d.company_id=@co and d.doc_type='payment_order' and not d.is_marked_deleted and d.number=@no and extract(year from d.doc_date)=@y
                """, new { co = co.Id, no = r.DocNumber, y = r.DocDate.Value.Year }, tx);
            foreach (var e in existing)
                add(Dup, e.Total == r.Total ? CheckSeverity.Error : CheckSeverity.Warning,
                    $"Ordinul de plată nr. {e.Number} din {e.Date:dd.MM.yyyy} ({Money(e.Total)}) există deja în jurnal.", "doc_number");
        }
        if (r.Kind == PdfDocKinds.BankStatement)
        {
            var dupes = 0;
            foreach (var t in r.Transactions)
            {
                t.Note = null;
                if (await BankLineExistsAsync(c, tx, co.Id, t, importId)) { t.Note = "Deja înregistrată în contabilitate (nu se va crea din nou)."; dupes++; }
            }
            if (dupes == r.Transactions.Count && dupes > 0)
                add(Dup, CheckSeverity.Error, "Toate tranzacțiile din extras sunt deja înregistrate în extrasele bancare ale firmei (duplicat).", null);
            else if (dupes > 0)
                add(Dup, CheckSeverity.Warning, $"{dupes} din {r.Transactions.Count} tranzacții sunt deja înregistrate (extrase care se suprapun): vor fi excluse.", null);
            // alte importuri de extrase care acoperă aceeași perioadă
            if (r.PeriodFrom is not null && r.PeriodTo is not null)
            {
                var overlaps = await c.QueryAsync<(string FileName, string Status)>("""
                    select file_name, status from imp.pdf_import
                     where company_id=@co and id<>@importId and doc_kind='bank_statement' and coalesce(partner_fiscal_code,'')=coalesce(@fc,'')
                       and (recognition->>'PeriodFrom')::date <= @to and (recognition->>'PeriodTo')::date >= @from
                       and recognition->'Holder'->>'Iban' is not distinct from @iban
                    """, new { co = co.Id, importId, fc = r.Supplier.FiscalCode, from = r.PeriodFrom, to = r.PeriodTo, iban = r.Holder.Iban }, tx);
                foreach (var o in overlaps)
                    add(Dup, CheckSeverity.Warning, $"Extrasul „{o.FileName}” ({PdfImportStatus.NameOf(o.Status)}) acoperă o parte din aceeași perioadă: tranzacțiile comune se înregistrează o singură dată.", null);
            }
        }
        _ = sha;
    }

    /// <summary>O tranzacție bancară există deja dacă în aceeași zi există un rând de extras cu aceeași direcție, sumă și număr de document.</summary>
    public static Task<bool> BankLineExistsAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, BankTransaction t, Guid? excludeImport) =>
        c.ExecuteScalarAsync<bool>("""
            select exists(select 1 from doc.bank_statement_line l join doc.document d on d.id = l.document_id
             where d.company_id=@co and not d.is_marked_deleted and d.doc_date=@date and l.direction=@dir and l.amount=@amount
               and coalesce(l.payment_no,'') = coalesce(@no,''))
            """, new { co = companyId, date = t.Date, dir = (short)t.Direction, amount = t.Amount, no = t.DocNumber }, tx);
}
