namespace CE.Platform.Tax;

/// <summary>
/// Forma IALS21 — Nota de informare privind salariul și alte plăți efectuate de angajator în folosul angajaților, precum și plățile
/// achitate rezidenților din alte surse de venit decât salariul și impozitul pe venit reținut din aceste plăți
/// (anexa nr.1 la Ordinul MF nr.95 din 30.07.2020, modificat prin Ordinele MF nr.119/2021 și nr.103/2024; modul de completare — anexa nr.2;
/// clasificatorul codurilor țărilor — anexa nr.3). D-076.
/// </summary>
public static class Ials21
{
    public const string Annex = "IALS21 — înscrieri";
    public const string DependentsAnnex = "Anexă — persoanele întreținute";

    // coloanele formularului (col.1–16); fără virgule și paranteze în nume (se folosesc drept chei)
    public const string Nr = "1 Nr. crt.", FiscalCode = "2 Codul fiscal", Name = "3 Numele și prenumele", SpouseCode = "4 C/f soț sau soție",
        Source = "5 Codul sursei", Income = "6 Venitul spre achitare", Country = "7 Țara", P = "8 P", M = "9 M", Sm = "10 Sm", N = "11 N", H = "12 H",
        Exemptions = "13 Total scutiri", Cnam = "14 Prime CNAM reținute", Cnas = "15 Contribuții CNAS individuale", Tax = "16 Impozit reținut";

    public static readonly string[] Columns = [Nr, FiscalCode, Name, SpouseCode, Source, Income, Country, P, M, Sm, N, H, Exemptions, Cnam, Cnas, Tax];

    // anexa „Informația privind persoanele întreținute” (col.1–4)
    public const string DNr = "1 Nr. crt.", DEmployee = "2 C/f angajat", DN = "3 C/f persoană întreținută N", DH = "4 C/f persoană întreținută H";

    /// <summary>Anexa nr.3 — Clasificatorul codurilor țărilor lumii (ISO 3166-1 alpha-3), așa cum este publicat de SFS (250 de coduri).</summary>
    public static readonly HashSet<string> CountryCodes =
    [
        "AFG", "ALA", "ALB", "DZA", "ASM", "AND", "AGO", "AIA", "ATA", "ATG", "ARG", "ARM", "ABW", "AUS", "AUT", "AZE", "BHS", "BHR", "BGD", "BRB",
        "BLR", "BEL", "BLZ", "BEN", "BMU", "BTN", "BOL", "BES", "BIH", "BWA", "BVT", "BRA", "IOT", "BRN", "BGR", "BFA", "BDI", "KHM", "CMR", "CAN",
        "CUW", "CPV", "CYM", "CAF", "TCD", "CHL", "CHN", "CXR", "CCK", "COL", "COM", "COG", "COD", "COK", "CRI", "CIV", "HRV", "CUB", "CYP", "CZE",
        "DNK", "DJI", "DMA", "DOM", "ECU", "EGY", "SLV", "GNQ", "ERI", "EST", "ETH", "FLK", "FRO", "FJI", "FIN", "FRA", "GUF", "PYF", "ATF", "GAB",
        "GMB", "GEO", "DEU", "GHA", "GIB", "GRC", "GRL", "GRD", "GLP", "GUM", "GTM", "GGY", "GIN", "GNB", "GUY", "HTI", "HMD", "VAT", "HND", "HKG",
        "HUN", "ISL", "IND", "IDN", "IRN", "IRQ", "IRL", "IMN", "ISR", "ITA", "JAM", "JPN", "JEY", "JOR", "KAZ", "KEN", "KIR", "PRK", "KOR", "KWT",
        "KGZ", "LAO", "LVA", "LBN", "LSO", "LBR", "LBL", "LBY", "LIE", "LTU", "LUX", "MAC", "MKD", "MDG", "MWI", "MYS", "MDV", "MLI", "MLT", "MHL",
        "MTQ", "MRT", "MUS", "MYT", "MEX", "FSM", "MDA", "MCO", "MNG", "MNE", "MSR", "MAR", "MOZ", "MMR", "NAM", "NRU", "NPL", "NLD", "NCL", "NZL",
        "NIC", "NER", "NGA", "NIU", "NFK", "MNP", "NOR", "OMN", "PAK", "PLW", "PSE", "PAN", "PNG", "PRY", "PER", "PHL", "PCN", "POL", "PRT", "PRI",
        "QAT", "REU", "ROU", "RUS", "RWA", "BLM", "SHN", "KNA", "LCA", "MAF", "SPM", "VCT", "WSM", "SMR", "STP", "SAU", "SEN", "SRB", "SYC", "SLE",
        "SGP", "SXM", "SVK", "SVN", "SLB", "SOM", "ZAF", "SGS", "ESP", "LKA", "SDN", "SSD", "SUR", "SJM", "SWZ", "SWE", "CHE", "SYR", "TWN", "TJK",
        "TZA", "THA", "TLS", "TGO", "TKL", "TON", "TTO", "TUN", "TUR", "TKM", "TCA", "TUV", "UGA", "UKR", "ARE", "GBR", "USA", "UMI", "URY", "UZB",
        "VUT", "VEN", "VNM", "VGB", "VIR", "WLF", "ESH", "YEM", "ZMB", "ZWE",
    ];

    /// <summary>Codurile fiscale (13 cifre) dintr-un text cu separatori.</summary>
    public static IReadOnlyList<string> SplitCodes(string? s) =>
        string.IsNullOrWhiteSpace(s) ? [] : s.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>
    /// Defalcarea scutirii lunare din calculul salariului pe categoriile formularului (P, M, Sm, N), după fișa angajatului și parametrii lunii.
    /// Calculul salariului păstrează doar totalul; dacă defalcarea nu reproduce totalul (fișa s-a schimbat între timp), diferența rămâne pe
    /// prima categorie folosită și se întoarce <c>exact = false</c>.
    /// </summary>
    public static (decimal P, decimal M, decimal Sm, decimal N, bool Exact) Split(decimal total, Documents.EmployeeExemptions e, Documents.PayrollRates r)
    {
        if (total == 0) return (0, 0, 0, 0, true);
        static decimal R(decimal x) => decimal.Round(x / 12, 2, MidpointRounding.AwayFromZero);
        decimal p = e.Personal && !e.Increased ? R(r.PersonalExemptionYear) : 0, m = e.Personal && e.Increased ? R(r.IncreasedExemptionYear) : 0;
        decimal sm = e.Spouse ? R(r.SpouseExemptionYear) : 0, n = e.Dependents * R(r.DependentExemptionYear);
        var diff = total - (p + m + sm + n);
        if (diff == 0) return (p, m, sm, n, true);
        var exact = Math.Abs(diff) <= 0.05m && p + m + sm + n != 0;   // doar rotunjirea: calculul salariului rotunjește totalul anual / 12
        if (m != 0) m += diff; else if (p != 0) p += diff; else if (sm != 0) sm += diff; else if (n != 0) n += diff; else p = total;
        return (p, m, sm, n, exact);
    }
}
