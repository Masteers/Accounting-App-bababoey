using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CE.Platform.PdfImport;

namespace CE.Infrastructure.PdfImport;

/// <summary>Un cuvânt de pe pagină cu poziția lui (puncte PDF, originea stânga-sus) și încrederea citirii.</summary>
public sealed record PdfWord(string Text, int Page, double X0, double Y0, double X1, double Y1, double Confidence = 1)
{
    public double Xc => (X0 + X1) / 2;
    public double Yc => (Y0 + Y1) / 2;
    public PdfBox Box => new(Page, X0, Y0, X1, Y1);
}

/// <summary>Un rând de text: cuvintele cu aceeași poziție verticală, ordonate de la stânga la dreapta.</summary>
public sealed class PdfLine
{
    public required int Page { get; init; }
    public required List<PdfWord> Words { get; init; }
    public double Y => Words.Average(w => w.Yc);
    public double Top => Words.Min(w => w.Y0);
    public double Bottom => Words.Max(w => w.Y1);
    public string Text => string.Join(" ", Words.Select(w => w.Text));
    public PdfBox Box => Union(Words)!;
    public double Confidence => Words.Count == 0 ? 0 : Words.Min(w => w.Confidence);

    /// <summary>Cuvintele dintr-o fâșie orizontală.</summary>
    public List<PdfWord> Between(double x0, double x1) => Words.Where(w => w.Xc >= x0 && w.Xc < x1).ToList();
    public string TextBetween(double x0, double x1) => string.Join(" ", Between(x0, x1).Select(w => w.Text));

    public static PdfBox? Union(IEnumerable<PdfWord> words)
    {
        PdfBox? b = null;
        foreach (var w in words) b = b is null ? w.Box : b.Union(w.Box);
        return b;
    }

    public override string ToString() => $"[{Page}:{Y:0.0}] {Text}";
}

/// <summary>Conținutul unei pagini: dimensiunile, sursa textului (text / ocr) și rândurile.</summary>
public sealed class PdfPageText
{
    public required int Page { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required string Source { get; init; }
    public required List<PdfWord> Words { get; init; }
    public List<PdfLine> Lines { get; private set; } = [];

    /// <summary>Grupează cuvintele în rânduri (toleranța verticală în puncte).</summary>
    public void BuildLines(double tolerance)
    {
        var lines = new List<PdfLine>();
        foreach (var w in Words.OrderBy(w => w.Yc).ThenBy(w => w.X0))
        {
            var last = lines.Count > 0 ? lines[^1] : null;
            if (last is not null && Math.Abs(last.Y - w.Yc) <= tolerance) last.Words.Add(w);
            else lines.Add(new PdfLine { Page = Page, Words = [w] });
        }
        foreach (var l in lines) l.Words.Sort((a, b) => a.X0.CompareTo(b.X0));
        Lines = lines;
    }
}

/// <summary>Textul întregului document, cu utilitare de căutare.</summary>
public sealed class PdfTextDocument
{
    public required List<PdfPageText> Pages { get; init; }
    public IEnumerable<PdfLine> Lines => Pages.SelectMany(p => p.Lines);
    public IEnumerable<PdfWord> Words => Pages.SelectMany(p => p.Words);
    public string FullText => string.Join("\n", Lines.Select(l => l.Text));
    public string Source => Pages.Count == 0 ? "text" : Pages.All(p => p.Source == "ocr") ? "ocr" : Pages.Any(p => p.Source == "ocr") ? "mixed" : "text";
    public int WordCount => Pages.Sum(p => p.Words.Count);

    /// <summary>Încrederea de bază a unei valori citite din document (stratul de text = sigur; OCR = mediu, crește la verificări).</summary>
    public double BaseConfidence(PdfBox? box)
    {
        if (box is null) return 0.5;
        var page = Pages.FirstOrDefault(p => p.Page == box.Page);
        if (page is null || page.Source == "text") return 0.95;
        var ws = page.Words.Where(w => w.Xc >= box.X0 - 0.5 && w.Xc <= box.X1 + 0.5 && w.Yc >= box.Y0 - 0.5 && w.Yc <= box.Y1 + 0.5).ToList();
        return ws.Count == 0 ? 0.6 : Math.Min(0.75, ws.Min(w => w.Confidence));
    }

    public PdfLine? FindLine(Func<PdfLine, bool> predicate) => Lines.FirstOrDefault(predicate);
    public PdfLine? FindLine(Regex rx) => Lines.FirstOrDefault(l => rx.IsMatch(l.Text));
    public PdfWord? FindWord(Regex rx, int? page = null) => Words.FirstOrDefault(w => (page is null || w.Page == page) && rx.IsMatch(w.Text));
}

/// <summary>Conversii tolerante pentru numere, date, IBAN și coduri, așa cum apar în documentele moldovenești (ro/ru).</summary>
public static class PdfValues
{
    public static readonly Regex IbanRx = new(@"\bMD\d{2}[A-Z0-9]{20}\b", RegexOptions.Compiled);
    public static readonly Regex FiscalRx = new(@"(?<!\d)(1\d{12}|2\d{12}|0\d{12})(?!\d)", RegexOptions.Compiled);
    public static readonly Regex BicRx = new(@"\b[A-Z]{4}MD[A-Z0-9]{2}(?:[A-Z0-9]{3})?\b", RegexOptions.Compiled);
    public static readonly Regex DateRx = new(@"(?<!\d)(\d{1,2})[./-](\d{1,2})[./-](\d{4}|\d{2})(?!\d)", RegexOptions.Compiled);
    public static readonly Regex InvoiceNoRx = new(@"\b[A-Z]{3}\d{9}\b", RegexOptions.Compiled);

    private static readonly string[][] Months =
    [
        ["ianuarie", "ian", "января", "январь", "янв"], ["februarie", "feb", "февраля", "февраль", "фев"], ["martie", "mar", "марта", "март"],
        ["aprilie", "apr", "апреля", "апрель", "апр"], ["mai", "мая", "май"], ["iunie", "iun", "июня", "июнь"], ["iulie", "iul", "июля", "июль"],
        ["august", "aug", "августа", "август", "авг"], ["septembrie", "sep", "sept", "сентября", "сентябрь", "сен"],
        ["octombrie", "oct", "октября", "октябрь", "окт"], ["noiembrie", "noi", "nov", "ноября", "ноябрь", "ноя"], ["decembrie", "dec", "декабря", "декабрь", "дек"],
    ];

    /// <summary>Număr în format local: „1554,98”, „777.49”, „3 500,00”, „16 247.25”, „1.234,56”. Null dacă nu e un număr.</summary>
    public static decimal? Number(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Trim().Replace(" ", "").Replace(" ", "").Replace("'", "").TrimEnd('.', ',', ';', ':');
        if (t.EndsWith("%")) t = t[..^1];
        if (Regex.IsMatch(t, @"^\d+-\d{2}$")) t = t.Replace('-', '.');   // „4800-00” (ordinele de plată vechi)
        if (!Regex.IsMatch(t, @"^-?\d[\d.,]*$")) return null;
        var lastComma = t.LastIndexOf(',');
        var lastDot = t.LastIndexOf('.');
        string norm;
        if (lastComma >= 0 && lastDot >= 0)
        {
            // separatorul zecimal este ultimul; celălalt este separator de mii
            norm = lastComma > lastDot ? t.Replace(".", "").Replace(',', '.') : t.Replace(",", "");
        }
        else if (lastComma >= 0)
        {
            var parts = t.Split(',');
            norm = parts.Length == 2 ? t.Replace(',', '.') : t.Replace(",", "");
        }
        else
        {
            var parts = t.Split('.');
            norm = parts.Length <= 2 ? t : string.Concat(parts);
        }
        return decimal.TryParse(norm, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    public static bool IsAmount(string s) => Regex.IsMatch(s.Trim(), @"^-?\d{1,3}(?:[  ]?\d{3})*(?:[.,]\d{1,2})$|^-?\d+[.,]\d{1,2}$");

    /// <summary>
    /// Unește numerele despărțite de spații la mii („3 500,00” → un singur cuvânt), păstrând pozițiile.
    /// Se aplică doar când primul grup are 1–3 cifre și următorul este exact 3 cifre (cu zecimale opționale) și este alipit vizual.
    /// </summary>
    public static List<PdfWord> MergeThousands(List<PdfWord> words, double maxGap = 3)
    {
        var r = new List<PdfWord>(words.Count);
        foreach (var w in words)
        {
            var prev = r.Count > 0 ? r[^1] : null;
            var gap = prev is null ? 99 : w.X0 - prev.X1;
            if (prev is not null && prev.Page == w.Page && Math.Abs(prev.Yc - w.Yc) < 2 && gap >= -0.5 && gap <= maxGap &&
                Regex.IsMatch(prev.Text, @"^-?\d{1,3}( \d{3})*$") && Regex.IsMatch(w.Text, @"^\d{3}([.,]\d{1,2})?$"))
            {
                r[^1] = prev with { Text = prev.Text + " " + w.Text, X1 = w.X1, Y0 = Math.Min(prev.Y0, w.Y0), Y1 = Math.Max(prev.Y1, w.Y1),
                                    Confidence = Math.Min(prev.Confidence, w.Confidence) };
                continue;
            }
            r.Add(w);
        }
        return r;
    }

    /// <summary>Dată: „12.02.2026”, „30-01-2026”, „25 mai 2026”, „25 мая 2026 г.”. Anul din 2 cifre se completează cu 20xx.</summary>
    public static DateOnly? Date(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var m = DateRx.Match(s);
        if (m.Success)
        {
            var y = int.Parse(m.Groups[3].Value);
            if (y < 100) y += 2000;
            return Make(y, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value));
        }
        var low = s.ToLowerInvariant();
        var mw = Regex.Match(low, @"(?<!\d)(\d{1,2})\s+([a-zăâîșşțţа-яё]+)\.?\s+(\d{4})");
        if (mw.Success)
        {
            var month = MonthOf(mw.Groups[2].Value);
            if (month > 0) return Make(int.Parse(mw.Groups[3].Value), month, int.Parse(mw.Groups[1].Value));
        }
        return null;
    }

    public static IEnumerable<DateOnly> Dates(string s)
    {
        foreach (Match m in DateRx.Matches(s))
        {
            var y = int.Parse(m.Groups[3].Value);
            if (y < 100) y += 2000;
            var d = Make(y, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[1].Value));
            if (d is not null) yield return d.Value;
        }
    }

    private static int MonthOf(string w)
    {
        for (var i = 0; i < Months.Length; i++)
            if (Months[i].Any(x => w == x || (w.Length >= 3 && x.StartsWith(w, StringComparison.Ordinal) && w.Length >= Math.Min(3, x.Length))))
                return i + 1;
        return 0;
    }

    private static DateOnly? Make(int y, int m, int d) =>
        y is >= 1990 and <= 2999 && m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(y, m) ? new DateOnly(y, m, d) : null;

    public static string? Iban(string? s)
    {
        if (s is null) return null;
        var m = IbanRx.Match(s.Replace(" ", "").ToUpperInvariant());
        return m.Success ? m.Value : null;
    }

    /// <summary>IBAN moldovenesc din codul băncii (2 litere) și contul de 18 caractere, cu cifrele de control calculate (ISO 13616).</summary>
    public static string IbanFor(string bank, string account18)
    {
        var bban = bank + account18;
        var check = 98 - Mod97(bban + "MD00");
        return "MD" + check.ToString("00", CultureInfo.InvariantCulture) + bban;
    }

    private static int Mod97(string s)
    {
        var rem = 0;
        foreach (var ch in s)
        {
            var part = char.IsLetter(ch) ? (char.ToUpperInvariant(ch) - 'A' + 10).ToString(CultureInfo.InvariantCulture) : ch.ToString();
            foreach (var d in part) rem = (rem * 10 + (d - '0')) % 97;
        }
        return rem;
    }

    /// <summary>Validarea cifrei de control IBAN (ISO 13616, mod 97).</summary>
    public static bool IbanValid(string iban)
    {
        if (iban.Length < 15) return false;
        var r = iban[4..] + iban[..4];
        var sb = new StringBuilder();
        foreach (var ch in r) sb.Append(char.IsLetter(ch) ? (ch - 'A' + 10).ToString(CultureInfo.InvariantCulture) : ch.ToString());
        var rem = 0;
        foreach (var ch in sb.ToString()) rem = (rem * 10 + (ch - '0')) % 97;
        return rem == 1;
    }

    /// <summary>
    /// Verificarea cifrei de control a IDNO (13 cifre, algoritmul ASP: ponderi 7-3-1 pe primele 12 cifre).
    /// Dacă verificarea nu trece, codul nu se respinge (pot exista coduri vechi), dar încrederea scade.
    /// </summary>
    /// <summary>Lungimea bucăților în care banca păstrează destinația plății (MAIB: 35 de caractere, ca în ordinul de plată).</summary>
    public const int PurposeChunk = 35;

    /// <summary>
    /// Reface destinația plății: banca o păstrează în bucăți de câte 35 de caractere, iar extrasul PDF le afișează unite printr-un spațiu,
    /// deci cuvintele apar rupte („Factu ra/Cont”, „obl igatorie”, „3 0-01-2026”). Spațiul pus la granița fiecărei bucăți se elimină.
    /// Dacă bucata următoare începea cu un spațiu adevărat (după „Nr.”, „,” etc.), spațiul se păstrează și numărătoarea continuă de la el.
    /// Textul care nu are un spațiu la poziția 35 nu este rupt în bucăți și rămâne neschimbat.
    /// </summary>
    public static string? RejoinChunks(string? s, int chunk = PurposeChunk)
    {
        if (s is null || s.Length <= chunk || s[chunk] != ' ') return s;
        var sb = new System.Text.StringBuilder(s.Length);
        var col = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (col == chunk)
            {
                col = 0;
                if (s[i] == ' ')
                {
                    var prev = sb.Length > 0 ? sb[^1] : ' ';
                    // după semne de punctuație spațiul era în textul original (bucata următoare începea cu el)
                    if (prev is '.' or ',' or ';' or ':' or ')' && i + 1 < s.Length && char.IsLetterOrDigit(s[i + 1]))
                    {
                        sb.Append(' ');
                        col = 1;
                    }
                    continue;
                }
            }
            sb.Append(s[i]);
            col++;
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public static bool IdnoValid(string code)
    {
        if (!Regex.IsMatch(code, @"^\d{13}$")) return false;
        int[] w = [7, 3, 1];
        var sum = 0;
        for (var i = 0; i < 12; i++) sum += (code[i] - '0') * w[i % 3];
        return sum % 10 == code[12] - '0';
    }

    /// <summary>Denumire normalizată pentru comparare: fără ghilimele, forme juridice, diacritice și semne.</summary>
    public static string NormName(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = RemoveDiacritics(s.ToUpperInvariant()).Replace("(R)", " ");
        t = Regex.Replace(t, @"[""'«»„”“`’\.,\-/\\()]", " ");
        t = Regex.Replace(t, @"\b(S\s*R\s*L|SRL|SA|S\s*A|I\s*C\s*S|ICS|I\s*I|II|I\s*S|IS|IM|F\s*C\s*P|FCP|G\s*T|GT|SC|BC|SUC|ООО|ОАО|ЗАО|ИП)\b", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    public static string RemoveDiacritics(string s)
    {
        var norm = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(norm.Length);
        foreach (var ch in norm)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC).Replace('ş', 's').Replace('ţ', 't').Replace('Ş', 'S').Replace('Ţ', 'T');
    }

    public static string Money(decimal? d) => d is null ? "" : d.Value.ToString("#,0.00", CultureInfo.GetCultureInfo("ro-RO"));
    public static string Iso(DateOnly? d) => d?.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture) ?? "";

    /// <summary>Curăță denumirea unui partener: fără „(R)”, virgula finală și spațiile duble.</summary>
    public static string? CleanName(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var t = s.Replace("(R)", " ").Trim().TrimEnd(',', ';').Trim();
        t = Regex.Replace(t, @"\s+", " ");
        return t.Length == 0 ? null : t;
    }
}
