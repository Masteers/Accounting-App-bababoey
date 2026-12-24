namespace CE.Application;

public sealed record ImportPreview(string Folder, string CompanyName, string? FiscalCode, string? VatCode, string ConfigLineage,
    int Documents, int DocumentsWithEntries, int Entries, DateOnly? From, DateOnly? To, Guid? ExistingCompanyId);

/// <summary>Rulajele (import complet) sau soldurile finale (import cu solduri inițiale) ale unui cont: în sursă (1SENTRY) și în baza nouă.</summary>
public sealed record ReconciliationRow(string Account, decimal SourceDt, decimal SourceCt, decimal TargetDt, decimal TargetCt)
{
    public bool Ok => SourceDt == TargetDt && SourceCt == TargetCt;
}

public sealed record ImportReport(Guid CompanyId, string CompanyName, int Accounts, int AnalyticItems, int Documents, int Entries,
    int FailedDocuments, IReadOnlyList<string> Warnings, IReadOnlyList<ReconciliationRow> Reconciliation, TimeSpan Duration)
{
    public bool Reconciled => Reconciliation.All(r => r.Ok);
}

/// <summary>
/// OpeningDate: dacă e dată, înregistrările anterioare acestei date se agregă într-un singur document de solduri inițiale
/// (Dt cont / Ct 000 și invers, cu analitică, cantitate și valută), iar documentele de la această dată se importă integral.
/// ArchiveOfFiscalCode: baza este istoricul vechi al firmei active cu acest cod fiscal; se importă ca firmă-arhivă separată,
/// legată de ea (core.company.archive_of), cu perioadele închise până la ultimul document (D-095).
/// </summary>
public sealed record ImportOptions(DateOnly? OpeningDate = null, string? ArchiveOfFiscalCode = null);

public interface IImportService
{
    /// <summary>Citește (doar citire) o infobază 1C 7.7 în format DBF și descrie ce conține.</summary>
    Task<ImportPreview> PreviewAsync(string folder, CancellationToken ct = default);
    /// <summary>Importă firma ca firmă nouă: constante, conturi, nomenclatoare, documente cu înregistrări; apoi reconciliază.</summary>
    Task<ImportReport> ImportAsync(string folder, IProgress<string>? progress = null, CancellationToken ct = default);
    Task<ImportReport> ImportAsync(string folder, ImportOptions options, IProgress<string>? progress = null, CancellationToken ct = default);
}
