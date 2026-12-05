namespace CE.Platform.Tax;

/// <summary>
/// Anexele VEN12 cu rânduri fixe, după formularul-tip (Ordinul MF nr.99/2023, publicat pe sfs.md) și modul de completare
/// (Ordinul MF nr.153/2017, pct.32–1023 și 119–128), citite la 03.12.2026 (D-079):
/// 1D (ajustarea veniturilor) cu 1.1D (donarea activelor), 2D (ajustarea cheltuielilor) cu 2.1D (cheltuielile de reprezentanță)
/// și 7D (impozitul achitat în străinătate, coloana „Total”).
/// Codurile boxelor: „anexa.rând.coloană” (ex. „1D.0206.2”). Coloana 4 a anexelor 1D / 2D = coloana 3 − coloana 2.
/// Unde formularul tipărește „0” în coloana 3, coloana 3 nu se completează (este 0); unde tipărește „X” în coloana 2, coloana 2 lipsește.
/// Rândurile 0202, 0203 (pct.33, 34) și 0208 (pct.40, anexa 1.2D din 2020) nu se completează și nu sunt incluse.
/// </summary>
public static class Ven12Annexes
{
    public const string S1D = "Anexa 1D", S11D = "Anexa 1.1D", S2D = "Anexa 2D", S21D = "Anexa 2.1D", S7D = "Anexa 7D", S8D = "Anexa 8D";

    private enum Fiscal { Manual, Zero, None }

    // (cod, denumire, are col.2, col.3)
    private static readonly (string Code, string Name, bool Col2, Fiscal Col3)[] IncomeRows =
    [
        ("0201", "Venitul obținut sub formă de câștiguri de la campaniile promoționale", true, Fiscal.Zero),
        ("02041", "Venitul obținut din înlocuirea proprietății (art.22 CF)", true, Fiscal.Zero),
        ("02042", "Venitul obținut ca rezultat al neînlocuirii sau înlocuirii parțiale a proprietății (art.22 CF)", false, Fiscal.Manual),
        ("0205", "Venitul obținut din modificarea metodei de evidență (art.44 alin.(8) CF)", true, Fiscal.Manual),
        ("0206", "Venitul obținut din vânzarea mijloacelor fixe", true, Fiscal.Manual),
        ("0207", "Venitul obținut din donarea activelor (anexa 1.1D)", false, Fiscal.None),
        ("0209", "Venitul de la stingerea creanțelor decontate anterior pe seama cheltuielilor, nepermise spre deducere", true, Fiscal.Zero),
        ("02010", "Venitul obținut sub formă nemonetară (art.21 alin.(1) CF)", true, Fiscal.Manual),
        ("02011", "Contribuțiile la capitalul unui agent economic (art.55 CF)", true, Fiscal.Zero),
        ("02012", "Mijloacele din fondurile speciale / granturi neimpozabile (art.20 lit.z2) CF)", true, Fiscal.Zero),
        ("02013", "Penalitățile și amenzile anulate calificate drept neimpozabile", true, Fiscal.Zero),
        ("02014", "Veniturile obținute în urma utilizării facilităților fiscale (art.20 lit.z) CF)", true, Fiscal.Zero),
        ("02015", "Venitul din neachitarea datoriei ca urmare a insolvabilității contribuabilului (art.18 lit.j) CF)", true, Fiscal.Zero),
        ("02016", "Venitul din reevaluarea mijloacelor fixe și a altor active (art.20 lit.z9) CF)", true, Fiscal.Zero),
        ("02017", "Venitul din trecerea de la SNC la IFRS (art.44 alin.(9) CF)", true, Fiscal.Zero),
        ("02018", "Venitul obținut sub formă de dividende (art.901 alin.(31) CF)", true, Fiscal.Zero),
        ("02019", "Altele", true, Fiscal.Manual),
    ];

    private static readonly (string Code, string Name, bool Col2, Fiscal Col3)[] ExpenseRows =
    [
        ("0301", "Cheltuieli personale și familiale (art.23 CF)", true, Fiscal.Zero),
        ("0302", "Cheltuieli de delegații (art.24 alin.(3) CF)", true, Fiscal.Manual),
        ("0303", "Cheltuieli de asigurare (art.24 alin.(3) CF)", true, Fiscal.Manual),
        ("0304", "Cheltuieli de reprezentanță (art.24 alin.(3) CF; anexa 2.1D)", true, Fiscal.None),
        ("0305", "Pierderi din tranzacții între persoane interdependente (art.24 alin.(8) CF)", true, Fiscal.Zero),
        ("0306", "Cheltuieli în interesul unui membru al familiei / persoane cu funcție de răspundere, nejustificate (art.24 alin.(7) CF)", true, Fiscal.Zero),
        ("0307", "Cheltuieli până la plată, față de persoana interdependentă cu contabilitate de casă (art.44 alin.(5) CF)", true, Fiscal.Zero),
        ("0308", "Cheltuieli achitate persoanei interdependente cu contabilitate de casă (art.44 alin.(5) CF)", true, Fiscal.Zero),
        ("0309", "Cheltuieli legate de obținerea venitului scutit de impozitare (art.24 alin.(9) CF)", true, Fiscal.Zero),
        ("03010", "Cheltuieli legate de dobânzile plătite sau calculate (art.25 alin.(2) CF)", true, Fiscal.Manual),
        ("03011", "Cheltuieli pentru reparația proprietății", true, Fiscal.Manual),
        ("03012", "Suma amortizării mijloacelor fixe (art.261 CF)", true, Fiscal.Manual),
        ("03013", "Cheltuieli legate de investigații și cercetări științifice", true, Fiscal.Manual),
        ("03014", "Cheltuieli aferente formării provizioanelor (art.31 alin.(2) CF)", true, Fiscal.Zero),
        ("03015", "Deducerea datoriilor compromise (art.31 alin.(1) CF)", true, Fiscal.Manual),
        ("03016", "Alte cheltuieli deduse din contul provizioanelor formate (art.31 alin.(2) CF)", true, Fiscal.Zero),
        ("03017", "Defalcări de reduceri pentru pierderi la active, angajamente condiționale (art.31 alin.(3) CF; instituțiile financiare)", true, Fiscal.Manual),
        ("03018", "Cheltuieli legate de formarea rezervelor în domeniul asigurărilor (art.50 alin.(3) CF)", true, Fiscal.Manual),
        ("03019", "Penalități, amenzi și alte sancțiuni (art.30 alin.(1) CF)", true, Fiscal.Zero),
        ("03020", "Pierderi din vânzarea mijloacelor fixe, inclusiv donația", true, Fiscal.Manual),
        ("03021", "Pierderi din alte ieșiri ale mijloacelor fixe decât cele din rândul 03020", true, Fiscal.Zero),
        ("03022", "Amortizarea proprietății nemateriale (art.28 CF)", true, Fiscal.Manual),
        ("03023", "Cheltuieli legate de extracția resurselor naturale irecuperabile (art.29 CF)", true, Fiscal.Manual),
        ("03024", "Cheltuieli de investiții (art.36 alin.(4) lit.b) CF)", true, Fiscal.Manual),
        ("03025", "Contribuții bănești în scopuri filantropice și de sponsorizare (art.36 alin.(1) CF)", true, Fiscal.Zero),
        ("03026", "Cheltuieli neconfirmate documentar (art.24 alin.(10) CF)", true, Fiscal.Zero),
        ("03027", "Cheltuieli viitoare pentru recultivarea terenurilor (art.29 alin.(4) CF)", true, Fiscal.Manual),
        ("03028", "Cheltuieli viitoare privind recuperarea pierderilor producției agricole (art.29 alin.(5) CF)", true, Fiscal.Manual),
        ("03029", "Plăți în favoarea salariaților nepermise spre deducere", true, Fiscal.Zero),
        ("03030", "Cheltuieli aferente titularilor patentelor / activităților independente (art.24 alin.(11) CF)", true, Fiscal.Zero),
        ("03031", "Pierderi din reziduuri, deșeuri și perisabilități naturale (art.24 alin.(13) CF)", true, Fiscal.Manual),
        ("03032", "Pierderi din evaluarea stocurilor la valoarea realizabilă netă", true, Fiscal.Zero),
        ("03033", "Pierderi din evaluarea investițiilor pe termen scurt la valoarea de piață", true, Fiscal.Zero),
        ("03034", "Cheltuieli de reparație a mijloacelor fixe în locațiune, arendă, leasing operațional, concesiune (art.261 alin.(11) CF)", true, Fiscal.Manual),
        ("03035", "Sumele plătite la procurarea proprietății supuse amortizării (art.24 alin.(6) CF)", true, Fiscal.Zero),
        ("03036", "Cheltuieli aferente formării provizioanelor și primelor de asigurare (art.24 alin.(16) CF)", true, Fiscal.Manual),
        ("03037", "Contribuții filantropice și de sponsorizare în formă nemonetară (art.36 alin.(1) CF)", true, Fiscal.Manual),
        ("03038", "Contribuții bănești efectuate sub formă de donație", true, Fiscal.Zero),
        ("03039", "Eliminări supranormative de poluanți și folosirea supralimită a resurselor naturale (art.24 alin.(12) CF)", true, Fiscal.Zero),
        ("03040", "Taxe de aderare și cotizații de membru la patronate, asociații (art.24 alin.(15) CF)", true, Fiscal.Manual),
        ("03041", "Cheltuieli din reevaluarea și deprecierea mijloacelor fixe și a altor active (art.24 alin.(18) CF)", true, Fiscal.Zero),
        ("03042", "Cheltuieli pentru formarea provizioanelor (art.31 alin.(4) CF)", true, Fiscal.Manual),
        ("03043", "Cheltuieli pentru formarea provizioanelor (art.31 alin.(6) CF)", true, Fiscal.Manual),
        ("03044", "Cheltuieli din trecerea de la SNC la IFRS (art.44 alin.(9) CF)", true, Fiscal.Zero),
        ("03045", "Alte cheltuieli din trecerea de la SNC la IFRS permise la deducere", true, Fiscal.Manual),
        ("03046", "Alte cheltuieli ce nu țin de activitatea de întreprinzător", true, Fiscal.Manual),
    ];

    private static IEnumerable<BoxDef> Table(string section, string prefix, (string Code, string Name, bool Col2, Fiscal Col3)[] rows,
        Func<string, (string? Col2, string? Col3)> linked)
    {
        foreach (var (code, name, col2, col3) in rows)
        {
            var b = $"{prefix}.{code}";
            var link = linked(code);
            if (col2)
            {
                yield return link.Col2 is { } f2
                    ? new BoxDef(b + ".2", $"{code} {name} — col.2 constatat în contabilitatea financiară", BoxKind.Formula, f2, Section: section)
                    : new BoxDef(b + ".2", $"{code} {name} — col.2 constatat în contabilitatea financiară", BoxKind.Manual, Section: section);
            }
            if (col3 == Fiscal.Manual)
                yield return new BoxDef(b + ".3", $"{code} — col.3 în scopuri fiscale", BoxKind.Manual, Section: section);
            else if (col3 == Fiscal.None && link.Col3 is { } f3)
                yield return new BoxDef(b + ".3", $"{code}{(col2 ? "" : " " + name)} — col.3 în scopuri fiscale", BoxKind.Formula, f3, Section: section);
            var hasCol3 = col3 == Fiscal.Manual || link.Col3 is not null;
            var diff = (hasCol3, col2) switch
            {
                (true, true) => $"{b}.3-{b}.2",
                (true, false) => $"{b}.3",
                (false, true) => $"#0-{b}.2",
                _ => "#0",
            };
            yield return new BoxDef(b + ".4", $"{code} — col.4 diferența (col.3 − col.2)", BoxKind.Formula, diff,
                col3 == Fiscal.Zero ? "col.3 este „0” în formularul oficial" : null, section);
        }
    }

    /// <summary>Anexa 1.1D și anexa 1D (ordinea de calcul: 1.1D înaintea rândului 0207 din 1D).</summary>
    public static readonly BoxDef[] Income =
    [
        .. new[] { ("02071", "inclusiv mărfuri"), ("02072", "mijloace fixe"), ("02073", "alte active") }.SelectMany(r => new BoxDef[]
        {
            new($"1.1D.{r.Item1}.2", $"{r.Item1} Active donate — {r.Item2}: col.2 valoarea neamortizată / contabilă", BoxKind.Manual, Section: S11D),
            new($"1.1D.{r.Item1}.3", $"{r.Item1} — col.3 valoarea de piață la momentul donării", BoxKind.Manual, Section: S11D),
            new($"1.1D.{r.Item1}.4", $"{r.Item1} — col.4 maximul dintre col.2 și col.3", BoxKind.Formula, $"max(1.1D.{r.Item1}.2,1.1D.{r.Item1}.3)", Section: S11D),
        }),
        new("1.1D.0207.2", "0207 Active — TOTAL: col.2", BoxKind.Formula, "1.1D.02071.2+1.1D.02072.2+1.1D.02073.2", Section: S11D),
        new("1.1D.0207.3", "0207 Active — TOTAL: col.3", BoxKind.Formula, "1.1D.02071.3+1.1D.02072.3+1.1D.02073.3", Section: S11D),
        new("1.1D.0207.4", "0207 Active — TOTAL: col.4 (se indică în anexa 1D, rândul 0207, col.3)", BoxKind.Formula,
            "1.1D.02071.4+1.1D.02072.4+1.1D.02073.4", Section: S11D),
        .. Table(S1D, "1D", IncomeRows, code => code == "0207" ? (null, "1.1D.0207.4") : (null, null)),
    ];

    public static readonly string IncomeTotal = string.Join("+", IncomeRows.Select(r => $"1D.{r.Code}.4"));

    /// <summary>Anexa 2.1D și anexa 2D (rândul 0304 din 2D se ia din 2.1D).</summary>
    public static readonly BoxDef[] Expenses =
    [
        new("2.1D.03041.2", "03041 Venitul conform contabilității financiare (suma clasei „Venituri”) — col.2", BoxKind.Formula, "0101", Section: S21D),
        new("2.1D.03042.2", "03042 Suma ajustărilor veniturilor (rândul 020 din declarație) — col.2", BoxKind.Formula, "020", Section: S21D),
        new("2.1D.03043.2", "03043 Suma venitului brut (03041 + 03042) — col.2", BoxKind.Formula, "2.1D.03041.2+2.1D.03042.2", Section: S21D),
        new("2.1D.03043.3", "03043 — col.3 suma-limită a cheltuielilor de reprezentanță, %", BoxKind.Formula, "#0.75",
            "0,75% — tipărit în formularul oficial (pct.53 din HG nr.693/2018, pct.102¹ al modului de completare)", S21D),
        new("2.1D.03043.4", "03043 — col.4 cheltuielile de reprezentanță permise în limita normei (col.2 × col.3)", BoxKind.Formula,
            "2.1D.03043.2*2.1D.03043.3/#100", Section: S21D),
        new("2.1D.03045.4", "03045 Suma cheltuielilor efective de reprezentanță (contabilitatea financiară) — col.4", BoxKind.Manual, Section: S21D),
        new("2.1D.03046.4", "03046 Cheltuieli de reprezentanță permise spre deducere (03045, dar nu mai mult decât 03043) — col.4", BoxKind.Formula,
            "min(2.1D.03045.4,2.1D.03043.4)", Section: S21D),
        .. Table(S2D, "2D", ExpenseRows, code => code == "0304" ? ("2.1D.03045.4", "2.1D.03046.4") : (null, null)),
    ];

    public static readonly string ExpensesTotal = string.Join("+", ExpenseRows.Select(r => $"2D.{r.Code}.4"));

    /// <summary>Anexa 7D, coloana „Total” (pct.119–128). Codul țării (rândul 16011) nu este o sumă și nu se păstrează în boxe.</summary>
    public static readonly BoxDef[] Foreign =
    [
        new("7D.16012", "16012 Suma venitului obținut în străinătate", BoxKind.Manual, Section: S7D),
        new("7D.16013", "16013 Cheltuielile legate de obținerea venitului în străinătate", BoxKind.Manual, Section: S7D),
        new("7D.16014", "16014 Venitul impozabil aferent activității în străinătate (16012 − 16013)", BoxKind.Formula, "7D.16012-7D.16013", Section: S7D),
        new("7D.16015", "16015 Suma venitului impozabil (rândul 090 din declarație)", BoxKind.Formula, "090", Section: S7D),
        new("7D.16016", "16016 Cota venitului din străinătate în venitul impozabil, % (16014 : 16015 × 100)", BoxKind.Formula, "7D.16014*#100/7D.16015", Section: S7D),
        new("7D.16017", "16017 Suma impozitului pe venit (rândul 150 din declarație)", BoxKind.Formula, "150", Section: S7D),
        new("7D.16018", "16018 Suma impozitului pe venit achitat în străinătate", BoxKind.Manual, Section: S7D),
        new("7D.16019", "16019 Impozitul calculat conform cotelor din Codul fiscal (16016 × 16017 : 100)", BoxKind.Formula, "7D.16016*7D.16017/#100", Section: S7D),
        new("7D.16020", "16020 Impozitul de trecut în cont (minimul dintre 16018 și 16019; se reflectă în rândul 1601)", BoxKind.Formula,
            "min(7D.16018,7D.16019)", Section: S7D),
    ];

    /// <summary>
    /// Anexa 8D — impozitul pe venit de achitat în rate în anul următor (pct.129; art.84 CF), la termenele tipărite în formular:
    /// rândul 1 — după suma prognozată pentru anul fiscal; rândul 2 — după suma care urma să fie achitată în anul precedent.
    /// Sumele se introduc de contabil (programul nu prognozează).
    /// </summary>
    public static readonly BoxDef[] Installments =
    [
        .. new[] { ("1", "după suma prognozată a impozitului pentru anul fiscal"), ("2", "după suma impozitului care urma să fie achitat în anul precedent") }
            .SelectMany(m => new[] { "25.03", "25.06", "25.09", "25.12" }.Select(t =>
                new BoxDef($"8D.{m.Item1}.{t.Replace(".", "")}", $"Metoda {m.Item1} ({m.Item2}) — termenul {t}", BoxKind.Manual,
                    Hint: "art.84 din Codul fiscal", Section: S8D))),
    ];
}
