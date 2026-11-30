using CE.Platform.Common;

namespace CE.Platform.Companies;

/// <summary>Firmă (entitate contabilă). Corespunde constantelor de firmă din 1C 7.7 (1SCONST).</summary>
public sealed class Company
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? FullName { get; set; }
    public string? LegalForm { get; set; }
    public string? FiscalCode { get; set; }
    public string? VatCode { get; set; }
    public bool IsVatPayer { get; set; }
    public string? LegalAddress { get; set; }
    public string? PostalAddress { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? TaxInspectorate { get; set; }
    public string FunctionalCurrency { get; set; } = "MDL";
    public bool IsMarkedDeleted { get; set; }
    public int RowVersion { get; set; }

    public bool IsNew => RowVersion == 0;

    public Company Clone() => (Company)MemberwiseClone();

    /// <summary>Normalizează (spații, majuscule pentru valută) și validează.</summary>
    public void Normalize()
    {
        Name = Name.Trim();
        FullName = Clean(FullName);
        LegalForm = Clean(LegalForm);
        FiscalCode = Clean(FiscalCode);
        VatCode = Clean(VatCode);
        LegalAddress = Clean(LegalAddress);
        PostalAddress = Clean(PostalAddress);
        Phone = Clean(Phone);
        Email = Clean(Email);
        TaxInspectorate = Clean(TaxInspectorate);
        FunctionalCurrency = (FunctionalCurrency ?? "").Trim().ToUpperInvariant();
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("Denumirea firmei este obligatorie.");
        if (FiscalCode is not null && !IsDigits(FiscalCode, 13))
            errors.Add("Codul fiscal (IDNO) trebuie să conțină doar cifre, maximum 13.");
        if (VatCode is not null && !IsDigits(VatCode, 13))
            errors.Add("Codul TVA trebuie să conțină doar cifre, maximum 13.");
        if (IsVatPayer && VatCode is null)
            errors.Add("Pentru un plătitor de TVA codul TVA este obligatoriu.");
        if (FunctionalCurrency.Length != 3)
            errors.Add("Moneda funcțională trebuie să fie un cod ISO de 3 litere.");
        if (Email is not null && !Email.Contains('@'))
            errors.Add("Adresa de e-mail nu este validă.");
        return errors;
    }

    public void EnsureValid()
    {
        Normalize();
        var errors = Validate();
        if (errors.Count > 0) throw new ValidationException(errors);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static bool IsDigits(string s, int max) => s.Length <= max && s.All(char.IsAsciiDigit);
}

/// <summary>Chei pentru setările periodice ale firmei (core.company_setting).</summary>
public static class CompanySettingKeys
{
    public const string Director = "resp.director";            // Conducător
    public const string ChiefAccountant = "resp.chief_accountant"; // Contabil-șef
    public const string Cashier = "resp.cashier";              // Casier
}
