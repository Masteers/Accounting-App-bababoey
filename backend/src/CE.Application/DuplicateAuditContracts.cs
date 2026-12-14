namespace CE.Application;

/// <summary>Un element dintr-un grup de posibile duplicate.</summary>
public sealed record DuplicateMember(Guid Id, string Code, string Name, string? FiscalCode, string? Iban, int Documents);

/// <summary>
/// Un grup de posibile duplicate (D-093). <see cref="Kind"/>: „same_fiscal_code”, „same_name”, „same_name_other_code”, „same_iban”,
/// „item_same_name”, „item_same_code”. <see cref="Verdict"/> explică ce înseamnă grupul; nimic nu se unește automat.
/// </summary>
public sealed record DuplicateGroup(string Catalog, string Kind, string Key, string Verdict, IReadOnlyList<DuplicateMember> Members);

public interface IDuplicateAuditService
{
    /// <summary>Caută posibilele duplicate în parteneri și articole (doar citire; nu modifică nomenclatoarele).</summary>
    Task<IReadOnlyList<DuplicateGroup>> AuditAsync(Guid companyId, CancellationToken ct = default);
}
