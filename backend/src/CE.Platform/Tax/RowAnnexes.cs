using System.Globalization;

namespace CE.Platform.Tax;

/// <summary>
/// O anexă cu număr variabil de rânduri, completată de utilizator în program (ex. VEN12 4D, 6D, 10D — D-081).
/// Rândurile se păstrează în jsonb (<c>annexes</c>), iar totalurile se trec în boxele formularului principal.
/// </summary>
/// <param name="Columns">Coloanele oficiale, în ordine (fără virgule și paranteze — sunt chei).</param>
/// <param name="Inputs">Coloanele introduse de utilizator; celelalte se calculează.</param>
/// <param name="Numeric">Coloanele cu sume / procente.</param>
public sealed record RowAnnexDef(string Form, string Name, string Tab, string[] Columns, string[] Inputs, string[] Numeric, string Note)
{
    public bool IsNumeric(string col) => Numeric.Contains(col);
}

public static class RowAnnexes
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ VEN12 (formularul-tip MF nr.99/2023; modul de completare pct.116–118, 137–140)

    /// <summary>Cota generală a impozitului pe venit folosită la coloana 4 din 4D: „(12%)” — pct.116⁴ al modului de completare.</summary>
    public const decimal Ven12GeneralRate = 12m;

    public const string Ven12_4D = "Anexa 4D — venitul scutit de impozit", Ven12_6D = "Anexa 6D — facilitățile acordate din impozit",
        Ven12_10D = "Anexa 10D — impozitul repartizat pe subdiviziuni";

    public const string C4Code = "1 Codul facilității fiscale", C4Law = "2 Numărul și data legii care prevede facilitatea",
        C4Income = "3 Suma venitului scutit de impozit", C4Benefit = "4 Suma facilității fiscale sub formă de scutire = col.3 × 12%";

    public const string C6Code = "1 Codul facilității fiscale", C6Law = "2 Numărul și data legii care prevede facilitatea",
        C6Tax = "3 Suma impozitului de la care se determină facilitatea", C6Pct = "4 % facilității fiscale acordate din impozit",
        C6Benefit = "5 Suma impozitului nesupusă achitării = col.3 × col.4";

    public const string C10Nr = "1 Nr. d/o", C10Sub = "2 Codul subdiviziunii", C10Cuatm = "3 Codul localității",
        C10Tax = "4 Suma impozitului pe venit pasibil reflectării în contul curent";

    public static readonly RowAnnexDef[] All =
    [
        new("VEN12", Ven12_4D, "Anexa 4D", [C4Code, C4Law, C4Income, C4Benefit], [C4Code, C4Law, C4Income], [C4Income, C4Benefit],
            "Nota la rândul 0902. Codul facilității — din Nomenclatorul codurilor aferent facilităților fiscale la impozitul pe venit (Ordinul IFPS nr.1080/2012). " +
            "Totalul col.3 → rândul 0902 (nu mai mult decât rândul 0901); totalul col.4 → rândul 140 (informativ)."),
        new("VEN12", Ven12_6D, "Anexa 6D", [C6Code, C6Law, C6Tax, C6Pct, C6Benefit], [C6Code, C6Law, C6Tax, C6Pct], [C6Tax, C6Pct, C6Benefit],
            "Nota la rândul 130. Col.4 = 100% minus procentul care se percepe la buget conform legii (pct.118⁴). Totalul col.5 → rândul 130."),
        new("VEN12", Ven12_10D, "Anexa 10D", [C10Nr, C10Sub, C10Cuatm, C10Tax], [C10Sub, C10Cuatm, C10Tax], [C10Tax],
            "Se completează de contribuabilii cu filiale / subdiviziuni în afara unității administrativ-teritoriale a sediului central și doar când rândul 170 este completat; " +
            "totalul col.4 trebuie să coincidă cu rândul 170 (pct.137–140)."),
    ];

    public static IEnumerable<RowAnnexDef> For(string form) => All.Where(a => a.Form == form);

    public static RowAnnexDef? Get(string form, string name) => All.FirstOrDefault(a => a.Form == form && a.Name == name);

    public static decimal Num(IReadOnlyDictionary<string, string> r, string col) =>
        decimal.TryParse(r.GetValueOrDefault(col), NumberStyles.Number, Inv, out var v) ? v : 0m;

    private static string Fmt(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero).ToString("0.00", Inv);

    /// <summary>
    /// Verifică rândurile introduse (coloane cunoscute, sume numerice) și calculează coloanele derivate și numerotarea.
    /// Rândurile complet goale se elimină. Erorile se întorc, nu se aruncă.
    /// </summary>
    public static (List<Dictionary<string, string>> Rows, List<string> Errors) Normalize(RowAnnexDef a, IEnumerable<IReadOnlyDictionary<string, string>> input)
    {
        var rows = new List<Dictionary<string, string>>();
        var errors = new List<string>();
        foreach (var src in input)
        {
            var unknown = src.Keys.Where(k => !k.StartsWith('@') && !a.Columns.Contains(k)).ToList();
            if (unknown.Count > 0) { errors.Add($"{a.Tab}: coloane necunoscute — {string.Join(", ", unknown)}."); continue; }
            if (a.Inputs.All(c => string.IsNullOrWhiteSpace(src.GetValueOrDefault(c)))) continue;
            var r = new Dictionary<string, string>();
            foreach (var c in a.Inputs)
            {
                var v = src.GetValueOrDefault(c)?.Trim() ?? "";
                if (a.IsNumeric(c))
                {
                    if (v.Length == 0) v = "0";
                    if (!decimal.TryParse(v, NumberStyles.Number, Inv, out var d)) { errors.Add($"{a.Tab}, rândul {rows.Count + 1}: „{c}” nu este un număr ({v})."); d = 0; }
                    else if (d < 0) errors.Add($"{a.Tab}, rândul {rows.Count + 1}: „{c}” nu poate fi negativă.");
                    v = Fmt(d);
                }
                r[c] = v;
            }
            rows.Add(r);
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            switch (a.Name)
            {
                case Ven12_4D: r[C4Benefit] = Fmt(Num(r, C4Income) * Ven12GeneralRate / 100m); break;
                case Ven12_6D: r[C6Benefit] = Fmt(Num(r, C6Tax) * Num(r, C6Pct) / 100m); break;
                case Ven12_10D: r[C10Nr] = (i + 1).ToString(Inv); break;
            }
        }
        return (rows, errors);
    }

    public static decimal Total(IReadOnlyList<Dictionary<string, string>>? rows, string col) => rows?.Sum(r => Num(r, col)) ?? 0m;

    /// <summary>Totalurile anexelor trec în boxele calculate ale formularului principal (înainte de evaluarea formulelor).</summary>
    public static void ApplyTotals(string form, Dictionary<string, BoxValue> boxes, IReadOnlyDictionary<string, List<Dictionary<string, string>>> annexes)
    {
        if (form != "VEN12") return;
        void Set(string code, decimal v, string src) => boxes[code] = new BoxValue { Code = code, Value = decimal.Round(v, 2, MidpointRounding.AwayFromZero), Source = src };
        var a4 = annexes.GetValueOrDefault(Ven12_4D);
        var a6 = annexes.GetValueOrDefault(Ven12_6D);
        Set("0902", Total(a4, C4Income), $"anexa 4D, totalul col.3 ({a4?.Count ?? 0} rânduri)");
        Set("140", Total(a4, C4Benefit), $"anexa 4D, totalul col.4 ({a4?.Count ?? 0} rânduri)");
        Set("130", Total(a6, C6Benefit), $"anexa 6D, totalul col.5 ({a6?.Count ?? 0} rânduri)");
    }

    /// <summary>Verificările anexelor cu rânduri (blocant, text), după modul de completare.</summary>
    public static IEnumerable<(bool Blocking, string Text)> Check(string form, Func<string, decimal> box,
        IReadOnlyDictionary<string, List<Dictionary<string, string>>> annexes)
    {
        if (form != "VEN12") yield break;
        var a4 = annexes.GetValueOrDefault(Ven12_4D) ?? [];
        for (var i = 0; i < a4.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(a4[i].GetValueOrDefault(C4Code)))
                yield return (true, $"Anexa 4D, rândul {i + 1}: lipsește codul facilității fiscale (col.1, Nomenclatorul IFPS nr.1080/2012).");
            if (string.IsNullOrWhiteSpace(a4[i].GetValueOrDefault(C4Law)))
                yield return (true, $"Anexa 4D, rândul {i + 1}: lipsește numărul și data legii care prevede facilitatea (col.2).");
        }
        if (box("0902") > Math.Max(box("0901"), 0))
            yield return (true, $"Anexa 4D: venitul scutit ({box("0902"):N2}, rândul 0902) depășește venitul impozabil până la aplicarea facilităților (rândul 0901 = {box("0901"):N2}).");

        var a6 = annexes.GetValueOrDefault(Ven12_6D) ?? [];
        for (var i = 0; i < a6.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(a6[i].GetValueOrDefault(C6Code)))
                yield return (true, $"Anexa 6D, rândul {i + 1}: lipsește codul facilității fiscale (col.1, Nomenclatorul IFPS nr.1080/2012).");
            if (string.IsNullOrWhiteSpace(a6[i].GetValueOrDefault(C6Law)))
                yield return (true, $"Anexa 6D, rândul {i + 1}: lipsește numărul și data legii care prevede facilitatea (col.2).");
            if (Num(a6[i], C6Pct) is <= 0 or > 100)
                yield return (true, $"Anexa 6D, rândul {i + 1}: procentul facilității (col.4) trebuie să fie între 0 și 100.");
        }
        if (box("130") > 0 && box("130") > box("120"))
            yield return (true, $"Anexa 6D: facilitățile din impozit ({box("130"):N2}, rândul 130) depășesc impozitul calculat (rândul 120 = {box("120"):N2}).");

        var a10 = annexes.GetValueOrDefault(Ven12_10D) ?? [];
        if (a10.Count > 0)
        {
            for (var i = 0; i < a10.Count; i++)
                if (string.IsNullOrWhiteSpace(a10[i].GetValueOrDefault(C10Sub)) || string.IsNullOrWhiteSpace(a10[i].GetValueOrDefault(C10Cuatm)))
                    yield return (true, $"Anexa 10D, rândul {i + 1}: lipsește codul subdiviziunii (col.2) sau codul localității (col.3).");
            var total = Total(a10, C10Tax);
            if (box("170") <= 0)
                yield return (false, "Anexa 10D se completează doar când rândul 170 este completat (pct.139–140); rândul 170 este zero.");
            else if (total != box("170"))
                yield return (true, $"Anexa 10D: totalul col.4 ({total:N2}) nu coincide cu rândul 170 ({box("170"):N2}) (pct.139).");
        }
    }
}
