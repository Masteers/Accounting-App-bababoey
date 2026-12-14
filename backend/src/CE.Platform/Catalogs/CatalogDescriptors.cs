using System.Text.RegularExpressions;
using CE.Platform.Accounting;

namespace CE.Platform.Catalogs;

public enum FieldType { Text, Decimal, Date, Bool, Currency, Reference, Choice, Account }

/// <summary>Descrierea unui atribut de nomenclator (analog „Реквизит” din metadatele 1C).</summary>
public sealed record FieldDef(string Column, string Label, FieldType Type)
{
    public int MaxLength { get; init; }
    public int Scale { get; init; } = 2;
    public string? RefKind { get; init; }
    /// <summary>Pentru FieldType.Account: rădăcinile de cont propuse (ex. „124”), doar ca filtru în interfață.</summary>
    public string[] AccountRoots { get; init; } = [];
    public (string Value, string Label)[] Choices { get; init; } = [];
    public bool Required { get; init; }
    public string? Pattern { get; init; }
    public string? PatternError { get; init; }
    public bool InList { get; init; }
    public object? Default { get; init; }
    /// <summary>Identificator care trebuie să rămână unic (cod fiscal, IBAN, IDNP, cod de bare...): nu se preia la copierea elementului (F9).</summary>
    public bool Unique { get; init; }
}

/// <summary>Descrierea unui nomenclator: tipul de subconto + tabelul cu atribute (null = doar cod și denumire).</summary>
public sealed record CatalogDef(string Kind, string Title, string ItemTitle, string? Table, IReadOnlyList<FieldDef> Fields);

public sealed class CatalogItem
{
    public AnalyticItem Base { get; set; } = new();
    public Dictionary<string, object?> Values { get; set; } = [];

    public object? this[string column]
    {
        get => Values.GetValueOrDefault(column);
        set => Values[column] = value;
    }
}

/// <summary>Registrul nomenclatoarelor (metadate declarate în cod — D-004).</summary>
public static class CatalogRegistry
{
    private const string Digits13 = "^[0-9]{1,13}$";
    private const string Iban = "^[A-Z0-9]{5,34}$";

    public static readonly IReadOnlyList<CatalogDef> All =
    [
        new("counterparty", "Parteneri", "Partener", "ref.counterparty",
        [
            new("full_name", "Denumire completă", FieldType.Text) { MaxLength = 300 },
            new("fiscal_code", "Cod fiscal (IDNO)", FieldType.Text) { Unique = true, MaxLength = 13, Pattern = Digits13, PatternError = "doar cifre, maximum 13", InList = true },
            new("vat_code", "Cod TVA", FieldType.Text) { Unique = true, MaxLength = 13, Pattern = Digits13, PatternError = "doar cifre, maximum 13", InList = true },
            new("is_resident", "Rezident", FieldType.Bool) { Default = true },
            new("legal_address", "Adresa juridică", FieldType.Text) { MaxLength = 300, InList = true },
            new("postal_address", "Adresa poștală", FieldType.Text) { MaxLength = 300 },
            new("phone", "Telefon", FieldType.Text) { MaxLength = 100 },
            new("email", "E-mail", FieldType.Text) { MaxLength = 200 },
            new("iban", "Cont bancar (IBAN)", FieldType.Text) { Unique = true, MaxLength = 34, Pattern = Iban, PatternError = "litere mari și cifre, 5–34 caractere" },
            new("bank_name", "Banca", FieldType.Text) { MaxLength = 200 },
            new("bank_code", "Codul băncii (BIC)", FieldType.Text) { MaxLength = 20 },
            new("director", "Conducător", FieldType.Text) { MaxLength = 200 },
            new("contact_person", "Persoana de contact", FieldType.Text) { MaxLength = 200 },
        ]),
        new("contract", "Contracte", "Contract", "ref.contract",
        [
            new("counterparty_id", "Partener", FieldType.Reference) { RefKind = "counterparty", InList = true },
            new("contract_date", "Data contractului", FieldType.Date) { InList = true },
            new("valid_until", "Valabil până la", FieldType.Date),
            new("currency_code", "Valuta", FieldType.Currency) { InList = true },
            new("note", "Notă", FieldType.Text) { MaxLength = 500 },
        ]),
        new("bank_account", "Conturi bancare ale firmei", "Cont bancar", "ref.bank_account",
        [
            new("iban", "IBAN", FieldType.Text) { Unique = true, MaxLength = 34, Pattern = Iban, PatternError = "litere mari și cifre, 5–34 caractere", InList = true },
            new("bic", "Codul băncii (BIC)", FieldType.Text) { MaxLength = 20, InList = true },
            new("bank_name", "Banca", FieldType.Text) { MaxLength = 200 },
            new("currency_code", "Valuta", FieldType.Currency) { InList = true, Default = "MDL" },
        ]),
        new("employee", "Angajați", "Angajat", "ref.employee",
        [
            new("idnp", "IDNP", FieldType.Text) { Unique = true, MaxLength = 13, Pattern = "^[0-9]{13}$", PatternError = "13 cifre", InList = true },
            new("position", "Funcția", FieldType.Text) { MaxLength = 200, InList = true },
            new("hire_date", "Data angajării", FieldType.Date) { InList = true },
            new("dismissal_date", "Data eliberării", FieldType.Date),
            new("base_salary", "Salariul de bază", FieldType.Decimal) { Scale = 2 },
            new("iban", "Cont card (IBAN)", FieldType.Text) { Unique = true, MaxLength = 34, Pattern = Iban, PatternError = "litere mari și cifre, 5–34 caractere" },
            new("expense_account_id", "Contul cheltuielilor salariale", FieldType.Account) { AccountRoots = ["711", "712", "713", "811", "821"] },
            new("personal_exemption", "Scutire personală", FieldType.Bool) { Default = true },
            new("increased_exemption", "Scutire personală majorată", FieldType.Bool) { Default = false },
            new("spouse_exemption", "Scutire pentru soț/soție", FieldType.Bool) { Default = false },
            new("dependents", "Persoane întreținute", FieldType.Decimal) { Scale = 0, Default = 0m },
            new("cpas", "Cod personal de asigurare socială (CPAS)", FieldType.Text) { Unique = true, MaxLength = 13, Pattern = "^[0-9]{13}$", PatternError = "13 cifre" },
            new("insured_category", "Categoria persoanei asigurate (CNAS)", FieldType.Text) { MaxLength = 20 },
            new("function_code", "Codul funcției (CORM)", FieldType.Text) { MaxLength = 20 },
            // Forma IRM19 (Ordinul MF nr.126/2017, anexele nr.7 și 8) — D-075
            new("employment_code", "IRM19: raporturile de muncă la angajare (col.8)", FieldType.Choice)
            {
                Choices = [.. Tax.Irm19.RelationCodes.Where(c => Tax.Irm19.IsHire(c.Code)).Select(c => (c.Code, $"{c.Code} — {c.Name}"))],
            },
            new("dismissal_reason", "IRM19: motivul eliberării (col.9)", FieldType.Choice)
            {
                Choices = [.. Tax.Irm19.DismissalReasons.Select(c => (c.Code, $"{c.Code} — {c.Name}"))],
            },
            new("special_function_code", "IRM19: funcția cu drept la pensie în condiții speciale (col.11)", FieldType.Text) { MaxLength = 20 },
            new("special_function_date", "IRM19: data atribuirii funcției (col.12)", FieldType.Date),
            // Nota IALS21 (Ordinul MF nr.95/2020) — D-076
            new("citizenship", "Cetățenia (codul țării, dacă nu e RM)", FieldType.Text) { MaxLength = 3, Pattern = "^[A-Z]{3}$", PatternError = "codul de 3 litere (ex. ROU, UKR)" },
            new("spouse_fiscal_code", "Codul fiscal al soțului / soției (scutirea pentru soț)", FieldType.Text) { MaxLength = 13, Pattern = "^[0-9]{13}$", PatternError = "13 cifre" },
            new("dependents_codes", "Codurile fiscale ale persoanelor întreținute", FieldType.Text)
            { MaxLength = 300, Pattern = "^[0-9]{13}([ ,;]+[0-9]{13})*$", PatternError = "coduri de 13 cifre, separate prin virgulă" },
        ]),
        new("item", "Mărfuri și servicii", "Articol", "ref.item", ItemFields("goods")),
        new("material", "Materiale", "Material", "ref.item", ItemFields("material")),
        new("vat_rate", "Cote TVA", "Cotă TVA", "ref.vat_rate",
        [
            new("rate", "Cota, %", FieldType.Decimal) { Scale = 4, Required = true, InList = true },
        ]),
        new("unit", "Unități de măsură", "Unitate de măsură", null, []),
        new("department", "Subdiviziuni", "Subdiviziune", null, []),
        new("accountable", "Gestiuni (depozite) / titulari de avans", "Gestiune", "ref.accountable",
        [
            new("responsible", "Persoana responsabilă (gestionar)", FieldType.Text) { MaxLength = 200, InList = true },
            new("place_kind", "Tipul gestiunii", FieldType.Choice)
            {
                Choices = [("warehouse", "Depozit"), ("shop", "Magazin"), ("production", "Secție de producție"), ("person", "Persoană (titular de avans)")],
                InList = true,
            },
            new("address", "Adresa", FieldType.Text) { MaxLength = 300 },
        ]),
        new("cost_element", "Elemente de cheltuieli", "Element de cheltuieli", null, []),
        new("income", "Tipuri de venituri", "Tip de venit", null, []),
        new("tax", "Impozite și taxe", "Impozit / taxă", null, []),
        new("shareholder", "Asociați / acționari", "Asociat", null, []),
        new("fixed_asset", "Mijloace fixe", "Mijloc fix", "ref.fixed_asset",
        [
            new("inventory_no", "Număr de inventar", FieldType.Text) { Unique = true, MaxLength = 50, InList = true },
            new("department_id", "Subdiviziunea", FieldType.Reference) { RefKind = "department" },
            new("commissioning_date", "Data punerii în funcțiune", FieldType.Date) { InList = true },
            new("method", "Metoda de amortizare", FieldType.Choice)
            {
                Choices = [("rate", "Liniară — rată anuală %"), ("life", "Liniară — durată de utilizare (luni)")], Default = "rate", Required = true,
            },
            new("annual_rate", "Rata anuală, %", FieldType.Decimal) { Scale = 4, InList = true },
            new("useful_life_months", "Durata de utilizare, luni", FieldType.Decimal) { Scale = 0 },
            new("residual_value", "Valoarea reziduală", FieldType.Decimal) { Scale = 2, Default = 0m },
            new("start_rule", "Amortizarea începe", FieldType.Choice)
            {
                Choices = [("next_month", "din luna următoare punerii în funcțiune"), ("same_month", "din luna punerii în funcțiune")], Default = "next_month", Required = true,
            },
            new("depreciation_account_id", "Contul amortizării", FieldType.Account) { AccountRoots = ["124", "113"], InList = true },
            new("expense_account_id", "Contul cheltuielilor", FieldType.Account) { AccountRoots = ["711", "712", "713", "714", "811", "821"] },
            new("disposal_date", "Data ieșirii", FieldType.Date),
            new("no_depreciation", "Nu se amortizează", FieldType.Bool) { Default = false },
        ]),
    ];

    private static FieldDef[] ItemFields(string defaultKind) =>
    [
        new("item_kind", "Tipul", FieldType.Choice)
        {
            Choices = [("goods", "Marfă"), ("service", "Serviciu"), ("product", "Produs"), ("material", "Material")],
            Default = defaultKind, Required = true, InList = true,
        },
        new("unit", "Unitatea de măsură", FieldType.Text) { MaxLength = 20, InList = true },
        new("vat_rate", "Cota TVA, %", FieldType.Decimal) { Scale = 4, InList = true },
        new("price", "Prețul", FieldType.Decimal) { Scale = 6, InList = true },
        new("barcode", "Cod de bare", FieldType.Text) { Unique = true, MaxLength = 50 },
        new("article", "Codul articolului la furnizor", FieldType.Text) { MaxLength = 50 },
    ];

    public static CatalogDef Get(string kind) =>
        All.FirstOrDefault(c => c.Kind == kind) ?? new CatalogDef(kind, kind, kind, null, []);

    /// <summary>Validează valorile după descriere; întoarce mesajele de eroare.</summary>
    public static IReadOnlyList<string> Validate(CatalogDef def, CatalogItem item)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(item.Base.Name)) errors.Add("Denumirea este obligatorie.");
        foreach (var f in def.Fields)
        {
            var v = item[f.Column];
            if (v is string s && string.IsNullOrWhiteSpace(s)) { v = null; item[f.Column] = null; }
            if (v is string t) item[f.Column] = v = t.Trim();
            if (v is null && f.Default is not null) item[f.Column] = v = f.Default;   // valoarea implicită înainte de verificare
            if (v is null)
            {
                if (f.Required) errors.Add($"{f.Label}: valoarea este obligatorie.");
                continue;
            }
            switch (f.Type)
            {
                case FieldType.Text when v is string str:
                    if (f.MaxLength > 0 && str.Length > f.MaxLength) errors.Add($"{f.Label}: maximum {f.MaxLength} caractere.");
                    if (f.Pattern is not null && !Regex.IsMatch(str, f.Pattern)) errors.Add($"{f.Label}: {f.PatternError}.");
                    break;
                case FieldType.Decimal when v is decimal d:
                    if (decimal.Round(d, f.Scale) != d) errors.Add($"{f.Label}: maximum {f.Scale} zecimale.");
                    if (d < 0) errors.Add($"{f.Label}: valoarea nu poate fi negativă.");
                    break;
                case FieldType.Choice when v is string c:
                    if (f.Choices.All(x => x.Value != c)) errors.Add($"{f.Label}: valoare necunoscută.");
                    break;
            }
        }
        return errors;
    }
}
