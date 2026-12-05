using System.Text;
using CE.Infrastructure.PdfImport;
using CE.Platform.PdfImport;

namespace CE.Tests;

/// <summary>
/// Raportul de recunoaștere pentru documentele reale (nu se includ în depozit: sunt documente confidențiale ale firmei).
/// Rulează doar dacă CE_GRISTEFAUTO_DOCS indică folderul cu PDF-uri; raportul se scrie în CE_PDF_REPORT (implicit în folderul temporar).
/// </summary>
public sealed class PdfRecognitionReport
{
    public static readonly string? Docs = Environment.GetEnvironmentVariable("CE_GRISTEFAUTO_DOCS");
    public static readonly CompanyIdentity Gristefauto = new("GRISTEFAUTO S.R.L.", "1019600055939", ["MD46AG000000022513859416"]);

    [Fact]
    public async Task Recognize_all_real_documents()
    {
        if (string.IsNullOrEmpty(Docs) || !Directory.Exists(Docs)) return;
        var sb = new StringBuilder();
        var files = Directory.GetFiles(Docs, "*.pdf").OrderBy(f => f).ToList();
        var scans = Path.Combine(Docs, "facturi scan");
        if (Directory.Exists(scans)) files.AddRange(Directory.GetFiles(scans, "*.pdf").OrderBy(f => f).Take(3));
        var ocr = new WindowsOcrEngine();
        sb.AppendLine("OCR: " + ocr.Description);
        foreach (var f in files)
        {
            var name = Path.GetFileName(f);
            if (Environment.GetEnvironmentVariable("CE_PDF_FILTER") is { Length: > 0 } flt && !name.Contains(flt, StringComparison.OrdinalIgnoreCase)) continue;
            sb.AppendLine("################ " + name);
            try
            {
                var doc = await PdfContent.ReadAsync(await File.ReadAllBytesAsync(f), ocr);
                var r = PdfRecognizer.Recognize(doc, Gristefauto);
                sb.AppendLine(Describe(r));
                if (Environment.GetEnvironmentVariable("CE_PDF_DUMP") == "1")
                    foreach (var l in doc.Lines)
                        sb.AppendLine($"    [{l.Page}:{l.Y,6:0.0}] " + string.Join("  ", l.Words.Select(w => $"{w.Text}@{w.X0:0}")));
            }
            catch (Exception e) { sb.AppendLine("EROARE: " + e); }
        }
        var outPath = Environment.GetEnvironmentVariable("CE_PDF_REPORT") ?? Path.Combine(Path.GetTempPath(), "pdf_recognition_report.txt");
        await File.WriteAllTextAsync(outPath, sb.ToString());
    }

    public static string Describe(RecognitionResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"kind={r.Kind} ({r.KindConfidence:0.00}) format={r.Format} source={r.TextSource} pages={r.Pages} | {r.KindReason}");
        sb.AppendLine($"no={r.DocNumber} date={r.DocDate} delivery={r.DeliveryDate} cur={r.Currency} net={r.NetTotal} vat={r.VatTotal} total={r.Total}");
        void Party(string n, PartyInfo p) { if (!p.IsEmpty) sb.AppendLine($"{n}: {p.Name} | IDNO {p.FiscalCode} | TVA {p.VatCode} | {p.Address} | {p.Iban} | {p.BankName} | {p.BankCode}"); }
        Party("supplier", r.Supplier); Party("buyer", r.Buyer); Party("holder", r.Holder); Party("benef", r.Beneficiary);
        if (r.PeriodFrom is not null) sb.AppendLine($"period {r.PeriodFrom}–{r.PeriodTo} open={r.OpeningBalance} in={r.TotalCredit} out={r.TotalDebit} close={r.ClosingBalance}");
        foreach (var l in r.Lines) sb.AppendLine($"  L {l.Name} | {l.Unit} | q={l.Quantity} p={l.Price} a={l.Amount} r={l.VatRate?.ToString() ?? "-"} v={l.VatAmount} t={l.Total} c={l.Confidence:0.00} {l.Note}");
        foreach (var t in r.Transactions) sb.AppendLine($"  T{t.No} {t.Date} {(t.Direction > 0 ? "+" : "-")}{t.Amount} [{t.Category}] doc={t.DocNumber} | {t.CounterpartyName} | {t.CounterpartyFiscalCode} | {t.CounterpartyIban} | {t.Purpose}");
        foreach (var f in r.Fields.Where(f => f.Status is FieldStatus.Missing or FieldStatus.Review or FieldStatus.Mismatch)) sb.AppendLine($"  F! {f.Key}={f.Value} [{f.Status} {f.Confidence:0.00}] {f.Note}");
        foreach (var w in r.Warnings) sb.AppendLine("  W " + w);
        return sb.ToString();
    }
}
