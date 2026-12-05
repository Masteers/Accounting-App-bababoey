using System.Text;
using SkiaSharp;

namespace CE.Desktop.Ui;

/// <summary>
/// Formă de tipar independentă de mediu (analogul „табличного документа” din 1C): titlu, rechizite, tabel, totaluri, semnături.
/// Aceeași formă se afișează în fereastra de previzualizare, se tipărește prin browser (HTML) și se exportă în PDF.
/// </summary>
public sealed class PrintDoc
{
    public required string Title { get; init; }
    public string? Subtitle { get; init; }
    /// <summary>Rânduri „Etichetă: valoare” sub titlu (furnizor, gestiune, valută…).</summary>
    public List<(string Label, string? Value)> Info { get; } = [];
    public PrintTable? Table { get; set; }
    /// <summary>Totaluri aliniate la dreapta sub tabel.</summary>
    public List<(string Label, string Value)> Totals { get; } = [];
    public List<string> Notes { get; } = [];
    public List<(string Label, string? Name)> Signatures { get; } = [];
    public bool Landscape { get; set; }
    public string FileName => string.Concat(Title.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));

    // ------------------------------------------------------------------ HTML (tipărire din browser)

    public string ToHtmlBody()
    {
        static string H(string? s) => Print.H(s);
        var sb = new StringBuilder($"<h1>{H(Title)}</h1>");
        if (Subtitle is not null) sb.Append($"<p style=\"text-align:center\">{H(Subtitle)}</p>");
        if (Info.Count > 0)
        {
            sb.Append("<table class=\"plain\">");
            foreach (var (l, v) in Info) sb.Append($"<tr><td style=\"width:28%\">{H(l)}</td><td><b>{H(v)}</b></td></tr>");
            sb.Append("</table>");
        }
        if (Table is { } t)
        {
            var sum = t.Weights.Sum();
            sb.Append("<table style=\"margin-top:8px\"><tr>");
            for (var c = 0; c < t.Headers.Count; c++) sb.Append($"<th style=\"width:{t.Weights[c] / sum * 100:0.#}%\">{H(t.Headers[c])}</th>");
            sb.Append("</tr>");
            for (var r = 0; r < t.Rows.Count; r++)
            {
                sb.Append(t.TotalRows.Contains(r) ? "<tr class=\"total\">" : "<tr>");
                for (var c = 0; c < t.Headers.Count; c++)
                    sb.Append(t.Numeric[c] ? $"<td class=\"num\">{H(t.Rows[r][c])}</td>" : $"<td>{H(t.Rows[r][c])}</td>");
                sb.Append("</tr>");
            }
            sb.Append("</table>");
        }
        if (Totals.Count > 0)
        {
            sb.Append("<table class=\"plain\" style=\"margin-top:6px\">");
            foreach (var (l, v) in Totals) sb.Append($"<tr><td style=\"text-align:right\">{H(l)}</td><td class=\"num\" style=\"width:20%\"><b>{H(v)}</b></td></tr>");
            sb.Append("</table>");
        }
        foreach (var n in Notes) sb.Append($"<p>{H(n)}</p>");
        if (Signatures.Count > 0)
        {
            sb.Append("<table class=\"sign\">");
            for (var i = 0; i < Signatures.Count; i += 2)
            {
                sb.Append("<tr>");
                foreach (var (l, n) in Signatures.Skip(i).Take(2)) sb.Append($"<td>{H(l)}: <span class=\"line\">{H(n)}</span></td>");
                sb.Append("</tr>");
            }
            sb.Append("</table>");
        }
        return sb.ToString();
    }

    public void OpenInBrowser() => Print.Open(Title, ToHtmlBody());

    // ------------------------------------------------------------------ PDF (SkiaSharp, fonturi încorporate)

    private static readonly string[] FontFamilies = ["DejaVu Sans", "Arial", "Tahoma", "Liberation Sans", "Helvetica"];

    private static SKTypeface Face(bool bold)
    {
        foreach (var f in FontFamilies)
        {
            var tf = SKFontManager.Default.MatchFamily(f, bold ? SKFontStyle.Bold : SKFontStyle.Normal);
            if (tf is not null) return tf;
        }
        return SKTypeface.Default;
    }

    public void SavePdf(string path)
    {
        using var stream = File.Create(path);
        WritePdf(stream);
    }

    public void WritePdf(Stream stream)
    {
        float pw = Landscape ? 842 : 595, ph = Landscape ? 595 : 842, m = 36;
        using var doc = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata { Title = Title, Creator = "Contabilitate Enterprise", Producer = "Contabilitate Enterprise" });
        using var regular = new SKFont(Face(false), 8.5f);
        using var bold = new SKFont(Face(true), 8.5f);
        using var titleFont = new SKFont(Face(true), 13f);
        using var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var line = new SKPaint { Color = SKColors.Black, StrokeWidth = 0.6f, Style = SKPaintStyle.Stroke };
        using var shade = new SKPaint { Color = new SKColor(0xEE, 0xEE, 0xEE), Style = SKPaintStyle.Fill };
        var lh = 11.5f;

        SKCanvas canvas = doc.BeginPage(pw, ph);
        var y = m;
        void NewPage() { doc.EndPage(); canvas = doc.BeginPage(pw, ph); y = m; }
        void Ensure(float h) { if (y + h > ph - m) NewPage(); }
        void Centered(string s, SKFont f, float h)
        {
            Ensure(h);
            var w = W(f, s);
            canvas.DrawText(s, (pw - w) / 2, y + f.Size, f, ink);
            y += h;
        }

        Centered(Title, titleFont, 20);
        if (Subtitle is not null) Centered(Subtitle, regular, lh + 4);
        y += 4;
        foreach (var (l, v) in Info)
        {
            var lines = Wrap(v ?? "", bold, pw - 2 * m - 150);
            Ensure(lh * lines.Count);
            canvas.DrawText(l, m, y + 9, regular, ink);
            foreach (var t in lines) { canvas.DrawText(t, m + 150, y + 9, bold, ink); y += lh; }
        }
        y += 6;

        if (Table is { } tbl)
        {
            var total = (float)tbl.Weights.Sum();
            var widths = tbl.Weights.Select(w => (float)w / total * (pw - 2 * m)).ToArray();
            void Row(IReadOnlyList<string?> cells, bool head, bool isTotal)
            {
                var font = head || isTotal ? bold : regular;
                var wrapped = cells.Select((c, i) => Wrap(c ?? "", font, widths[i] - 6)).ToList();
                var h = wrapped.Max(w => w.Count) * lh + 4;
                if (y + h > ph - m) { NewPage(); if (!head) Row(tbl.Headers, true, false); }
                var x = m;
                for (var i = 0; i < cells.Count; i++)
                {
                    var rect = new SKRect(x, y, x + widths[i], y + h);
                    if (head || isTotal) canvas.DrawRect(rect, shade);
                    canvas.DrawRect(rect, line);
                    var ty = y + 2 + 9;
                    foreach (var t in wrapped[i])
                    {
                        var tx = head ? x + (widths[i] - W(font, t)) / 2 : tbl.Numeric[i] ? x + widths[i] - 3 - W(font, t) : x + 3;
                        canvas.DrawText(t, tx, ty, font, ink);
                        ty += lh;
                    }
                    x += widths[i];
                }
                y += h;
            }
            Row(tbl.Headers, true, false);
            for (var r = 0; r < tbl.Rows.Count; r++) Row(tbl.Rows[r], false, tbl.TotalRows.Contains(r));
            y += 6;
        }

        foreach (var (l, v) in Totals)
        {
            Ensure(lh + 2);
            var vw = W(bold, v);
            canvas.DrawText(v, pw - m - vw, y + 9, bold, ink);
            canvas.DrawText(l, pw - m - 110 - W(regular, l), y + 9, regular, ink);
            y += lh + 2;
        }
        foreach (var n in Notes)
            foreach (var t in Wrap(n, regular, pw - 2 * m)) { Ensure(lh); canvas.DrawText(t, m, y + 9, regular, ink); y += lh; }

        if (Signatures.Count > 0)
        {
            y += 18;
            var colW = (pw - 2 * m) / 2;
            for (var i = 0; i < Signatures.Count; i++)
            {
                if (i % 2 == 0) Ensure(28);
                var x = m + (i % 2) * colW;
                var (l, n) = Signatures[i];
                canvas.DrawText(l + ":", x, y + 9, regular, ink);
                var lx = x + W(regular, l + ":") + 6;
                canvas.DrawLine(lx, y + 11, x + colW - 14, y + 11, line);
                if (!string.IsNullOrEmpty(n)) canvas.DrawText(n, lx + 4, y + 8, regular, ink);
                if (i % 2 == 1 || i == Signatures.Count - 1) y += 28;
            }
        }
        doc.EndPage();
        doc.Close();
    }

    private static float W(SKFont font, string text)
    {
        using var p = new SKPaint(font);
        return p.MeasureText(text);
    }

    private static List<string> Wrap(string text, SKFont font, float width)
    {
        var result = new List<string>();
        foreach (var para in text.Split('\n'))
        {
            var cur = "";
            foreach (var word in para.Split(' '))
            {
                var cand = cur.Length == 0 ? word : cur + " " + word;
                if (W(font, cand) <= width || cur.Length == 0) cur = cand;
                else { result.Add(cur); cur = word; }
            }
            result.Add(cur);
        }
        return result;
    }
}

/// <summary>Tabelul unei forme de tipar; lățimile sunt relative.</summary>
public sealed class PrintTable
{
    public required IReadOnlyList<string> Headers { get; init; }
    public required IReadOnlyList<double> Weights { get; init; }
    public required IReadOnlyList<bool> Numeric { get; init; }
    public List<IReadOnlyList<string?>> Rows { get; } = [];
    public HashSet<int> TotalRows { get; } = [];
}
