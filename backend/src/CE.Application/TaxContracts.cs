using CE.Platform.Tax;

namespace CE.Application;

/// <summary>O versiune a unei declarații fiscale, cu valorile înghețate la generare.</summary>
public sealed class TaxDeclaration
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string FormCode { get; set; } = "";
    public string FormVersion { get; set; } = "";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int Version { get; set; }
    public string Status { get; set; } = DeclarationStatus.Draft;
    public string Kind { get; set; } = "primary";
    public Dictionary<string, BoxValue> Boxes { get; set; } = [];
    /// <summary>Anexele: nume → rânduri (coloană → valoare).</summary>
    public Dictionary<string, List<Dictionary<string, string>>> Annexes { get; set; } = [];
    public List<DeclarationIssue> Issues { get; set; } = [];
    public string? SubmissionRef { get; set; }
    public string? Note { get; set; }
    public DateTime GeneratedAt { get; set; }
    public string? GeneratedBy { get; set; }
    public DateTime StatusAt { get; set; }

    public decimal this[string code] => Boxes.TryGetValue(code, out var b) ? b.Value : 0m;
    public bool HasBlocking => Issues.Any(i => i.Blocking);
}

public sealed record DeclarationListItem(Guid Id, string FormCode, DateOnly PeriodStart, DateOnly PeriodEnd, int Version, string Status, string Kind,
    DateTime GeneratedAt, int Blocking, int Warnings, string? SubmissionRef);

/// <summary>Rând al calendarului fiscal: o declarație așteptată pentru o perioadă și ce există pentru ea.</summary>
public sealed record TaxCalendarRow(string FormCode, string FormTitle, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly Deadline, bool Implemented,
    string? LatestStatus, int? LatestVersion, Guid? LatestId);

public interface ITaxDeclarationService
{
    Task<IReadOnlyList<DeclarationListItem>> ListAsync(Guid companyId, CancellationToken ct = default);
    Task<TaxDeclaration> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Generează o versiune nouă din datele contabile ale perioadei (valorile introduse manual se preiau din versiunea precedentă).</summary>
    /// <remarks>Formularele pe evenimente (IRM19) acoperă intervalul periodStart–periodEnd (implicit o singură zi).</remarks>
    Task<TaxDeclaration> GenerateAsync(Guid companyId, string formCode, DateOnly periodStart, bool correction = false, DateOnly? periodEnd = null, CancellationToken ct = default);
    /// <summary>IRM19: înlocuiește înscrierile introduse manual (concedii, suspendări, funcții cu condiții speciale …) și reverifică declarația.</summary>
    Task<TaxDeclaration> SaveRowsAsync(Guid companyId, Guid id, IReadOnlyList<Dictionary<string, string>> manualRows, string? note, CancellationToken ct = default);
    /// <summary>Înlocuiește rândurile unei anexe completate în program (VEN12 4D, 6D, 10D), recalculează totalurile, formulele și verificările.</summary>
    Task<TaxDeclaration> SaveAnnexRowsAsync(Guid companyId, Guid id, string annex, IReadOnlyList<Dictionary<string, string>> rows, string? note, CancellationToken ct = default);
    /// <summary>Salvează valorile introduse manual, recalculează formulele și verificările (doar înainte de transmitere).</summary>
    Task<TaxDeclaration> SaveManualAsync(Guid companyId, Guid id, IReadOnlyDictionary<string, decimal> manual, string? note, CancellationToken ct = default);
    /// <summary>Validare internă: fără erori blocante → „Validată intern”.</summary>
    Task<TaxDeclaration> ValidateAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Schimbă starea (pregătită / transmisă / acceptată / respinsă); transmiterea cere referința primită de la SFS.</summary>
    Task<TaxDeclaration> SetStatusAsync(Guid companyId, Guid id, string status, string? submissionRef, CancellationToken ct = default);
    /// <summary>Ultima versiune a declarației din perioada precedentă (pentru comparare și pentru boxa 19 din TVA12).</summary>
    Task<TaxDeclaration?> PreviousAsync(Guid companyId, string formCode, DateOnly periodStart, CancellationToken ct = default);
    Task<IReadOnlyList<TaxCalendarRow>> CalendarAsync(Guid companyId, int year, CancellationToken ct = default);
}
