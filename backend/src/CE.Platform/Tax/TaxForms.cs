namespace CE.Platform.Tax;

/// <summary>Stările unei declarații. „Transmisă / acceptată / respinsă” se pun doar manual, cu referința primită de la SFS.</summary>
public static class DeclarationStatus
{
    public const string Draft = "draft", Generated = "generated", Validated = "validated", Ready = "ready",
        Submitted = "submitted", Accepted = "accepted", Rejected = "rejected", Corrected = "corrected";

    public static string NameOf(string s) => s switch
    {
        Draft => "Ciornă",
        Generated => "Generată",
        Validated => "Validată intern",
        Ready => "Pregătită pentru transmitere",
        Submitted => "Transmisă (confirmare SFS introdusă)",
        Accepted => "Acceptată de SFS",
        Rejected => "Respinsă de SFS",
        Corrected => "Înlocuită printr-o corectare",
        _ => s,
    };
}

public enum BoxKind
{
    /// <summary>Calculat automat din contabilitate (registre, salarii, rulaje).</summary>
    Computed,
    /// <summary>Calculat din alte boxe după formula oficială.</summary>
    Formula,
    /// <summary>Introdus de utilizator (date pe care programul nu le ține: import, ajustări, restituiri …).</summary>
    Manual,
}

/// <summary>Un rând / o boxă a formularului oficial.</summary>
/// <param name="Section">Anexa în care apare boxa (null = formularul principal); ordinea din listă rămâne ordinea de calcul.</param>
public sealed record BoxDef(string Code, string Label, BoxKind Kind, string? Formula = null, string? Hint = null, string? Section = null);

/// <summary>Valoarea unei boxe într-o declarație; <see cref="Documents"/> = documentele din care provine suma („Arată sursa sumei”).</summary>
public sealed class BoxValue
{
    public string Code { get; set; } = "";
    public decimal Value { get; set; }
    public string? Source { get; set; }
    public List<Guid> Documents { get; set; } = [];
}

public sealed record DeclarationIssue(bool Blocking, string Text);

/// <summary>Formularul oficial: sursa (SFS), versiunea, periodicitatea, termenul și boxele.</summary>
public sealed record TaxFormDef(
    string Code, string Title, string Version, string LegalAct, string OfficialUrl, bool Monthly,
    bool Implemented, string? NotImplementedReason, IReadOnlyList<BoxDef> Boxes, string DeadlineText, bool EventBased = false,
    (int Month, int Day)? AnnualDeadline = null)
{
    /// <summary>
    /// Termenul legal de prezentare pentru perioada dată (D-071: de confirmat de contabil, configurat în cod).
    /// Formularele pe evenimente (IRM19): 10 zile lucrătoare de la data evenimentului (D-075).
    /// </summary>
    public DateOnly Deadline(DateOnly periodEnd) => EventBased ? Irm19.DeadlineFor(periodEnd)
        : Monthly
        ? new DateOnly(periodEnd.Year, periodEnd.Month, 1).AddMonths(1).AddDays(24)   // ziua de 25 a lunii următoare
        : AnnualDeadline is { } ad ? new DateOnly(periodEnd.Year + 1, ad.Month, ad.Day)
        : new DateOnly(periodEnd.Year + 1, 3, 25);                                     // 25 martie al anului următor
}

/// <summary>
/// Registrul formularelor (D-069). Structura TVA12, VEN12, IPC21, IRM19, IALS21 și IU17 este preluată din formularele și instrucțiunile oficiale
/// publicate pe sfs.md (citite la 01.12.2026, vezi docs/TAX_FORM_VERSIONS.md); celelalte formulare sunt înregistrate, dar nu se generează
/// până la implementarea structurii lor oficiale — nu se inventează rânduri.
/// </summary>
public static class TaxForms
{
    public static readonly TaxFormDef Tva12 = new(
        "TVA12", "Declarația privind TVA (Forma TVA 12)",
        "Formular aplicabil din ianuarie 2023; modul de completare în vigoare din 01.01.2026",
        "Anexa nr.1 (formular) și Anexa nr.2 (modul de completare) la Ordinul IFPS nr.1164 din 25.10.2012, în redacția în vigoare",
        "https://sfs.md/ro/formular/persoane_juridice", Monthly: true, Implemented: true, null,
        [
            new("1", "Livrări de mărfuri și servicii (cota standard) — valoarea fără TVA", BoxKind.Computed),
            new("2", "Suma TVA aferentă livrărilor de la boxa 1", BoxKind.Computed),
            new("3", "Livrări de mărfuri, servicii la cotă redusă — valoarea fără TVA", BoxKind.Computed),
            new("4", "Suma TVA aferentă livrărilor la cotă redusă", BoxKind.Computed),
            new("5", "Livrări scutite de TVA cu drept de deducere", BoxKind.Computed, Hint: "în program: livrările la cota 0%"),
            new("6", "Livrări scutite de TVA fără drept de deducere", BoxKind.Computed, Hint: "în program: rândurile marcate „Scutit de TVA”"),
            new("7", "Import și procurări de servicii (art.109 alin.(2), taxare inversă energie / gaze)", BoxKind.Manual),
            new("8", "Suma TVA aferentă importului și procurării de servicii", BoxKind.Manual),
            new("9", "Taxare inversă (art.95 alin.(1) lit.e), f); art.103 alin.(1) pct.29))", BoxKind.Manual),
            new("10", "Suma TVA aferentă taxării inverse", BoxKind.Manual),
            new("11", "Ajustarea TVA aferentă livrărilor", BoxKind.Manual),
            new("12", "Total livrări", BoxKind.Formula, "1+3+5+6"),
            new("13", "Suma totală a TVA calculate", BoxKind.Formula, "2+4+8+11"),
            new("13.1", "Inclusiv plăți anticipate (în avans)", BoxKind.Manual, Hint: "avansurile nu sunt ținute separat în program"),
            new("14", "Procurări de mărfuri, servicii — valoarea fără TVA", BoxKind.Computed),
            new("15", "Suma TVA aferentă procurărilor (destinată deducerii, art.102)", BoxKind.Computed),
            new("16", "Import și procurări de mărfuri, servicii", BoxKind.Manual),
            new("17", "Suma TVA aferentă importului și procurărilor de la boxa 16", BoxKind.Manual),
            new("18", "Ajustarea TVA aferentă procurărilor", BoxKind.Manual),
            new("19", "Suma TVA spre deducere din perioada precedentă", BoxKind.Manual, Hint: "completată automat din boxa 23 a declarației precedente; se adaugă manual boxa 24 nesolicitată / neacceptată spre restituire"),
            new("20", "Total TVA spre deducere", BoxKind.Formula, "15+17+18+19"),
            new("21", "TVA aferentă bugetului", BoxKind.Formula, "max(13-20,0)"),
            new("22", "TVA aferentă bugetului pentru taxarea inversă (= boxa 10)", BoxKind.Formula, "10"),
            new("23", "Suma TVA spre deducere în perioada ulterioară", BoxKind.Formula, "max(20-13-24,0)"),
            new("24", "TVA spre restituire", BoxKind.Manual),
        ],
        "până la data de 25 a lunii următoare perioadei fiscale (de confirmat)");

    public static readonly TaxFormDef Ven12 = new(
        "VEN12", "Declarația cu privire la impozitul pe venit (Forma VEN 12)",
        "Formular aplicabil începând cu perioada fiscală 2024",
        "Formularul-tip, anexă la Ordinul Ministerului Finanțelor nr.99 din 25.10.2023",
        "https://sfs.md/ro/formular/persoane_juridice", Monthly: false, Implemented: true, null,
        [
            new("0101", "Suma totală a veniturilor constatate conform contabilității financiare (clasa „Venituri”)", BoxKind.Computed),
            new("0102", "Suma totală a cheltuielilor constatate conform contabilității financiare (clasa „Cheltuieli”)", BoxKind.Computed,
                Hint: "fără cheltuiala privind impozitul pe venit (731), rândul 010 fiind înainte de impozitare"),
            new("010", "Profitul (pierderea) perioadei de gestiune până la impozitare", BoxKind.Formula, "0101-0102"),
            .. Ven12Annexes.Income,
            new("020", "Ajustarea veniturilor conform legislației fiscale (anexa 1D, total col.4)", BoxKind.Formula, Ven12Annexes.IncomeTotal),
            .. Ven12Annexes.Expenses,
            new("030", "Ajustarea cheltuielilor conform legislației fiscale (anexa 2D, total col.4)", BoxKind.Formula, Ven12Annexes.ExpensesTotal),
            new("040", "Venitul (pierderi) obținut în perioada fiscală, luând în considerare ajustările", BoxKind.Formula, "010+020-030"),
            new("050", "Donații în scopuri filantropice și sponsorizare, în limitele stabilite (≤ rândul 040 × 5%)", BoxKind.Manual),
            new("060", "Cheltuieli neconfirmate documentar, în limitele art.24 alin.(10) (≤ rândul 040 × 0,2%)", BoxKind.Manual),
            new("0701", "Suma scutirilor (pentru persoanele fizice)", BoxKind.Manual),
            new("070", "Venitul impozabil fără pierderile fiscale ale anilor precedenți (persoane juridice)", BoxKind.Formula, "max(040-050-060,0)"),
            new("080", "Pierderile fiscale reportate din perioadele precedente, permise spre deducere (≤ rândul 070)", BoxKind.Manual),
            new("0901", "Venitul impozabil până la aplicarea facilităților fiscale", BoxKind.Formula, "070-080"),
            new("0902", "Venitul scutit de impozitare (anexa 4D, totalul col.3)", BoxKind.Computed, Hint: "din fila „Anexa 4D”"),
            new("090", "Suma venitului impozabil", BoxKind.Formula, "0901-0902"),
            new("100", "Suma pierderilor fiscale (rezultatul negativ de la rândul 070)", BoxKind.Formula, "max(050+060-040,0)"),
            new("110", "Cota impozitului pe venit, %", BoxKind.Manual, Hint: "se confirmă de contabil pentru perioada declarată"),
            new("120", "Suma impozitului pe venit (rândul 090 × rândul 110)", BoxKind.Formula, "090*110/#100"),
            new("130", "Facilitățile fiscale acordate din impozitul calculat (anexa 6D, totalul col.5)", BoxKind.Computed, Hint: "din fila „Anexa 6D”"),
            new("140", "Facilitățile acordate sub formă de scutire a venitului din rândul 0902 (anexa 4D, col.4; informativ)", BoxKind.Computed,
                Hint: "din fila „Anexa 4D”; nu intră în rândurile 150–200"),
            new("150", "Impozitul pe venit în perioada fiscală curentă, exceptând facilitățile (120 – 130)", BoxKind.Formula, "120-130"),
            .. Ven12Annexes.Foreign,
            new("1601", "Impozitul pe venit achitat în străinătate (anexa 7D, rândul 16020)", BoxKind.Formula, "7D.16020"),
            new("160", "Suma trecerilor în cont conform art.82 (= rândul 1601)", BoxKind.Formula, "1601"),
            new("170", "Impozitul pe venit pasibil reflectării în contul curent al contribuabilului (150 – 160)", BoxKind.Formula, "150-160"),
            new("1801", "Impozitul pe venit achitat în rate pe parcursul perioadei (art.84)", BoxKind.Manual),
            new("1802", "Impozitul reținut în prealabil la plata dividendelor, de trecut în cont (art.80¹)", BoxKind.Manual),
            new("180", "Suma totală a impozitului achitat în perioada fiscală (1801 + 1802)", BoxKind.Formula, "1801+1802"),
            new("190", "Total impozitul pe venit spre plată (150 – 160 – 180)", BoxKind.Formula, "max(150-160-180,0)"),
            new("200", "Suma plății în plus a impozitului pe venit (160 + 180 – 150)", BoxKind.Formula, "max(160+180-150,0)"),
            .. Ven12Annexes.Installments,
        ],
        "până la 25 martie a anului următor perioadei fiscale (de confirmat)");

    public static readonly TaxFormDef Ipc21 = new(
        "IPC21", "Declarație privind reținerea impozitului pe venit, a primelor CNAM și a contribuțiilor CNAS (Forma IPC21)",
        "Se utilizează începând cu perioada fiscală iunie 2025",
        "Anexa nr.1 la Ordinul Ministerului Finanțelor nr.94 din 30.07.2020 (modificat prin Ordinul MF nr.47 din 02.06.2025)",
        "https://sfs.md/ro/formular/persoane_juridice", Monthly: true, Implemented: true, null,
        [
            new("11.4", "Tabelul 1, cod 11 (SAL) — venitul calculat și îndreptat spre achitare (col.4)", BoxKind.Computed),
            new("11.5", "Tabelul 1, cod 11 (SAL) — impozitul pe venit reținut (col.5)", BoxKind.Computed),
            new("11.6", "Tabelul 1, cod 11 (SAL) — primele CNAM reținute (col.6)", BoxKind.Computed),
            .. Ipc21Sources.Boxes,
            new("61.4", "Tabelul 1, cod 61 TOTAL — suma totală a veniturilor achitate (col.4)", BoxKind.Formula, Ipc21Sources.Total(4)),
            new("61.5", "Tabelul 1, cod 61 TOTAL — suma totală a impozitului reținut (col.5)", BoxKind.Formula, Ipc21Sources.Total(5)),
            new("61.6", "Tabelul 1, cod 61 TOTAL — primele CNAM reținute (col.6)", BoxKind.Formula, "11.6"),
            new("CTRL", "Suma de control: col.5 codul 61 − col.5 (codurile 41–49, 491)", BoxKind.Formula, Ipc21Sources.Control),
            .. Ipc21Sources.Dividends,
            new("T2.9", "Tabelul 2 — total baza de calcul a contribuției de asigurări sociale (col.9)", BoxKind.Computed),
            new("T2.11", "Tabelul 2 — total contribuția de asigurări sociale calculată (col.11)", BoxKind.Computed),
        ],
        "până la data de 25 a lunii următoare perioadei fiscale (de confirmat)");

    /// <summary>
    /// IRM19: nu are boxe numerice — tabelul înscrierilor (col.1–12) este anexa <see cref="Irm19.Annex"/>. Se prezintă pe evenimente
    /// (angajare, modificare / încetare, concediu de îngrijire a copilului, concediu paternal, funcție cu condiții speciale), nu lunar.
    /// </summary>
    public static readonly TaxFormDef Irm19Form = new(
        "IRM19", "Informație privind stabilirea drepturilor sociale și medicale aferente raporturilor de muncă (Forma IRM19)",
        "Formular aplicabil din iulie 2024 (sfs.md); modul de completare cu modificările Ordinului MF nr.75 din 27.06.2024",
        "Anexa nr.3 (formular) și anexa nr.4 (modul de completare) la Ordinul Ministerului Finanțelor nr.126 din 04.10.2017; clasificatoarele — anexele nr.7, 8, 9",
        "https://sfs.md/ro/formular/persoane_juridice", Monthly: false, Implemented: true, null, [],
        "în termen de până la 10 zile lucrătoare de la data din ordin (angajare, modificare / încetare, concediu)", EventBased: true);

    /// <summary>IALS21: totalurile notei (rândul TOTAL și suma de control); înscrierile col.1–16 și anexa persoanelor întreținute sunt anexe.</summary>
    public static readonly TaxFormDef Ials21Form = new(
        "IALS21", "Nota de informare privind salariul și alte plăți efectuate de angajator în folosul angajaților și impozitul pe venit reținut (Forma IALS21)",
        "Formular în redacția Ordinului MF nr.119 din 30.09.2021 (sfs.md); modul de completare modificat prin Ordinul MF nr.103 din 17.09.2024",
        "Anexa nr.1 (formular), anexa nr.2 (modul de completare) și anexa nr.3 (clasificatorul țărilor) la Ordinul Ministerului Finanțelor nr.95 din 30.07.2020",
        "https://sfs.md/ro/formular/persoane_juridice", Monthly: false, Implemented: true, null,
        [
            new("NR", "Numărul de înscrieri", BoxKind.Computed),
            new("T6", "TOTAL col.6 — suma totală a venitului îndreptată spre achitare", BoxKind.Computed,
                Hint: "în program: salariul brut din calculele contabilizate pentru lunile anului"),
            new("T8", "TOTAL col.8 — scutirea personală (P)", BoxKind.Computed),
            new("T9", "TOTAL col.9 — scutirea majoră (M)", BoxKind.Computed),
            new("T10", "TOTAL col.10 — scutirea pentru soț / soție (Sm)", BoxKind.Computed),
            new("T11", "TOTAL col.11 — scutirea pentru persoanele întreținute (N)", BoxKind.Computed),
            new("T12", "TOTAL col.12 — scutirea pentru persoanele întreținute cu dizabilități (H)", BoxKind.Computed,
                Hint: "programul nu distinge persoanele întreținute cu dizabilități: 0"),
            new("T13", "TOTAL col.13 — suma totală a scutirilor (col.8+9+10+11+12)", BoxKind.Formula, "T8+T9+T10+T11+T12"),
            new("T14", "TOTAL col.14 — primele CNAM reținute", BoxKind.Computed),
            new("T15", "TOTAL col.15 — contribuțiile individuale CNAS reținute", BoxKind.Computed,
                Hint: "programul calculează doar contribuția angajatorului: 0"),
            new("T16", "TOTAL col.16 — impozitul pe venit reținut", BoxKind.Computed),
            new("CTRL", "Suma de control (suma totală pe notă, col.16)", BoxKind.Formula, "T16"),
        ],
        "până la 25 ianuarie a anului următor (presa fiscală, monitorul.fisc.md — de confirmat cu art.92 din Codul fiscal)", AnnualDeadline: (1, 25));

    /// <summary>
    /// IU17: impozitul unic al rezidenților parcurilor IT (lunar). Cotele 7% (codul 010) și 30% (codul 020) sunt tipărite în formularul oficial.
    /// Rândurile A… sunt anexa „Indicatorii ce țin de determinarea ponderii activității desfășurate în parc”.
    /// </summary>
    public static readonly TaxFormDef Iu17Form = new(
        "IU17", "Declarația cu privire la impozitul unic (Forma IU17)",
        "Formular aplicabil din decembrie 2024 (sfs.md, publicat 06.03.2025)",
        "Anexa nr.1 (formular) și anexa nr.2 (modul de completare) la Ordinul Ministerului Finanțelor nr.135 din 06.11.2017, în redacția în vigoare",
        "https://sfs.md/ro/formular/persoane_juridice", Monthly: true, Implemented: true, null,
        [
            new("011.3", "Cod 011 col.3 — venitul din vânzări (contul 611) al lunii, art.369 alin.(1)", BoxKind.Computed),
            new("012.3", "Cod 012 col.3 — suma ajustării venitului din vânzări, art.226²³ alin.(1)", BoxKind.Manual),
            new("010.3", "Cod 010 col.3 — total venituri din vânzări (011 + 012)", BoxKind.Formula, "011.3+012.3"),
            new("010.6", "Cod 010 col.6 — impozitul unic: col.3 × 7%", BoxKind.Formula, "010.3*#7/#100"),
            new("020.3", "Cod 020 col.3 — numărul de salariați angajați prin contract de muncă în luna gestionară", BoxKind.Computed,
                Hint: "din fișele angajaților: angajați cel puțin o zi în lună"),
            new("020.4", "Cod 020 col.4 — salariul mediu lunar pe economie, prognozat pentru anul de gestiune (lei)", BoxKind.Manual,
                Hint: "valoarea în vigoare la data completării — o introduce contabilul; se preia din declarația lunii precedente"),
            new("020.6", "Cod 020 col.6 — impozitul unic: col.3 × col.4 × 30%", BoxKind.Formula, "020.3*020.4*#30/#100"),
            new("030.6", "Cod 030 col.6 — suma impozitului unic spre plată (maximul dintre 010 și 020, col.6)", BoxKind.Formula, "max(010.6,020.6)"),
            new("CTRL", "Suma de control (rândul 030, col.6)", BoxKind.Formula, "030.6"),
            new("A1.3", "Anexă rând 1 col.3 — venitul din vânzări din declarație (cod 010 col.3), luna", BoxKind.Formula, "010.3"),
            new("A2.3", "Anexă rând 2 col.3 — venitul din serviciile / lucrările permise în parc (art.8 al Legii parcurilor IT), luna", BoxKind.Manual),
            new("A3.3", "Anexă rând 3 col.3 — ponderea activității în parc, % (rând 2 : rând 1 × 100)", BoxKind.Formula, "A2.3*#100/A1.3"),
            new("A1.4p", "Calcul intermediar (nu e rând al formularului): venitul din vânzări de la începutul anului, fără ajustarea lunii curente", BoxKind.Computed),
            new("A1.4", "Anexă rând 1 col.4 — venitul din vânzări de la începutul anului", BoxKind.Formula, "A1.4p+012.3"),
            new("A2.4", "Anexă rând 2 col.4 — venitul din activitățile permise în parc, de la începutul anului", BoxKind.Manual),
            new("A3.4", "Anexă rând 3 col.4 — ponderea activității în parc de la începutul anului, %", BoxKind.Formula, "A2.4*#100/A1.4"),
        ],
        "până la data de 25 a lunii următoare perioadei fiscale (de confirmat)");

    /// <summary>ISAPTI17: numărul de înscrieri, totalul col.4 și suma de control; înscrierile col.1–5 sunt anexa <see cref="Isapti17.Annex"/>.</summary>
    public static readonly TaxFormDef Isapti17Form = new(
        "ISAPTI17", "Nota de informare privind plățile salariale efectuate de către rezidentul parcului pentru tehnologia informației în folosul angajaților (Forma ISAPTI17)",
        "Formular publicat de SFS la 22.12.2022 (sfs.md)",
        "Anexa nr.3 (formular) și anexa nr.4 (modul de completare) la Ordinul Ministerului Finanțelor nr.135 din 06.11.2017",
        "https://sfs.md/ro/formular/persoane_juridice", Monthly: false, Implemented: true, null,
        [
            new("NR", "Numărul de înscrieri", BoxKind.Computed),
            new("T4", "Total col.4 — suma venitului din plățile salariale (lei)", BoxKind.Computed,
                Hint: "în program: salariul brut din calculele contabilizate pentru lunile anului"),
            new("CTRL", "Suma de control (suma totală pe notă, col.4)", BoxKind.Formula, "T4"),
        ],
        "termenul nu este indicat în formular și în modul de completare — programul propune 25 martie a anului următor (de confirmat)");

    private static TaxFormDef Registered(string code, string title, string version, string reason, bool monthly) =>
        new(code, title, version, "vezi docs/TAX_FORM_VERSIONS.md", "https://sfs.md/ro/formular/persoane_juridice", monthly, false, reason, [], "de stabilit din instrucțiunea oficială");

    public static readonly TaxFormDef[] All =
    [
        Tva12, Ven12, Ipc21, Irm19Form, Ials21Form, Iu17Form, Isapti17Form,
        Registered("SIMM24", "SIMM24", "—", "Formularul nu apare în lista oficială sfs.md/ro/formular/persoane_juridice (verificat 01.12.2026); nu se inventează.", false),
        Registered("UNIF25", "UNIF25", "—", "Formularul nu apare în lista oficială sfs.md/ro/formular/persoane_juridice (verificat 01.12.2026); nu se inventează.", false),
    ];

    /// <summary>
    /// Ordinea oficială a coloanelor fiecărei anexe. Anexele se păstrează în jsonb, care nu păstrează ordinea cheilor,
    /// deci afișarea, tipărirea și exportul folosesc această listă.
    /// </summary>
    public static readonly Dictionary<string, string[]> AnnexColumns = new()
    {
        ["TVA FACT — Lista facturilor fiscale primite"] = ["Nr.", "C/f al furnizorului", "Furnizor", "Data eliberării", "Seria", "Numărul", "Valoarea fără TVA", "Suma TVA"],
        ["TVA LIVR — Lista facturilor fiscale eliberate"] = ["Nr.", "C/f al beneficiarului", "Beneficiar", "Data eliberării", "Seria", "Numărul", "Valoarea fără TVA", "Suma TVA"],
        ["Tabelul nr.2 — persoanele asigurate"] = ["Nr.", "Numele, prenumele", "IDNP", "CPAS", "De la data", "Până la data", "Categoria", "Tariful (%)", "Codul funcției",
            "Baza de calcul", "Indemnizația", "Contribuția calculată"],
        [Irm19.Annex] = Irm19.Columns,
        [Ials21.Annex] = Ials21.Columns,
        [Ials21.DependentsAnnex] = [Ials21.DNr, Ials21.DEmployee, Ials21.DN, Ials21.DH],
        [Isapti17.Annex] = Isapti17.Columns,
        [RowAnnexes.Ven12_4D] = RowAnnexes.All[0].Columns,
        [RowAnnexes.Ven12_6D] = RowAnnexes.All[1].Columns,
        [RowAnnexes.Ven12_10D] = RowAnnexes.All[2].Columns,
    };

    /// <summary>Coloanele vizibile ale unei anexe, în ordinea oficială (cheile „@…” sunt interne).</summary>
    public static string[] ColumnsOf(string annex, IReadOnlyList<Dictionary<string, string>> rows) =>
        AnnexColumns.TryGetValue(annex, out var cols) ? cols : rows.FirstOrDefault()?.Keys.Where(k => !k.StartsWith('@')).ToArray() ?? [];

    public static TaxFormDef Get(string code) => All.FirstOrDefault(f => f.Code == code)
        ?? throw new Common.DomainException($"Formularul {code} nu este cunoscut.");

    /// <summary>Formularele care privesc firma după regimul ei (calendarul fiscal).</summary>
    public static IEnumerable<TaxFormDef> For(Companies.Company c) => All.Where(f => f.Code switch
    {
        "TVA12" => c.IsVatPayer,
        "ISAPTI17" or "IU17" => c.TaxRegime == "it_park",
        "SIMM24" or "UNIF25" => false,
        _ => c.TaxRegime is "general" or "it_park" or "individual",
    });

    /// <summary>Evaluează formulele oficiale (+, -, *, /, max(a,b), min(a,b); constantele cu #) peste valorile boxelor, în ordinea definirii.</summary>
    public static void ApplyFormulas(TaxFormDef form, Dictionary<string, BoxValue> boxes)
    {
        foreach (var b in form.Boxes.Where(b => b.Kind == BoxKind.Formula))
        {
            var v = Eval(b.Formula!, code => boxes.TryGetValue(code, out var x) ? x.Value : 0m);
            if (!boxes.TryGetValue(b.Code, out var box)) boxes[b.Code] = box = new BoxValue { Code = b.Code };
            box.Value = decimal.Round(v, 2, MidpointRounding.AwayFromZero);
            box.Source = "formula oficială: " + b.Formula;
        }
    }

    /// <summary>Evaluator minimal: termeni separați prin + și -, fiecare termen un produs/cât; max(a,b) / min(a,b) pe toată expresia.</summary>
    public static decimal Eval(string expr, Func<string, decimal> get)
    {
        expr = expr.Replace(" ", "");
        if ((expr.StartsWith("max(") || expr.StartsWith("min(")) && expr.EndsWith(')'))
        {
            int depth = 0, comma = -1;
            for (var i = 4; i < expr.Length - 1; i++)
            {
                if (expr[i] == '(') depth++;
                else if (expr[i] == ')') depth--;
                else if (expr[i] == ',' && depth == 0) { comma = i; break; }
            }
            if (comma > 0)
            {
                var (a, b) = (Eval(expr[4..comma], get), Eval(expr[(comma + 1)..^1], get));
                return expr.StartsWith("max(") ? Math.Max(a, b) : Math.Min(a, b);
            }
        }
        decimal total = 0; var sign = 1; var term = "";
        foreach (var ch in expr + "+")
        {
            if (ch is '+' or '-')
            {
                if (term.Length > 0) total += sign * Term(term, get);
                sign = ch == '+' ? 1 : -1; term = "";
            }
            else term += ch;
        }
        return total;
    }

    /// <summary>Un produs/cât de operanzi: codul unei boxe (ex. „090”) sau o constantă marcată cu # (ex. „#100”).</summary>
    private static decimal Term(string t, Func<string, decimal> get)
    {
        decimal v = 1; var op = '*'; var tok = "";
        foreach (var ch in t + "*")
        {
            if (ch is '*' or '/')
            {
                var x = tok.StartsWith('#') ? decimal.Parse(tok[1..], System.Globalization.CultureInfo.InvariantCulture) : get(tok);
                v = op == '*' ? v * x : x == 0 ? 0 : v / x;
                op = ch; tok = "";
            }
            else tok += ch;
        }
        return v;
    }
}
