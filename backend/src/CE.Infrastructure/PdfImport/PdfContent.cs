using System.Text.RegularExpressions;
using CE.Application;
using Docnet.Core;
using Docnet.Core.Models;
using UglyToad.PdfPig;

namespace CE.Infrastructure.PdfImport;

/// <summary>
/// Citirea PDF-ului, local, fără servicii externe: stratul de text (PdfPig) cu pozițiile cuvintelor; paginile fără text utilizabil
/// (scanate sau cu fonturi fără tabel de caractere) se randează (PDFium) și se recunosc cu motorul OCR local.
/// </summary>
public static class PdfContent
{
    /// <summary>PDFium (DocLib) nu este sigur pentru apeluri concurente.</summary>
    private static readonly Lock RenderLock = new();
    public const double OcrScale = 300.0 / 72.0;

    public static int PageCount(byte[] pdf)
    {
        try
        {
            using var doc = PdfDocument.Open(pdf);
            return doc.NumberOfPages;
        }
        catch (Exception) when (IsPdf(pdf))
        {
            lock (RenderLock)
            {
                using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(1.0));
                return reader.GetPageCount();
            }
        }
    }

    public static bool IsPdf(byte[] data) => data.Length > 5 && data.AsSpan(0, Math.Min(1024, data.Length)).IndexOf("%PDF-"u8) >= 0;

    private sealed record Glyph(string Ch, double X0, double Y0, double X1, double Y1, double Base);

    public static async Task<PdfTextDocument> ReadAsync(byte[] pdf, IOcrEngine? ocr, CancellationToken ct = default, bool forceOcr = false)
    {
        List<PdfPageText> pages;
        try { pages = ReadWithPdfPig(pdf); }
        catch (Exception) { pages = ReadWithPdfium(pdf); }   // fișiere pe care PdfPig nu le poate citi (structură deteriorată): textul prin PDFium

        for (var i = 0; i < pages.Count; i++)
        {
            var p = pages[i];
            if (!forceOcr && !NeedsOcr(p.Words)) continue;   // forceOcr: stratul de text există, dar este deteriorat (scanări cu OCR vechi)
            if (ocr is not { IsAvailable: true }) continue;
            ct.ThrowIfCancellationRequested();
            var img = Render(pdf, p.Page, OcrScale);
            var ow = await ocr.RecognizeAsync(img.Bgra, img.Width, img.Height, ct);
            var sx = img.Width / p.Width;
            var sy = img.Height / p.Height;
            var words = ow.Select(w => new PdfWord(w.Text, p.Page, w.X0 / sx, w.Y0 / sy, w.X1 / sx, w.Y1 / sy, OcrWordConfidence(w.Text))).ToList();
            if (words.Count > 0 && (forceOcr || p.Words.Count == 0 || GarbageRatio(p.Words) > GarbageRatio(words)))
                pages[i] = new PdfPageText { Page = p.Page, Width = p.Width, Height = p.Height, Source = "ocr", Words = words };
        }
        foreach (var p in pages) p.BuildLines(p.Source == "ocr" ? 4 : 1.2);
        return new PdfTextDocument { Pages = pages };
    }

    private static List<PdfPageText> ReadWithPdfPig(byte[] pdf)
    {
        var pages = new List<PdfPageText>();
        using var doc = PdfDocument.Open(pdf);
        foreach (var page in doc.GetPages())
        {
            var h = page.Height;
            var words = page.GetWords()
                .Where(w => !string.IsNullOrWhiteSpace(w.Text))
                .Select(w => new PdfWord(w.Text.Trim(), page.Number, w.BoundingBox.Left, h - w.BoundingBox.Top, w.BoundingBox.Right, h - w.BoundingBox.Bottom))
                .ToList();
            // unele generatoare (ex. extrasele MAIB vechi) nu scriu spații: cuvintele se despart după distanța dintre litere
            if (LooksGlued(words) || FewSpaces(page.Letters.Count, page.Letters.Count(l => string.IsNullOrWhiteSpace(l.Value))))
            {
                var glyphs = page.Letters.Select(l => new Glyph(l.Value, l.StartBaseLine.X, h - l.GlyphRectangle.Top, Math.Max(l.EndBaseLine.X, l.GlyphRectangle.Right),
                    h - l.GlyphRectangle.Bottom, h - l.StartBaseLine.Y)).ToList();
                var split = WordsFromGlyphs(glyphs, page.Number);
                if (split.Count > words.Count) words = split;
            }
            pages.Add(new PdfPageText { Page = page.Number, Width = page.Width, Height = page.Height, Source = "text", Words = words });
        }
        return pages;
    }

    private static List<PdfPageText> ReadWithPdfium(byte[] pdf)
    {
        const double scale = 4;
        var pages = new List<PdfPageText>();
        lock (RenderLock)
        {
            using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(scale));
            for (var i = 0; i < reader.GetPageCount(); i++)
            {
                using var pr = reader.GetPageReader(i);
                var glyphs = pr.GetCharacters().Select(c => new Glyph(c.Char.ToString(), c.Box.Left / scale, c.Box.Top / scale, c.Box.Right / scale, c.Box.Bottom / scale, c.Box.Bottom / scale)).ToList();
                pages.Add(new PdfPageText
                {
                    Page = i + 1, Width = pr.GetPageWidth() / scale, Height = pr.GetPageHeight() / scale, Source = "text", Words = WordsFromGlyphs(glyphs, i + 1),
                });
            }
        }
        return pages;
    }

    /// <summary>Text fără caractere de spațiu (pozițiile literelor fac despărțirea): sub 2% spații la peste 200 de litere.</summary>
    private static bool FewSpaces(int letters, int spaces) => letters > 200 && spaces < letters * 0.02;

    /// <summary>Cuvinte anormal de lungi (litere lipite fără spații), în afara codurilor IBAN și a numerelor.</summary>
    private static bool LooksGlued(List<PdfWord> words)
    {
        if (words.Count < 10) return false;
        var glued = words.Count(w => w.Text.Length >= 16 && !Regex.IsMatch(w.Text, @"^[A-Z0-9]+$") && w.Text.Count(char.IsLetter) >= 10);
        return glued >= Math.Max(3, words.Count * 0.08);
    }

    /// <summary>Grupează literele în rânduri și cuvinte: cuvânt nou la spațiu sau la o distanță mai mare de ~0,2 din înălțimea literei.</summary>
    private static List<PdfWord> WordsFromGlyphs(List<Glyph> glyphs, int page)
    {
        var result = new List<PdfWord>();
        var heights = glyphs.Where(g => !string.IsNullOrWhiteSpace(g.Ch)).Select(g => g.Y1 - g.Y0).Where(x => x > 0).OrderBy(x => x).ToList();
        var typical = heights.Count == 0 ? 8 : heights[heights.Count / 2];
        var lines = new List<List<Glyph>>();
        // rândurile se formează după linia de bază (punctele și virgulele au dreptunghiuri mai joase decât literele)
        foreach (var g in glyphs.OrderBy(g => g.Base))
        {
            var line = lines.LastOrDefault();
            if (line is not null && Math.Abs(line.Average(x => x.Base) - g.Base) <= typical * 0.35) line.Add(g);
            else lines.Add([g]);
        }
        foreach (var line in lines)
        {
            var sorted = line.OrderBy(g => g.X0).ToList();
            var cur = new List<Glyph>();
            void Flush()
            {
                var text = string.Concat(cur.Select(c => c.Ch)).Trim();
                if (text.Length > 0)
                    result.Add(new PdfWord(text, page, cur.Min(c => c.X0), cur.Min(c => c.Y0), cur.Max(c => c.X1), cur.Max(c => c.Y1)));
                cur.Clear();
            }
            foreach (var g in sorted)
            {
                if (string.IsNullOrWhiteSpace(g.Ch)) { Flush(); continue; }
                if (cur.Count > 0)
                {
                    var h = Math.Max(g.Y1 - g.Y0, typical * 0.6);
                    var gap = g.X0 - cur[^1].X1;
                    if (gap > h * 0.2) Flush();
                }
                cur.Add(g);
            }
            Flush();
        }
        return result;
    }

    /// <summary>Pagina nu are text sau textul este ilizibil (fonturi fără tabel Unicode, ex. „W&gt; d/dKZ”).</summary>
    public static bool NeedsOcr(List<PdfWord> words) => words.Count < 8 || GarbageRatio(words) > 0.3;

    private static readonly Regex Vowel = new("[aeiouyăâîAEIOUYĂÂÎаеёиоуыэюяАЕЁИОУЫЭЮЯ]", RegexOptions.Compiled);
    private static readonly Regex Odd = new(@"[<>^~|{}\[\]�\u0000-\u001F]", RegexOptions.Compiled);

    /// <summary>Proporția cuvintelor care nu par text real (fără vocale în cuvinte lungi, caractere neobișnuite).</summary>
    public static double GarbageRatio(IReadOnlyList<PdfWord> words)
    {
        var letters = words.Where(w => w.Text.Any(char.IsLetter)).ToList();
        if (letters.Count == 0) return words.Count == 0 ? 1 : 0;
        var bad = letters.Count(w =>
            Odd.IsMatch(w.Text) ||
            (w.Text.Count(char.IsLetter) >= 3 && !Vowel.IsMatch(w.Text) && !Regex.IsMatch(w.Text, @"^[A-Z0-9]{3,}[.,]?$")));
        return (double)bad / letters.Count;
    }

    /// <summary>
    /// Încrederea unui cuvânt OCR. Windows.Media.Ocr nu raportează încrederea pe cuvinte; se pornește de la 0,6 și se scade pentru
    /// caracterele frecvent confundate în cifre (O/0, l/1, S/5) — câmpurile cresc apoi prin verificările încrucișate (totaluri, coduri de control).
    /// </summary>
    private static double OcrWordConfidence(string t)
    {
        if (Regex.IsMatch(t, @"\d") && Regex.IsMatch(t, @"[OoIlSB]")) return 0.45;
        return 0.6;
    }

    public static PdfPageImage Render(byte[] pdf, int page, double scale)
    {
        lock (RenderLock)
        {
            using var reader = DocLib.Instance.GetDocReader(pdf, new PageDimensions(scale));
            if (page < 1 || page > reader.GetPageCount()) throw new ArgumentOutOfRangeException(nameof(page));
            using var pr = reader.GetPageReader(page - 1);
            var raw = pr.GetImage();
            var w = pr.GetPageWidth();
            var h = pr.GetPageHeight();
            // PDFium desenează pe fond transparent: se compune pe alb (BGRA premultiplicat)
            for (var i = 0; i < raw.Length; i += 4)
            {
                var inv = 255 - raw[i + 3];
                raw[i] = (byte)Math.Min(255, raw[i] + inv);
                raw[i + 1] = (byte)Math.Min(255, raw[i + 1] + inv);
                raw[i + 2] = (byte)Math.Min(255, raw[i + 2] + inv);
                raw[i + 3] = 255;
            }
            // PageDimensions(scale): 1 punct PDF = scale pixeli
            return new PdfPageImage(page, w, h, raw, scale, w / scale, h / scale);
        }
    }
}
