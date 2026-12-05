namespace CE.Platform.Common;

/// <summary>Drepturile platformei și atribuirea lor pe roluri (tabelul core.role).</summary>
public static class Permissions
{
    public const string ManageUsers = "users.manage";
    public const string EditCompanies = "companies.edit";
    public const string ViewCompanies = "companies.view";
    public const string ClosePeriods = "periods.close";
    public const string ReopenPeriods = "periods.reopen";
    public const string EditChart = "chart.edit";
    public const string EditAnalytics = "analytics.edit";
    public const string EditDocuments = "documents.edit";
    public const string PostDocuments = "documents.post";
    public const string ViewReports = "reports.view";
    public const string RecalculateTotals = "totals.recalculate";
    public const string EditCurrencyRates = "currency.edit";
    public const string Import = "data.import";
    public const string ViewAudit = "audit.view";
    public const string GenerateDeclarations = "tax.generate";
    public const string ValidateDeclarations = "tax.validate";
    public const string SubmitDeclarations = "tax.submit";
    public const string ViewDeclarations = "tax.view";

    public static class Roles
    {
        public const string Admin = "admin";
        public const string Chief = "chief";
        public const string Accountant = "accountant";
        public const string Operator = "operator";
        public const string Viewer = "viewer";
        public const string Manager = "manager";
        public const string Payroll = "payroll";
        public const string Auditor = "auditor";

        public static readonly IReadOnlyList<(string Code, string Name)> All =
        [
            (Admin, "Administrator"),
            (Chief, "Contabil-șef"),
            (Accountant, "Contabil"),
            (Operator, "Operator"),
            (Viewer, "Doar vizualizare"),
            (Manager, "Manager"),
            (Payroll, "Responsabil salarizare"),
            (Auditor, "Auditor (doar citire, inclusiv audit)"),
        ];
    }

    private static readonly Dictionary<string, string[]> ByRole = new()
    {
        [Roles.Admin] = [ManageUsers, EditCompanies, ViewCompanies, ClosePeriods, ReopenPeriods, EditChart, EditAnalytics, EditDocuments, PostDocuments, ViewReports, RecalculateTotals, EditCurrencyRates, Import,
            ViewAudit, GenerateDeclarations, ValidateDeclarations, SubmitDeclarations, ViewDeclarations],
        [Roles.Chief] = [EditCompanies, ViewCompanies, ClosePeriods, ReopenPeriods, EditChart, EditAnalytics, EditDocuments, PostDocuments, ViewReports, RecalculateTotals, EditCurrencyRates, Import,
            ViewAudit, GenerateDeclarations, ValidateDeclarations, SubmitDeclarations, ViewDeclarations],
        [Roles.Accountant] = [ViewCompanies, EditAnalytics, EditDocuments, PostDocuments, ViewReports, EditCurrencyRates, GenerateDeclarations, ViewDeclarations],
        [Roles.Operator] = [ViewCompanies, EditAnalytics, EditDocuments],
        [Roles.Viewer] = [ViewCompanies, ViewReports],
        [Roles.Manager] = [ViewCompanies, EditAnalytics, EditDocuments, ViewReports, ViewDeclarations],
        [Roles.Payroll] = [ViewCompanies, EditAnalytics, EditDocuments, PostDocuments, ViewReports, GenerateDeclarations, ViewDeclarations],
        [Roles.Auditor] = [ViewCompanies, ViewReports, ViewAudit, ViewDeclarations],
    };

    public static bool Has(IEnumerable<string> roles, string permission) =>
        roles.Any(r => ByRole.TryGetValue(r, out var p) && p.Contains(permission));

    public static string Describe(string permission) => permission switch
    {
        ManageUsers => "administrarea utilizatorilor",
        EditCompanies => "modificarea datelor firmelor",
        ViewCompanies => "vizualizarea firmelor",
        ClosePeriods => "închiderea perioadelor contabile",
        ReopenPeriods => "redeschiderea perioadelor contabile",
        EditChart => "modificarea planului de conturi",
        EditAnalytics => "modificarea obiectelor analitice",
        EditDocuments => "modificarea documentelor",
        PostDocuments => "contabilizarea documentelor",
        ViewReports => "vizualizarea rapoartelor",
        RecalculateTotals => "recalcularea rulajelor",
        EditCurrencyRates => "modificarea cursurilor valutare",
        Import => "importul datelor",
        ViewAudit => "vizualizarea jurnalului de audit",
        GenerateDeclarations => "generarea declarațiilor fiscale",
        ValidateDeclarations => "validarea declarațiilor fiscale",
        SubmitDeclarations => "marcarea transmiterii declarațiilor",
        ViewDeclarations => "vizualizarea declarațiilor fiscale",
        _ => permission,
    };
}
