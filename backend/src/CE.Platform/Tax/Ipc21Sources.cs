namespace CE.Platform.Tax;

/// <summary>
/// IPC21, Tabelul nr.1 — celelalte coduri ale surselor de venit (în afară de SAL) și Tabelul nr.1.1 (dividendele din profitul 2023–2025),
/// după formularul aplicabil din iunie 2025 (anexa nr.1 la Ordinul MF nr.94/2020, modificat prin Ordinul MF nr.47/2025) și instrucțiunea
/// (anexa nr.2), citite la 03.12.2026 (D-080). Programul nu are documente pentru aceste plăți: col.4 și col.5 se introduc manual.
/// Col.6 (primele CNAM) este „X” în formular pentru toate codurile în afară de 11; la codul 32 și col.5 este „X”.
/// </summary>
public static class Ipc21Sources
{
    public const string Section11 = "Tabelul nr.1.1";

    /// <summary>(codul rândului, codul sursei de venit, denumirea, are col.5).</summary>
    public static readonly (string Row, string Source, string Name, bool Tax)[] Rows =
    [
        ("21", "DOB", "Dobânzi, art.89 CF", true),
        ("22", "DOB BA", "Dobânzile achitate în folosul persoanelor fizice rezidente, art.901 alin.(37) CF", true),
        ("31", "PL", "Veniturile din care se reține în prealabil impozit, art.90 CF", true),
        ("32", "PL s)", "Venituri scutite de la reținerea prealabilă a impozitului pe venit, art.90 CF", false),
        ("41", "FOL", "Venituri din transmiterea în posesie / folosință a proprietății (fără terenuri agricole), art.901 alin.(3) CF", true),
        ("42", "DIV a)", "Dividende, art.901 alin.(31) CF", true),
        ("43", "RCS a)", "Suma retrasă din capitalul social (majorări din 2010–2011), art.901 alin.(31) CF", true),
        ("44", "ROY", "Royalty achitate în folosul persoanelor fizice, art.901 alin.(31) CF", true),
        ("45", "NOR", "Câștiguri de la jocurile de noroc, loterii și pariuri sportive, art.901 alin.(33) CF", true),
        ("46", "PUB", "Câștiguri de la campaniile promoționale, art.901 alin.(33) CF", true),
        ("47", "LIV", "Plăți pentru livrarea producției din fitotehnie, horticultură, zootehnie (persoane fizice), art.901 alin.(35) CF", true),
        ("48", "CSM", "Plăți pentru mărfurile desfăcute prin comerțul de consignație (persoane fizice), art.901 alin.(36) CF", true),
        ("49", "DON pf)", "Donații în mijloace bănești în folosul persoanelor fizice, art.901 alin.(31) CF", true),
        ("491", "AGRAC", "Plăți către persoanele fizice care livrează produse agricole din horticultură și fitotehnie, art.6918 alin.(2) CF", true),
        ("51", "ROY b)", "Nerezidenți (art.91 CF): royalty", true),
        ("52", "DOB b)", "Nerezidenți (art.91 CF): dobânzi", true),
        ("53", "CC", "Nerezidenți (art.91 CF): creșterea de capital", true),
        ("54", "DIV b)", "Nerezidenți (art.91 CF): dividendele", true),
        ("55", "RCS b)", "Nerezidenți (art.91 CF): suma retrasă din capitalul social (majorări din 2010–2011)", true),
        ("56", "PLT", "Nerezidenți (art.91 CF): alte plăți aferente veniturilor de la art.71", true),
    ];

    /// <summary>Codurile ale căror impozite se scad din codul 61 în suma de control (formularul oficial).</summary>
    public static readonly string[] ControlRows = ["41", "42", "43", "44", "45", "46", "47", "48", "49", "491"];

    public static readonly BoxDef[] Boxes =
    [
        .. Rows.SelectMany(r => r.Tax
            ? new BoxDef[]
            {
                new($"{r.Row}.4", $"Tabelul 1, cod {r.Row} ({r.Source}) — {r.Name}: venitul îndreptat spre achitare (col.4)", BoxKind.Manual),
                new($"{r.Row}.5", $"Tabelul 1, cod {r.Row} ({r.Source}) — impozitul pe venit reținut (col.5)", BoxKind.Manual),
            }
            : [new($"{r.Row}.4", $"Tabelul 1, cod {r.Row} ({r.Source}) — {r.Name}: venitul (col.4; col.5 nu se completează)", BoxKind.Manual)]),
    ];

    public static string Total(int col) =>
        string.Join("+", new[] { "11" }.Concat(Rows.Where(r => col == 4 || r.Tax).Select(r => r.Row)).Select(r => $"{r}.{col}"));

    public static readonly string Control = "61.5-" + string.Join("-", ControlRows.Select(r => $"{r}.5"));

    /// <summary>Tabelul nr.1.1 (art.87 alin.(11) CF): prorata = col.4 / col.3, rotunjită la două zecimale; col.7 = col.5 × col.6.</summary>
    public static readonly BoxDef[] Dividends =
    [
        .. new[] { "2023", "2024", "2025" }.SelectMany(y => new BoxDef[]
        {
            new($"T1.1.{y}.3", $"Profit obținut în {y}: col.3 suma profitului până la impozitare (situațiile financiare ale perioadei în care s-au achitat dividendele)", BoxKind.Manual, Section: Section11),
            new($"T1.1.{y}.4", $"{y}: col.4 suma dividendelor achitate, inclusiv sub formă de acțiuni sau cote-părți", BoxKind.Manual, Section: Section11),
            new($"T1.1.{y}.5", $"{y}: col.5 prorata (col.4 / col.3, două zecimale)", BoxKind.Formula, $"T1.1.{y}.4/T1.1.{y}.3", Section: Section11),
            new($"T1.1.{y}.6", $"{y}: col.6 impozitul pe venit calculat aferent perioadei (rândul 170 din VEN12)", BoxKind.Manual, Section: Section11),
            new($"T1.1.{y}.7", $"{y}: col.7 impozitul pasibil reflectării în fișa personală (col.5 × col.6)", BoxKind.Formula, $"T1.1.{y}.5*T1.1.{y}.6", Section: Section11),
        }),
    ];
}
