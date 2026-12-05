using System.Diagnostics;
using System.Net;
using System.Text;
using CE.Desktop.Views;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Documents;

namespace CE.Desktop.Ui;

/// <summary>
/// Formulare de tipărit generate ca HTML (pagini A4, stil sobru) și deschise în browserul implicit,
/// de unde se tipăresc sau se salvează ca PDF. Funcționează identic pe Windows și Linux.
/// </summary>
public static class Print
{
    public static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    private const string Css = """
        <style>
          @page { size: A4; margin: 14mm; }
          body { font-family: "DejaVu Sans", Arial, sans-serif; font-size: 11pt; color: #000; }
          h1 { font-size: 15pt; text-align: center; margin: 6px 0; }
          h2 { font-size: 12pt; margin: 4px 0; }
          table { border-collapse: collapse; width: 100%; }
          td, th { border: 1px solid #555; padding: 3px 5px; vertical-align: top; }
          th { background: #eee; font-weight: bold; }
          .num { text-align: right; white-space: nowrap; }
          .plain td { border: none; padding: 2px 4px; }
          .total td { font-weight: bold; background: #f4f4f4; }
          .sign { margin-top: 28px; }
          .sign td { border: none; padding: 14px 4px 0; }
          .line { border-bottom: 1px solid #000; min-width: 160px; display: inline-block; }
          .small { font-size: 9pt; color: #333; }
          .toolbar { margin-bottom: 10px; }
          @media print { .toolbar { display: none; } }
          .cut { border-top: 1px dashed #000; margin: 18px 0; }
        </style>
        """;

    /// <summary>Scrie documentul și îl deschide în browser.</summary>
    public static void Open(string title, string body)
    {
        var html = $"""
            <!DOCTYPE html><html lang="ro"><head><meta charset="utf-8"><title>{H(title)}</title>{Css}</head>
            <body><div class="toolbar"><button onclick="window.print()">🖨 Tipărește</button></div>{body}
            <p class="small">Generat de Contabilitate Enterprise la {DateTime.Now:dd.MM.yyyy HH:mm}</p></body></html>
            """;
        var dir = Path.Combine(Path.GetTempPath(), "ContabilitateEnterprise");
        Directory.CreateDirectory(dir);
        var safe = string.Concat(title.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
        var path = Path.Combine(dir, $"{safe}_{DateTime.Now:HHmmss}.html");
        File.WriteAllText(path, html, Encoding.UTF8);
        LastFile = path;
        if (SuppressOpen) return;
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else if (OperatingSystem.IsMacOS()) Process.Start("open", path);
        else Process.Start("xdg-open", path);
    }

    /// <summary>Pentru teste: nu deschide browserul.</summary>
    public static bool SuppressOpen { get; set; }
    public static string? LastFile { get; private set; }

    private static string Money(decimal v) => Fmt.MoneyZero(v);

    public sealed record Responsibles(string? Director, string? ChiefAccountant, string? Cashier);

    public static async Task<Responsibles> ResponsiblesAsync(Workspace ws, DateOnly date)
    {
        var co = ws.Services.Session.RequireCompany();
        var s = ws.Services.Settings;
        return new Responsibles(await s.GetAsync(co, CompanySettingKeys.Director, date), await s.GetAsync(co, CompanySettingKeys.ChiefAccountant, date),
            await s.GetAsync(co, CompanySettingKeys.Cashier, date));
    }

    private static string CompanyLine(Company c) =>
        $"<b>{H(c.Name)}</b>" + (c.FiscalCode is { } f ? $", cod fiscal {H(f)}" : "") + (c.LegalAddress is { } a ? $", {H(a)}" : "");

    // ------------------------------------------------------------------ dispoziție de încasare / plată

    public static async Task CashOrderAsync(Workspace ws, CashOrder o)
    {
        var company = await ws.Services.Companies.GetAsync(o.Header.CompanyId);
        var accounts = await ws.AccountsAsync();
        string Code(Guid? id) => accounts.FirstOrDefault(a => a.Id == id)?.Code ?? "";
        var r = await ResponsiblesAsync(ws, o.Header.DocDate);
        var title = o.IsReceipt ? "DISPOZIȚIE DE ÎNCASARE A NUMERARULUI" : "DISPOZIȚIE DE PLATĂ A NUMERARULUI";
        var (dt, ct) = o.IsReceipt ? (Code(o.CashAccountId), Code(o.CorrAccountId)) : (Code(o.CorrAccountId), Code(o.CashAccountId));
        var cur = o.CurrencyCode is null ? "" : $" ({Money(o.CurrencyAmount)} {H(o.CurrencyCode)} la cursul {o.Rate:0.0000})";
        var body = $"""
            <p>{CompanyLine(company)}</p>
            <h1>{title} nr. {H(o.Header.Number)}</h1>
            <p style="text-align:center">din {Fmt.Date(o.Header.DocDate)}</p>
            <table>
              <tr><th>Debit</th><th>Credit</th><th>Suma, lei</th><th>inclusiv TVA</th></tr>
              <tr><td>{dt}</td><td>{ct}</td><td class="num">{Money(o.Amount)}</td><td class="num">{Money(o.VatAmount)}</td></tr>
            </table>
            <table class="plain" style="margin-top:10px">
              <tr><td style="width:28%">{(o.IsReceipt ? "Primit de la:" : "Eliberat:")}</td><td><b>{H(o.Person)}</b></td></tr>
              <tr><td>Temei:</td><td>{H(o.Basis)}</td></tr>
              <tr><td>Suma în litere:</td><td><b>{H(AmountInWords.Lei(o.Amount))}</b>{cur}</td></tr>
              <tr><td>Anexă:</td><td>{H(o.Attachment)}</td></tr>
            </table>
            <table class="sign">
              <tr><td>Conducător: <span class="line">{H(r.Director)}</span></td><td>Contabil-șef: <span class="line">{H(r.ChiefAccountant)}</span></td></tr>
              <tr><td>{(o.IsReceipt ? "A primit casierul:" : "A plătit casierul:")} <span class="line">{H(r.Cashier)}</span></td>
                  <td>{(o.IsReceipt ? "" : "Am primit: <span class=\"line\"></span>")}</td></tr>
            </table>
            """;
        if (o.IsReceipt)
            body += $"""
                <div class="cut"></div>
                <h2>CHITANȚĂ la dispoziția de încasare nr. {H(o.Header.Number)} din {Fmt.Date(o.Header.DocDate)}</h2>
                <p>{CompanyLine(company)}</p>
                <p>Primit de la: <b>{H(o.Person)}</b><br>Temei: {H(o.Basis)}<br>Suma: <b>{Money(o.Amount)} lei</b> ({H(AmountInWords.Lei(o.Amount))})</p>
                <table class="sign"><tr><td>Contabil-șef: <span class="line">{H(r.ChiefAccountant)}</span></td><td>Casier: <span class="line">{H(r.Cashier)}</span></td></tr></table>
                """;
        Open($"{(o.IsReceipt ? "DI" : "DP")} {o.Header.Number}", body);
    }

    // ------------------------------------------------------------------ ordin de plată

    public static async Task PaymentOrderAsync(Workspace ws, PaymentOrder p)
    {
        var co = p.Header.CompanyId;
        var company = await ws.Services.Companies.GetAsync(co);
        CatalogItem? bank = p.PayerBankItemId is { } b ? await ws.Services.Catalogs.GetAsync(co, "bank_account", b) : null;
        var r = await ResponsiblesAsync(ws, p.Header.DocDate);
        var body = $"""
            <h1>ORDIN DE PLATĂ nr. {H(p.Header.Number)}</h1>
            <p style="text-align:center">Data: {Fmt.Date(p.Header.DocDate)}{(p.Urgent ? " — <b>URGENT</b>" : "")}</p>
            <table>
              <tr><th style="width:22%"></th><th>Plătitor</th><th>Beneficiar</th></tr>
              <tr><td>Denumirea</td><td><b>{H(company.FullName ?? company.Name)}</b></td><td><b>{H(p.BeneficiaryName)}</b></td></tr>
              <tr><td>Cod fiscal (IDNO)</td><td>{H(company.FiscalCode)}</td><td>{H(p.BeneficiaryFiscalCode)}</td></tr>
              <tr><td>Cont (IBAN)</td><td>{H(bank?["iban"] as string)}</td><td>{H(p.BeneficiaryIban)}</td></tr>
              <tr><td>Banca</td><td>{H(bank?["bank_name"] as string ?? bank?.Base.Name)}</td><td>{H(p.BeneficiaryBank)}</td></tr>
              <tr><td>Codul băncii</td><td>{H(bank?["bic"] as string)}</td><td>{H(p.BeneficiaryBankCode)}</td></tr>
            </table>
            <table style="margin-top:8px">
              <tr><td style="width:22%">Suma în cifre</td><td class="num" style="text-align:left"><b>{Money(p.Amount)} MDL</b></td></tr>
              <tr><td>Suma în litere</td><td><b>{H(AmountInWords.Lei(p.Amount))}</b></td></tr>
              <tr><td>inclusiv TVA</td><td>{Money(p.VatAmount)} MDL</td></tr>
              <tr><td>Destinația plății</td><td>{H(p.Purpose)}</td></tr>
            </table>
            <table class="sign">
              <tr><td>Conducător: <span class="line">{H(r.Director)}</span></td><td>Contabil-șef: <span class="line">{H(r.ChiefAccountant)}</span></td><td>L.Ș.</td></tr>
            </table>
            <p class="small">Câmpurile și ordinea lor urmează conținutul obligatoriu al ordinului de plată; pentru transmiterea electronică folosiți sistemul băncii.</p>
            """;
        Open($"OP {p.Header.Number}", body);
    }

    // ------------------------------------------------------------------ act de verificare

    public static async Task ReconciliationActAsync(Workspace ws, CE.Application.ReconciliationAct a)
    {
        var company = await ws.Services.Companies.GetAsync(ws.Services.Session.RequireCompany());
        var r = await ResponsiblesAsync(ws, a.To);
        var rows = string.Concat(a.Rows.Select(x =>
            $"<tr><td>{Fmt.Date(x.Date)}</td><td>{H(x.Document)}</td><td>{H(x.Content)}</td><td class=\"num\">{Fmt.Money(x.Dt)}</td><td class=\"num\">{Fmt.Money(x.Ct)}</td></tr>"));
        string Side(decimal v) => v > 0 ? $"în favoarea <b>{H(company.Name)}</b> (datoria partenerului): {Money(v)} lei"
                                : v < 0 ? $"în favoarea <b>{H(a.Counterparty)}</b> (datoria noastră): {Money(-v)} lei" : "zero (decontări stinse)";
        var body = $"""
            <h1>ACT DE VERIFICARE A DECONTĂRILOR RECIPROCE</h1>
            <p style="text-align:center">pentru perioada {Fmt.Date(a.From)} – {Fmt.Date(a.To)}<br>
               între <b>{H(company.Name)}</b> și <b>{H(a.Counterparty)}</b></p>
            <table>
              <tr><th style="width:12%">Data</th><th style="width:28%">Document</th><th>Conținut</th><th style="width:14%">Debit</th><th style="width:14%">Credit</th></tr>
              <tr class="total"><td colspan="3">Sold la {Fmt.Date(a.From)}</td><td class="num">{(a.Opening > 0 ? Money(a.Opening) : "")}</td><td class="num">{(a.Opening < 0 ? Money(-a.Opening) : "")}</td></tr>
              {rows}
              <tr class="total"><td colspan="3">Rulaje</td><td class="num">{Money(a.TurnoverDt)}</td><td class="num">{Money(a.TurnoverCt)}</td></tr>
              <tr class="total"><td colspan="3">Sold la {Fmt.Date(a.To)}</td><td class="num">{(a.Closing > 0 ? Money(a.Closing) : "")}</td><td class="num">{(a.Closing < 0 ? Money(-a.Closing) : "")}</td></tr>
            </table>
            <p>Conform datelor <b>{H(company.Name)}</b>, la {Fmt.Date(a.To)} soldul este {Side(a.Closing)}.</p>
            <table class="sign">
              <tr><td><b>{H(company.Name)}</b><br>Conducător: <span class="line">{H(r.Director)}</span><br><br>Contabil-șef: <span class="line">{H(r.ChiefAccountant)}</span></td>
                  <td><b>{H(a.Counterparty)}</b><br>Conducător: <span class="line"></span><br><br>Contabil-șef: <span class="line"></span></td></tr>
            </table>
            """;
        Open($"Act verificare {a.Counterparty}", body);
    }

    // ------------------------------------------------------------------ documente de stoc (recepție / factură / transfer / casare / inventariere)

    /// <summary>
    /// Forma de tipar a unui document de stoc, completată din datele documentului salvat:
    /// număr, dată, părți, gestiune, valută, rânduri (denumire, UM, cantitate, preț, valoare, TVA), totaluri și persoanele responsabile.
    /// </summary>
    public static async Task<PrintDoc> StockDocAsync(Workspace ws, StockDocument d, IReadOnlyDictionary<Guid, CatalogItem> items)
    {
        var co = d.Header.CompanyId;
        var type = d.Header.DocType;
        var company = await ws.Services.Companies.GetAsync(co);
        var r = await ResponsiblesAsync(ws, d.Header.DocDate);
        async Task<CatalogItem?> Cat(string kind, Guid? id) => id is { } x ? await ws.Services.Catalogs.GetAsync(co, kind, x) : null;
        var partner = await Cat("counterparty", d.CounterpartyId);
        var wh = await Cat("accountable", d.WarehouseId);
        var whTo = await Cat("accountable", d.WarehouseToId);
        var contract = await Cat("contract", d.ContractId);
        static string Party(CatalogItem? p) => p is null ? "" :
            string.Join(", ", new[] { p["full_name"] as string ?? p.Base.Name, p["fiscal_code"] is string f ? $"cod fiscal {f}" : null,
                p["vat_code"] is string v ? $"cod TVA {v}" : null, p["legal_address"] as string }.Where(x => !string.IsNullOrWhiteSpace(x)));
        static string Wh(CatalogItem? w) => w is null ? "" : w["responsible"] is string mol && mol.Length > 0 ? $"{w.Base.Name} (gestionar: {mol})" : w.Base.Name;
        var own = string.Join(", ", new[] { company.FullName ?? company.Name, company.FiscalCode is { } cf ? $"cod fiscal {cf}" : null, company.LegalAddress }
            .Where(x => !string.IsNullOrWhiteSpace(x)));

        var title = type switch
        {
            DocumentTypes.GoodsReceipt => "FACTURĂ DE ACHIZIȚIE (RECEPȚIA MĂRFURILOR)",
            DocumentTypes.SalesInvoice => "FACTURĂ DE VÂNZARE",
            DocumentTypes.StockTransfer => "TRANSFER ÎNTRE GESTIUNI",
            DocumentTypes.StockWriteOff => "ACT DE CASARE A STOCURILOR",
            _ => "LISTA DE INVENTARIERE",
        };
        var doc = new PrintDoc { Title = $"{title} nr. {d.Header.Number}", Subtitle = $"din {Fmt.Date(d.Header.DocDate)}" };
        switch (type)
        {
            case DocumentTypes.GoodsReceipt:
                doc.Info.Add(("Furnizor:", Party(partner)));
                doc.Info.Add(("Beneficiar:", own));
                if (d.PartnerDocNo is { Length: > 0 } pn) doc.Info.Add(("Factura furnizorului:", pn + (d.PartnerDocDate is { } pd ? $" din {Fmt.Date(pd)}" : "")));
                doc.Info.Add(("Gestiunea (primitor):", Wh(wh)));
                break;
            case DocumentTypes.SalesInvoice:
                doc.Info.Add(("Furnizor:", own));
                doc.Info.Add(("Cumpărător:", Party(partner)));
                if (d.FiscalInvoiceNo is { Length: > 0 } fn) doc.Info.Add(("Factura fiscală:", fn));
                doc.Info.Add(("Gestiunea:", Wh(wh)));
                break;
            case DocumentTypes.StockTransfer:
                doc.Info.Add(("Firma:", own));
                doc.Info.Add(("Din gestiunea:", Wh(wh)));
                doc.Info.Add(("În gestiunea:", Wh(whTo)));
                break;
            default:
                doc.Info.Add(("Firma:", own));
                doc.Info.Add(("Gestiunea:", Wh(wh)));
                break;
        }
        if (contract is not null) doc.Info.Add(("Contract:", contract.Base.Name));
        doc.Info.Add(("Valuta:", company.FunctionalCurrency));

        var trade = type is DocumentTypes.GoodsReceipt or DocumentTypes.SalesInvoice;
        var inv = type == DocumentTypes.InventoryCount;
        var headers = new List<string> { "Nr.", "Denumirea", "UM" };
        var weights = new List<double> { 28, 230, 40 };
        if (inv) { headers.AddRange(["Scriptic", "Faptic", "Diferența", "Prețul", "Suma diferenței"]); weights.AddRange([65, 65, 65, 70, 80]); }
        else if (trade) { headers.AddRange(["Cantitatea", "Prețul", "Valoarea fără TVA", "Cota TVA", "TVA", "Valoarea totală"]); weights.AddRange([65, 70, 85, 45, 70, 85]); }
        else { headers.Add("Cantitatea"); weights.Add(80); }
        var table = new PrintTable { Headers = headers, Weights = weights, Numeric = headers.Select((_, i) => i == 0 || i > 2).ToList() };
        var n = 0;
        foreach (var l in d.Lines)
        {
            var it = l.ItemId is { } id && items.TryGetValue(id, out var x) ? x : null;
            var row = new List<string?> { (++n).ToString(), it?.Base.Name, it?["unit"] as string };
            if (inv) row.AddRange([Fmt.Qty(l.QuantityBook), Fmt.Qty(l.Quantity), Fmt.Qty(l.Quantity - l.QuantityBook), Fmt.Price(l.Price), Fmt.MoneyZero(l.Amount)]);
            else if (trade) row.AddRange([Fmt.Qty(l.Quantity), Fmt.Price(l.Price), Fmt.MoneyZero(l.Amount), l.VatExempt ? "scutit" : $"{l.VatRate:0.##}%",
                Fmt.MoneyZero(l.VatAmount), Fmt.MoneyZero(l.Amount + l.VatAmount)]);
            else row.Add(Fmt.Qty(l.Quantity));
            table.Rows.Add(row);
        }
        var totalRow = new List<string?> { "", "Total", "" };
        if (inv) totalRow.AddRange(["", "", "", "", Fmt.MoneyZero(d.NetTotal)]);
        else if (trade) totalRow.AddRange([Fmt.Qty(d.Lines.Sum(l => l.Quantity)), "", Fmt.MoneyZero(d.NetTotal), "", Fmt.MoneyZero(d.VatTotal), Fmt.MoneyZero(d.Total)]);
        else totalRow.Add(Fmt.Qty(d.Lines.Sum(l => l.Quantity)));
        table.Rows.Add(totalRow);
        table.TotalRows.Add(table.Rows.Count - 1);
        doc.Table = table;
        doc.Landscape = trade;

        if (trade)
        {
            doc.Totals.Add(("Total fără TVA:", $"{Fmt.MoneyZero(d.NetTotal)} {company.FunctionalCurrency}"));
            foreach (var v in d.VatByRate())
            {
                if (v.Exempt) { doc.Totals.Add(("Livrări scutite de TVA:", Fmt.MoneyZero(v.Base))); continue; }
                doc.Totals.Add(($"Bază TVA {v.Label}:", Fmt.MoneyZero(v.Base)));
                doc.Totals.Add(($"TVA {v.Label}:", Fmt.MoneyZero(v.Vat)));
            }
            doc.Totals.Add(("Total TVA:", $"{Fmt.MoneyZero(d.VatTotal)} {company.FunctionalCurrency}"));
            doc.Totals.Add(("Total:", $"{Fmt.MoneyZero(d.Total)} {company.FunctionalCurrency}"));
            doc.Notes.Add($"Suma totală: {AmountInWords.Lei(d.Total)}.");
        }
        if (d.Header.Comment is { Length: > 0 } cm) doc.Notes.Add("Comentariu: " + cm);
        if (type == DocumentTypes.SalesInvoice)
            doc.Notes.Add("Document intern de livrare. Factura fiscală se emite prin sistemul e-Factura al SFS (integrarea nu este implementată).");

        var mol = wh?["responsible"] as string;
        switch (type)
        {
            case DocumentTypes.GoodsReceipt:
                doc.Signatures.AddRange([("A predat (furnizorul)", null), ("A recepționat (gestionarul)", mol), ("Conducător", r.Director), ("Contabil-șef", r.ChiefAccountant)]);
                break;
            case DocumentTypes.SalesInvoice:
                doc.Signatures.AddRange([("Conducător", r.Director), ("Contabil-șef", r.ChiefAccountant), ("A eliberat", mol), ("A primit", null)]);
                break;
            case DocumentTypes.StockTransfer:
                doc.Signatures.AddRange([("A predat", mol), ("A primit", whTo?["responsible"] as string), ("Contabil-șef", r.ChiefAccountant)]);
                break;
            default:
                doc.Signatures.AddRange([("Gestionar", mol), ("Comisia", null), ("Conducător", r.Director), ("Contabil-șef", r.ChiefAccountant)]);
                break;
        }
        return doc;
    }

    // ------------------------------------------------------------------ orice tabel de raport

    public static void Table(string title, string? subtitle, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string?>> rows,
        IReadOnlyList<bool> numeric, Func<int, bool>? isTotal = null)
    {
        var sb = new StringBuilder($"<h1>{H(title)}</h1>");
        if (subtitle is not null) sb.Append($"<p style=\"text-align:center\">{H(subtitle)}</p>");
        sb.Append("<table><tr>").Append(string.Concat(headers.Select(h => $"<th>{H(h)}</th>"))).Append("</tr>");
        var i = 0;
        foreach (var r in rows)
        {
            sb.Append(isTotal?.Invoke(i) == true ? "<tr class=\"total\">" : "<tr>");
            for (var c = 0; c < headers.Count; c++)
                sb.Append(numeric[c] ? $"<td class=\"num\">{H(r[c])}</td>" : $"<td>{H(r[c])}</td>");
            sb.Append("</tr>");
            i++;
        }
        Open(title, sb.Append("</table>").ToString());
    }
}
