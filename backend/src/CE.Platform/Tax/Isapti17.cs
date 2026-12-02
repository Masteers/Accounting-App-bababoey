namespace CE.Platform.Tax;

/// <summary>
/// Forma ISAPTI17 — Nota de informare privind plățile salariale efectuate de către rezidentul parcului pentru tehnologia informației
/// în folosul angajaților (anexa nr.3 la Ordinul MF nr.135 din 06.11.2017; modul de completare — anexa nr.4; formularul publicat de SFS
/// la 22.12.2022, citit la 02.12.2026). Formularul are doar 5 coloane, rândul „Total” (col.4) și suma de control (D-078).
/// </summary>
public static class Isapti17
{
    public const string Annex = "ISAPTI17 — înscrieri";

    // coloanele formularului (col.1–5); fără virgule și paranteze în nume (se folosesc drept chei)
    public const string Nr = "1 Nr. crt.", FiscalCode = "2 Codul fiscal al angajatului", Name = "3 Numele și prenumele angajatului",
        Income = "4 Suma venitului din plățile salariale", Months = "5 Nr. de luni de activitate în parc";

    public static readonly string[] Columns = [Nr, FiscalCode, Name, Income, Months];

    /// <summary>Verificările unui rând după modul de completare (pct.9–12). Întoarce (blocant, text).</summary>
    public static IEnumerable<(bool Blocking, string Text)> Check(IReadOnlyDictionary<string, string> r)
    {
        var who = $"Rândul {r.GetValueOrDefault(Nr)} ({r.GetValueOrDefault(Name)})";
        if (r.GetValueOrDefault(FiscalCode)?.Trim() is not { Length: 13 } fc || !fc.All(char.IsDigit))
            yield return (true, $"{who}: lipsește codul fiscal (IDNP) al angajatului (col.2) — fișa angajatului.");
        if (!int.TryParse(r.GetValueOrDefault(Months), out var m) || m is < 1 or > 12)
            yield return (true, $"{who}: numărul de luni de activitate în parc (col.5) trebuie să fie între 1 și 12.");
        if (!decimal.TryParse(r.GetValueOrDefault(Income), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v) || v < 0)
            yield return (true, $"{who}: suma venitului din plățile salariale (col.4) nu este validă.");
    }
}
