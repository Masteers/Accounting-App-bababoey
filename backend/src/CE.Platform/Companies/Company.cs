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
    public string Country { get; set; } = "MD";
    public string? Locality { get; set; }
    /// <summary>Codul localității (CUATM, 4 cifre) — cerut în IPC21.</summary>
    public string? Cuatm { get; set; }
    /// <summary>Genul principal de activitate (CAEM).</summary>
    public string? Caem { get; set; }
    public string? CnasCode { get; set; }
    /// <summary>Codul de înregistrare al rezidentului parcului IT (antetul IU17).</summary>
    public string? ItParkCode { get; set; }
    public DateOnly? RegistrationDate { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Regimul fiscal: general, it_park (rezident parc IT), single_tax (impozit unic), individual, other.</summary>
    public string TaxRegime { get; set; } = "general";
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
        Country = (Country ?? "MD").Trim().ToUpperInvariant();
        Locality = Clean(Locality);
        Cuatm = Clean(Cuatm);
        Caem = Clean(Caem);
        CnasCode = Clean(CnasCode);
        ItParkCode = Clean(ItParkCode);
        TaxRegime = string.IsNullOrWhiteSpace(TaxRegime) ? "general" : TaxRegime.Trim();
        FunctionalCurrency = (FunctionalCurrency ?? "").Trim().ToUpperInvariant();
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Name))
            errors.Add("Denumirea firmei este obligatorie.");
        if (FiscalCode is not null && !IsDigits(FiscalCode, 13))
            errors.Add("Codul fiscal (IDNO) trebuie să conțină doar cifre, maximum 13.");
        else if (FiscalCode is not null && FiscalCodes.RequiresIdno(LegalForm) && !FiscalCodes.IsThirteenDigits(FiscalCode))
            errors.Add($"Codul fiscal (IDNO) al unei firme cu forma juridică {LegalForm} are exact 13 cifre.");
        if (VatCode is not null && !IsDigits(VatCode, 13))
            errors.Add("Codul TVA trebuie să conțină doar cifre, maximum 13.");
        if (IsVatPayer && VatCode is null)
            errors.Add("Pentru un plătitor de TVA codul TVA este obligatoriu.");
        if (FunctionalCurrency.Length != 3)
            errors.Add("Moneda funcțională trebuie să fie un cod ISO de 3 litere.");
        if (Country.Length != 2 || !Country.All(char.IsAsciiLetterUpper))
            errors.Add("Țara se indică prin codul ISO de 2 litere (ex. MD).");
        if (Cuatm is not null && (Cuatm.Length != 4 || !Cuatm.All(char.IsAsciiDigit)))
            errors.Add("Codul CUATM are 4 cifre.");
        if (RegistrationDate is { } rd && rd > DateOnly.FromDateTime(DateTime.Today))
            errors.Add("Data înregistrării nu poate fi în viitor.");
        if (!TaxRegimes.Any(r => r.Code == TaxRegime))
            errors.Add("Regimul fiscal nu este valid.");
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

    public static readonly (string Code, string Name)[] TaxRegimes =
    [
        ("general", "Regim general"),
        ("it_park", "Rezident al parcului pentru tehnologia informației (impozit unic IT)"),
        ("single_tax", "Impozit unic"),
        ("individual", "Întreprinzător individual / gospodărie țărănească"),
        ("other", "Alt regim"),
    ];

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static bool IsDigits(string s, int max) => s.Length <= max && s.All(char.IsAsciiDigit);
}

/// <summary>Chei pentru setările periodice ale firmei (core.company_setting).</summary>
public static class CompanySettingKeys
{
    public const string Director = "resp.director";            // Conducător
    public const string ChiefAccountant = "resp.chief_accountant"; // Contabil-șef
    public const string Cashier = "resp.cashier";              // Casier
    /// <summary>Contul de cheltuieli pentru comisioanele bancare („Com.Plati…”, „Comision…”) la importul extraselor (implicit 714.7).</summary>
    public const string BankCommissionAccount = "acc.bank_commission";
    /// <summary>Contul datoriei privind impozitul reținut la sursa de plată (implicit 534.3).</summary>
    public const string SourceTaxAccount = "acc.source_tax";
}
