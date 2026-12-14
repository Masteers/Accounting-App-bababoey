using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CE.Platform.Matching;

/// <summary>
/// Normalizarea denumirilor doar pentru comparare (D-091). Denumirea juridică originală nu se modifică niciodată:
/// forma normalizată servește numai la căutarea firmelor și articolelor deja existente.
/// </summary>
public static class NameNormalizer
{
    // formele juridice prescurtate (scrise și cu puncte / spații: „S.R.L.”, „S R L”), în română și rusă; se elimină din cheia de comparare.
    // Cuvintele obișnuite („de”, „stat”, „cu”) NU sunt aici: fac parte din denumiri („Inspectoratul Fiscal de Stat”).
    private static readonly HashSet<string> LegalForms =
    [
        "SRL", "SA", "II", "IM", "IS", "ICS", "SC", "GT", "GTF", "AO", "SNC", "IMSP", "ISP", "OOO", "ООО", "АО", "ЗАО", "ОАО", "ИП", "ЧП",
    ];

    // formele juridice scrise complet; se elimină ca expresii întregi, înainte de împărțirea în cuvinte
    private static readonly string[] LegalPhrases =
    [
        "SOCIETATEA CU RASPUNDERE LIMITATA", "SOCIETATE CU RASPUNDERE LIMITATA", "INTREPRINDEREA INDIVIDUALA", "INTREPRINDEREA CU CAPITAL STRAIN",
        "INTREPRINDEREA MIXTA", "INTREPRINDEREA MUNICIPALA", "GOSPODARIA TARANEASCA", "SOCIETATEA PE ACTIUNI", "SOCIETATE PE ACTIUNI",
        "ASOCIATIA OBSTEASCA", "ООО", "ОБЩЕСТВО С ОГРАНИЧЕННОЙ ОТВЕТСТВЕННОСТЬЮ",
    ];

    /// <summary>Litere mari, fără diacritice (ș, ț, ă, â, î; și „ş”, „ţ” cu sedilă), fără ghilimele și punctuație, spații unice.</summary>
    public static string Basic(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToUpperInvariant(ch) : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>Cheia unei firme: denumirea fără forma juridică („GRISTEFAUTO S.R.L.” = „Gristefauto SRL” = „SRL «Gristefauto»”).</summary>
    public static string Company(string? name)
    {
        var basic = " " + Basic(name) + " ";
        foreach (var ph in LegalPhrases) basic = basic.Replace(" " + ph + " ", " ", StringComparison.Ordinal);
        var tokens = JoinInitials(basic.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var kept = tokens.Where(t => !LegalForms.Contains(t)).ToList();
        return string.Join(' ', kept.Count > 0 ? kept : tokens);
    }

    /// <summary>„S R L” → „SRL”, „I C S” → „ICS”: inițialele separate prin puncte devin un singur cuvânt.</summary>
    private static List<string> JoinInitials(string[] tokens)
    {
        var result = new List<string>();
        var run = new StringBuilder();
        foreach (var t in tokens)
        {
            if (t.Length == 1 && char.IsLetter(t[0])) { run.Append(t); continue; }
            if (run.Length > 0) { result.Add(run.ToString()); run.Clear(); }
            result.Add(t);
        }
        if (run.Length > 0) result.Add(run.ToString());
        return result;
    }

    /// <summary>Cheia unui articol: litere mari fără diacritice și punctuație; numerele lipite de unitate se despart („5W30” rămâne, „1L” → „1 L”).</summary>
    public static string Item(string? name)
    {
        var s = Basic(name);
        s = Regex.Replace(s, @"(?<=\d)(?=(L|ML|KG|G|M|MM|CM|BUC|PCS)\b)", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    /// <summary>Codul unui articol (cod furnizor / cod de bare): doar litere și cifre, majuscule.</summary>
    public static string Code(string? code) => Regex.Replace(Basic(code), @"\s+", "");

    /// <summary>IBAN-ul fără spații, cu majuscule.</summary>
    public static string Iban(string? iban) => Regex.Replace((iban ?? "").ToUpperInvariant(), @"[^A-Z0-9]", "");

    /// <summary>
    /// Asemănarea a două chei, 0–1: coeficientul Dice pe cuvinte („ULEI MOTOR 5W30 1 L” ~ „ULEI MOTOR 10W40 4 L” = 0,6);
    /// cuvintele lipite sau despărțite diferit („GRISTEFAUTO” ~ „GRISTEF AUTO GRUP”) se recunosc după forma fără spații.
    /// Servește doar la propuneri: nicio asociere automată nu se face după asemănare.
    /// </summary>
    public static double Similarity(string a, string b)
    {
        var x = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var y = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (x.Count == 0 || y.Count == 0) return 0;
        var dice = 2.0 * x.Intersect(y).Count() / (x.Count + y.Count);
        var ca = a.Replace(" ", ""); var cb = b.Replace(" ", "");
        var (shortKey, longKey) = ca.Length <= cb.Length ? (ca, cb) : (cb, ca);
        var compact = shortKey.Length >= 5 && longKey.Contains(shortKey, StringComparison.Ordinal) ? 0.5 + 0.5 * shortKey.Length / longKey.Length : 0;
        return Math.Max(dice, compact);
    }
}

/// <summary>O firmă din nomenclator (partener sau organizație) cu identificatorii ei.</summary>
public sealed record PartyRecord(Guid Id, string Code, string Name, string? FullName, string? FiscalCode, string? VatCode, IReadOnlyList<string> Ibans);

/// <summary>Firma găsită într-un document (din PDF, extras, import).</summary>
public sealed record PartyQuery(string? Name, string? FiscalCode, string? VatCode, string? Iban);

public enum MatchBasis { None, FiscalCode, VatCode, Iban, Name }

/// <summary>
/// Rezultatul identificării: <see cref="Match"/> se folosește automat doar când <see cref="NeedsReview"/> este false
/// sau când temeiul (<see cref="Basis"/>) este explicit acceptat; <see cref="Conflicts"/> opresc asocierea automată.
/// </summary>
public sealed class PartyMatch
{
    public PartyRecord? Match { get; init; }
    public MatchBasis Basis { get; init; }
    public bool NeedsReview { get; init; }
    public List<string> Notes { get; } = [];
    public List<string> Conflicts { get; } = [];
    public List<PartyRecord> Candidates { get; } = [];
    /// <summary>Firmă cu adevărat nouă: nimic din nomenclator nu are același cod fiscal, IBAN sau denumire.</summary>
    public bool IsNew => Match is null && Conflicts.Count == 0 && Candidates.Count == 0;
}

/// <summary>
/// Identificarea centralizată a firmelor (D-091): codul fiscal (IDNO) are prioritate, apoi codul TVA, IBAN-ul și denumirea normalizată.
/// Nu unește niciodată automat firme cu coduri fiscale diferite; contradicțiile (IDNO al unei firme, IBAN al alteia) cer verificarea utilizatorului.
/// </summary>
public static class PartyMatcher
{
    public static PartyMatch Match(PartyQuery q, IReadOnlyList<PartyRecord> all)
    {
        var fc = Digits(q.FiscalCode);
        var vat = Digits(q.VatCode);
        var iban = NameNormalizer.Iban(q.Iban);
        var key = NameNormalizer.Company(q.Name);
        bool SameName(PartyRecord r) => key.Length > 0 && (NameNormalizer.Company(r.Name) == key || NameNormalizer.Company(r.FullName) == key);
        bool HasIban(PartyRecord r) => iban.Length > 0 && r.Ibans.Any(i => NameNormalizer.Iban(i) == iban);
        string Label(PartyRecord r) => $"{r.Name} (cod {r.Code}{(r.FiscalCode is null ? "" : ", IDNO " + r.FiscalCode)})";

        if (fc is not null)
        {
            var byFc = all.Where(r => Digits(r.FiscalCode) == fc).OrderBy(r => r.Code, StringComparer.Ordinal).ToList();
            if (byFc.Count > 0)
            {
                var m = byFc[0];
                var res = new PartyMatch { Match = m, Basis = MatchBasis.FiscalCode, NeedsReview = false };
                if (byFc.Count > 1)
                    res.Notes.Add($"Codul fiscal {fc} apare la {byFc.Count} parteneri ({string.Join("; ", byFc.Select(Label))}) — duplicate în nomenclator; s-a folosit primul.");
                // IBAN-ul documentului aparține altei firme din nomenclator → contradicție
                var ibanOwner = all.FirstOrDefault(r => HasIban(r) && Digits(r.FiscalCode) is { } other && other != fc);
                if (ibanOwner is not null)
                    return Stop(res, $"IBAN-ul {iban} aparține partenerului {Label(ibanOwner)}, dar codul fiscal din document ({fc}) este al lui {Label(m)}.");
                // denumirea complet diferită la același IDNO → verificare (redenumire sau cod greșit în document)
                if (key.Length > 0 && !byFc.Any(SameName) && byFc.All(r => NameNormalizer.Similarity(NameNormalizer.Company(r.Name), key) == 0
                                                                        && NameNormalizer.Similarity(NameNormalizer.Company(r.FullName), key) == 0))
                    return Stop(res, $"Codul fiscal {fc} este al partenerului {Label(m)}, dar documentul indică denumirea „{q.Name}”.");
                return res;
            }
            // același nume, alt cod fiscal: firme diferite — nu se unesc
            foreach (var r in all.Where(r => SameName(r) && Digits(r.FiscalCode) is { } other && other != fc))
                return new PartyMatch { Basis = MatchBasis.None, NeedsReview = true }.With(m =>
                    m.Notes.Add($"În nomenclator există {Label(r)} cu aceeași denumire, dar alt cod fiscal ({fc} în document): nu se unesc, se propune un partener nou."));
        }
        if (vat is not null && all.Where(r => Digits(r.VatCode) == vat).ToList() is [var v])
            return Checked(new PartyMatch { Match = v, Basis = MatchBasis.VatCode, NeedsReview = fc is not null && Digits(v.FiscalCode) is not null });
        if (iban.Length > 0)
        {
            var byIban = all.Where(HasIban).ToList();
            if (byIban.Count == 1)
                return Checked(new PartyMatch { Match = byIban[0], Basis = MatchBasis.Iban, NeedsReview = !SameName(byIban[0]) });
            if (byIban.Count > 1)
            {
                var res = new PartyMatch { NeedsReview = true };
                res.Candidates.AddRange(byIban);
                res.Conflicts.Add($"IBAN-ul {iban} apare la mai mulți parteneri: {string.Join("; ", byIban.Select(Label))}.");
                return res;
            }
        }
        if (key.Length > 0)
        {
            var byName = all.Where(SameName).ToList();
            // cu cod fiscal în document, doar partenerii fără cod fiscal pot fi aceeași firmă
            if (fc is not null) byName = byName.Where(r => Digits(r.FiscalCode) is null).ToList();
            if (byName.Count == 1)
            {
                var res = new PartyMatch { Match = byName[0], Basis = MatchBasis.Name, NeedsReview = true };
                res.Notes.Add($"Asociat după denumire cu {Label(byName[0])}" + (fc is null ? "; documentul nu are cod fiscal." : $"; partenerul nu are cod fiscal în nomenclator (documentul: {fc})."));
                return res;
            }
            if (byName.Count > 1)
            {
                var res = new PartyMatch { NeedsReview = true };
                res.Candidates.AddRange(byName);
                res.Conflicts.Add($"Denumirea „{q.Name}” corespunde mai multor parteneri: {string.Join("; ", byName.Select(Label))}. Alegeți partenerul.");
                return res;
            }
            // propuneri: denumiri asemănătoare (nu se asociază automat)
            var similar = all.Select(r => (r, s: Math.Max(NameNormalizer.Similarity(NameNormalizer.Company(r.Name), key), NameNormalizer.Similarity(NameNormalizer.Company(r.FullName), key))))
                             .Where(x => x.s >= 0.5).OrderByDescending(x => x.s).Take(5).Select(x => x.r).ToList();
            if (similar.Count > 0 && fc is null)
            {
                var res = new PartyMatch { NeedsReview = true };
                res.Candidates.AddRange(similar);
                res.Notes.Add($"Parteneri cu denumire asemănătoare: {string.Join("; ", similar.Select(Label))}.");
                return res;
            }
        }
        return new PartyMatch();

        PartyMatch Checked(PartyMatch m)
        {
            // potrivire după TVA / IBAN, dar documentul are alt IDNO decât partenerul → contradicție
            if (fc is not null && Digits(m.Match!.FiscalCode) is { } other && other != fc)
                return Stop(m, $"Partenerul {Label(m.Match)} are codul fiscal {other}, iar documentul {fc}.");
            if (m.Basis == MatchBasis.Iban && m.NeedsReview)
                m.Notes.Add($"Asociat după IBAN cu {Label(m.Match!)}; denumirea din document: „{q.Name}”.");
            return m;
        }
    }

    private static PartyMatch Stop(PartyMatch m, string conflict)
    {
        var r = new PartyMatch { Basis = m.Basis, NeedsReview = true };
        if (m.Match is not null) r.Candidates.Add(m.Match);
        r.Notes.AddRange(m.Notes);
        r.Conflicts.Add(conflict + " Asocierea automată este oprită: verificați și alegeți partenerul.");
        return r;
    }

    private static PartyMatch With(this PartyMatch m, Action<PartyMatch> a) { a(m); return m; }

    /// <summary>Doar cifrele codului; null pentru un cod gol.</summary>
    public static string? Digits(string? code)
    {
        var d = new string((code ?? "").Where(char.IsAsciiDigit).ToArray());
        return d.Length == 0 ? null : d;
    }
}

/// <summary>Un articol din nomenclator (marfă, serviciu, material).</summary>
public sealed record ItemRecord(Guid Id, string Code, string Name, string? Article, string? Barcode, string? Unit, string ItemKind);

/// <summary>Poziția din document (factură) care trebuie găsită în nomenclator.</summary>
public sealed record ItemQuery(string Name, string? Code, string? Unit);

public sealed class ItemMatch
{
    public ItemRecord? Match { get; init; }
    public string Basis { get; init; } = "";
    public List<ItemRecord> Candidates { get; } = [];
    public string? Note { get; set; }
    /// <summary>Nimic asemănător în nomenclator: articolul se poate crea.</summary>
    public bool IsNew => Match is null && Candidates.Count == 0;
}

/// <summary>
/// Identificarea articolelor existente (D-091): codul furnizorului / codul de bare, apoi denumirea normalizată.
/// Denumirile doar asemănătoare nu se unesc niciodată automat: se propun utilizatorului.
/// </summary>
public static class ItemMatcher
{
    public const double SuggestThreshold = 0.5;

    public static ItemMatch Match(ItemQuery q, IReadOnlyList<ItemRecord> all)
    {
        var code = NameNormalizer.Code(q.Code);
        if (code.Length >= 3)
        {
            var byCode = all.Where(r => NameNormalizer.Code(r.Article) == code || NameNormalizer.Code(r.Barcode) == code).ToList();
            if (byCode.Count == 1) return new ItemMatch { Match = byCode[0], Basis = "cod" };
            if (byCode.Count > 1)
            {
                var m = new ItemMatch { Note = $"Codul {q.Code} apare la {byCode.Count} articole: alegeți articolul." };
                m.Candidates.AddRange(byCode);
                return m;
            }
        }
        var key = NameNormalizer.Item(StripCode(q.Name, q.Code));
        if (key.Length == 0) return new ItemMatch();
        var byName = all.Where(r => NameNormalizer.Item(StripCode(r.Name, r.Article)) == key).ToList();
        if (byName.Count == 1) return new ItemMatch { Match = byName[0], Basis = "denumire" };
        if (byName.Count > 1)
        {
            var m = new ItemMatch { Note = $"Denumirea „{q.Name}” corespunde mai multor articole: alegeți articolul." };
            m.Candidates.AddRange(byName);
            return m;
        }
        var similar = all.Select(r => (r, s: NameNormalizer.Similarity(NameNormalizer.Item(StripCode(r.Name, r.Article)), key)))
                         .Where(x => x.s >= SuggestThreshold).OrderByDescending(x => x.s).Take(5).Select(x => x.r).ToList();
        var res = new ItemMatch();
        if (similar.Count > 0)
        {
            res.Candidates.AddRange(similar);
            res.Note = $"„{q.Name}” nu există exact în nomenclator; articole asemănătoare: {string.Join("; ", similar.Select(r => $"{r.Name} (cod {r.Code})"))}.";
        }
        return res;
    }

    /// <summary>Denumirea fără codul furnizorului de la început („164004395R *FILTRU …” → „FILTRU …”).</summary>
    public static string StripCode(string name, string? code)
    {
        var s = name.Trim();
        if (!string.IsNullOrWhiteSpace(code))
            for (var i = 0; i < 2 && s.StartsWith(code.Trim(), StringComparison.OrdinalIgnoreCase); i++)
                s = s[code.Trim().Length..].TrimStart(' ', '.', '*', '-', ':');
        return s;
    }
}
