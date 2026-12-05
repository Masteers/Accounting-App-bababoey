namespace CE.Platform.Tax;

/// <summary>
/// Forma IRM19 — Informație privind stabilirea drepturilor sociale și medicale aferente raporturilor de muncă
/// (anexa nr.3 la Ordinul MF nr.126 din 04.10.2017; modul de completare — anexa nr.4, în redacția din 2024).
/// Clasificatoarele sunt preluate din anexele nr.7, 8 și 9 ale aceluiași ordin (textul consolidat publicat de SFS, citit la 01.12.2026).
/// Nu se adaugă coduri care nu apar în aceste anexe (D-075).
/// </summary>
public static class Irm19
{
    public const string Annex = "IRM19 — înscrieri";

    // coloanele formularului oficial (col.1 – col.12) + termenul calculat de program
    public const string Nr = "Nr. (col.1)", Name = "Numele, prenumele (col.2)", Idnp = "IDNP (col.3)", Cpas = "CPAS (col.4)",
        Category = "Categoria (col.5)", From = "De la data (col.6)", To = "Până la data (col.7)", Relation = "Codul raporturilor de muncă (col.8)",
        Reason = "Motivul eliberării (col.9)", RelationDate = "Data atribuirii col.8 (col.10)", Function = "Codul funcției, condiții speciale (col.11)",
        FunctionDate = "Data atribuirii col.11 (col.12)", Deadline = "Termen de prezentare (calculat)";

    /// <summary>Cheile ascunse ale rândului: angajatul, rândul introdus manual, explicația sursei.</summary>
    public const string EmployeeKey = "@employee", ManualKey = "@manual", SourceKey = "@source";

    public static readonly string[] Columns = [Nr, Name, Idnp, Cpas, Category, From, To, Relation, Reason, RelationDate, Function, FunctionDate, Deadline];

    /// <summary>Anexa nr.7 — Clasificatorul raporturilor de muncă (codurile 06–10 doar pentru militari).</summary>
    public static readonly (string Code, string Name)[] RelationCodes =
    [
        ("01", "Angajare pe perioadă nedeterminată"),
        ("05", "Angajare pe perioadă determinată"),
        ("02", "Încetarea raporturilor de muncă"),
        ("03", "Suspendarea contractului individual de muncă"),
        ("04", "Anularea suspendării contractului individual de muncă"),
        ("06", "Angajare pe perioadă nedeterminată, militar"),
        ("07", "Angajare pe perioadă determinată, militar"),
        ("08", "Încetarea raporturilor de muncă, militar"),
        ("09", "Suspendarea raporturilor de muncă, militar"),
        ("10", "Anularea suspendării raporturilor de muncă, militar"),
    ];

    /// <summary>Anexa nr.8 — Clasificatorul motivelor eliberării din câmpul muncii.</summary>
    public static readonly (string Code, string Name)[] DismissalReasons =
    [
        ("111", "Concedierea în legătură cu lichidarea unității (art.86 alin.1 lit.b) CM)"),
        ("112", "Concedierea în legătură cu încetarea activității angajatorului persoană fizică (art.86 alin.1 lit.b) CM)"),
        ("113", "Concedierea în legătură cu reducerea numărului sau a statelor de personal (art.86 alin.1 lit.c) CM)"),
        ("114", "Demisie (art.85 CM)"),
        ("115", "Încetarea contractului individual de muncă (art.82 CM, cu excepția lit.b)"),
        ("116", "Pierderea locului de muncă din alte motive de concediere conform CM"),
        ("211", "Decesul angajatorului persoană fizică, declararea acestuia decedat sau dispărut fără urmă (art.82 lit.b) CM)"),
        ("311", "Funcționar public: lichidarea instituției (art.63 alin.(1) lit.a), b) Legea 158/2008)"),
        ("312", "Funcționar public: reducerea statelor (art.63 alin.(1) lit.c) Legea 158/2008)"),
        ("313", "Funcționar public: demisie (art.65 Legea 158/2008)"),
        ("314", "Funcționar public: alte motive"),
        ("411", "Funcționar public cu statut special: lichidarea entității sau reducerea postului (art.38 alin.(1) lit.f) Legea 288/2017)"),
        ("412", "Funcționar public cu statut special: demisie (art.38 alin.(1) lit.a) Legea 288/2017)"),
        ("413", "Funcționar public cu statut special: alte motive prevăzute de art.38 Legea 288/2017"),
    ];

    /// <summary>Anexa nr.9 — categoriile utilizate la completarea Formei IRM19 (col.5).</summary>
    public static readonly (string Code, string Name)[] RiskCategories =
    [
        ("157", "Concediu pentru îngrijirea copilului până la 3 ani"),
        ("158", "Concediu suplimentar neplătit pentru îngrijirea copilului de la 3 până la 4 ani"),
        ("165", "Concediu paternal"),
    ];

    public static bool IsDismissal(string? relation) => relation is "02" or "08";
    public static bool IsHire(string? relation) => relation is "01" or "05" or "06" or "07";

    /// <summary>Codul de încetare corespunzător codului de angajare (militarii: 08, ceilalți: 02).</summary>
    public static string DismissalCodeFor(string? hireCode) => hireCode is "06" or "07" ? "08" : "02";

    /// <summary>
    /// Termenul: 10 zile lucrătoare, socotite din ziua următoare datei din ordin (instrucțiunea, pct.2).
    /// Programul socotește zilele lucrătoare luni–vineri; sărbătorile legale nu sunt scăzute (de verificat de contabil, D-075).
    /// </summary>
    public static DateOnly DeadlineFor(DateOnly eventDate)
    {
        var d = eventDate;
        for (var n = 0; n < 10;)
        {
            d = d.AddDays(1);
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) n++;
        }
        return d;
    }

    /// <summary>Data înscrierii (după care se socotește termenul): col.10, altfel col.6, altfel col.12.</summary>
    public static DateOnly? EventDate(IReadOnlyDictionary<string, string> r) =>
        ParseDate(r.GetValueOrDefault(RelationDate)) ?? ParseDate(r.GetValueOrDefault(From)) ?? ParseDate(r.GetValueOrDefault(FunctionDate));

    public static DateOnly? ParseDate(string? s) =>
        DateOnly.TryParseExact(s?.Trim(), "dd.MM.yyyy", out var d) ? d : null;

    public static string Date(DateOnly? d) => d?.ToString("dd.MM.yyyy") ?? "";

    /// <summary>Verificările unui rând după instrucțiunea oficială (pct.8). Întoarce (blocant, text).</summary>
    public static IEnumerable<(bool Blocking, string Text)> Check(IReadOnlyDictionary<string, string> r)
    {
        var who = $"Rândul {r.GetValueOrDefault(Nr)} ({r.GetValueOrDefault(Name)})";
        string V(string k) => r.GetValueOrDefault(k)?.Trim() ?? "";
        if (V(Idnp) is not { Length: 13 } idnp || !idnp.All(char.IsDigit))
            yield return (true, $"{who}: IDNP (col.3) este obligatoriu (13 cifre). Pentru persoanele fără IDNP informația se prezintă suplimentar pe hârtie la CNAM.");
        if (V(Cpas) is { Length: > 0 } cpas && cpas != "0" && (cpas.Length != 13 || !cpas.All(char.IsDigit)))
            yield return (true, $"{who}: CPAS (col.4) are 13 cifre sau „0” dacă lipsește.");
        var rel = V(Relation); var cat = V(Category); var fn = V(Function);
        if (rel.Length == 0 && cat.Length == 0 && fn.Length == 0)
            yield return (true, $"{who}: înscrierea nu are nici codul raporturilor de muncă (col.8), nici categoria (col.5), nici funcția (col.11).");
        if (rel.Length > 0 && RelationCodes.All(c => c.Code != rel))
            yield return (true, $"{who}: codul {rel} nu există în Clasificatorul raporturilor de muncă (anexa nr.7).");
        if (rel.Length > 0 && ParseDate(V(RelationDate)) is null)
            yield return (true, $"{who}: lipsește data atribuirii la codul din col.8 (col.10).");
        if (IsDismissal(rel) && V(Reason).Length == 0)
            yield return (true, $"{who}: la încetarea raporturilor de muncă se indică motivul eliberării (col.9) — fișa angajatului.");
        if (V(Reason) is { Length: > 0 } reason)
        {
            if (DismissalReasons.All(c => c.Code != reason))
                yield return (true, $"{who}: codul {reason} nu există în Clasificatorul motivelor eliberării (anexa nr.8).");
            if (!IsDismissal(rel))
                yield return (true, $"{who}: motivul eliberării (col.9) se indică doar cu codul 02 / 08 în col.8.");
        }
        if (cat.Length > 0)
        {
            if (RiskCategories.All(c => c.Code != cat))
                yield return (true, $"{who}: categoria {cat} nu este o categorie a Formei IRM19 (anexa nr.9: 157, 158, 165).");
            var from = ParseDate(V(From)); var to = ParseDate(V(To));
            if (from is null || to is null) yield return (true, $"{who}: pentru categoria din col.5 se indică data începerii și a încheierii perioadei (col.6, col.7).");
            else if (to < from) yield return (true, $"{who}: data din col.7 este anterioară datei din col.6.");
            if (IsHire(rel) || IsDismissal(rel))
                yield return (true, $"{who}: col.5–7 nu se completează pentru persoanele angajate și eliberate.");
        }
        else if (V(From).Length > 0 || V(To).Length > 0)
            yield return (true, $"{who}: col.6, col.7 se completează doar împreună cu categoria din col.5.");
        if (fn.Length > 0 && ParseDate(V(FunctionDate)) is null)
            yield return (true, $"{who}: lipsește data atribuirii la codul funcției (col.12).");
        if (fn.Length == 0 && V(FunctionDate).Length > 0)
            yield return (true, $"{who}: col.12 se completează doar cu codul funcției din col.11.");
    }
}
