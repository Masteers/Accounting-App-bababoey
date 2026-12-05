namespace CE.Platform.Companies;

/// <summary>
/// Codurile fiscale din Republica Moldova: IDNO (persoane juridice și întreprinzători, 13 cifre) și IDNP (persoane fizice, 13 cifre).
/// Cifra a 13-a este cifra de control: suma primelor 12 cifre înmulțite cu ponderile 7, 3, 1 (repetate), modulo 10.
/// Verificarea locală confirmă doar forma codului; existența lui în Registrul de stat nu se poate confirma fără o sursă oficială,
/// deci codul rămâne „neverificat extern”.
/// </summary>
public static class FiscalCodes
{
    /// <summary>Formele juridice care au obligatoriu IDNO (înregistrare la Agenția Servicii Publice).</summary>
    public static readonly string[] LegalEntityForms = ["SRL", "SA", "ÎI", "II", "GȚ", "ÎS", "SNC", "SC", "Cooperativă", "AO"];

    public static bool RequiresIdno(string? legalForm) => legalForm is not null && LegalEntityForms.Contains(legalForm.Trim());

    public static bool IsThirteenDigits(string? code) => code is { Length: 13 } && code.All(char.IsAsciiDigit);

    /// <summary>Cifra de control (ponderi 7, 3, 1).</summary>
    public static bool HasValidCheckDigit(string? code)
    {
        if (!IsThirteenDigits(code)) return false;
        int[] w = [7, 3, 1];
        var sum = 0;
        for (var i = 0; i < 12; i++) sum += (code![i] - '0') * w[i % 3];
        return sum % 10 == code![12] - '0';
    }

    /// <summary>Avertismentul pentru un cod de 13 cifre cu cifra de control greșită (null dacă e în regulă).</summary>
    public static string? CheckDigitWarning(string? code) =>
        IsThirteenDigits(code) && !HasValidCheckDigit(code)
            ? $"Cifra de control a codului fiscal {code} nu corespunde (ponderile 7-3-1). Verificați codul în certificatul de înregistrare."
            : null;
}
