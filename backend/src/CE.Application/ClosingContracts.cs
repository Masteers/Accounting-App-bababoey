using CE.Platform.Documents;

namespace CE.Application;

public sealed record FinancialRow(string Code, string Name, decimal Previous, decimal Current, bool IsTotal);

public sealed record FinancialStatement(string Report, DateOnly From, DateOnly To, IReadOnlyList<FinancialRow> Rows, IReadOnlyList<string> Notes);

public sealed record LedgerRow(int Month, decimal OpeningDt, decimal OpeningCt, decimal TurnoverDt, decimal TurnoverCt, decimal ClosingDt, decimal ClosingCt);

public sealed record CorrespondenceRow(string Debit, string Credit, decimal Amount);

public interface IClosingService
{
    Task<ClosingDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Salvează (și contabilizează); înregistrările se calculează la contabilizare din soldurile la data documentului.</summary>
    Task<ClosingDocument> SaveAsync(ClosingDocument doc, bool post, CancellationToken ct = default);
    /// <summary>Previzualizarea înregistrărilor pe care le-ar genera documentul la data dată (fără a scrie nimic).</summary>
    Task<IReadOnlyList<JournalRow>> PreviewAsync(ClosingDocument doc, CancellationToken ct = default);
}

public interface IFinancialReports
{
    Task<IReadOnlyList<ReportLine>> LinesAsync(Guid companyId, string report, CancellationToken ct = default);
    /// <summary>Generează structura implicită din planul de conturi (clase și conturi sintetice) dacă lipsește; întoarce numărul de linii create.</summary>
    Task<int> EnsureDefaultsAsync(Guid companyId, CancellationToken ct = default);
    Task<ReportLine> SaveLineAsync(Guid companyId, ReportLine line, CancellationToken ct = default);
    Task DeleteLineAsync(Guid companyId, Guid lineId, CancellationToken ct = default);
    /// <summary>Bilanțul (soldurile la începutul și sfârșitul perioadei) sau Situația de profit și pierdere (perioada curentă și aceeași perioadă a anului precedent).</summary>
    Task<FinancialStatement> ComputeAsync(Guid companyId, string report, DateOnly from, DateOnly to, CancellationToken ct = default);
    /// <summary>Cartea mare a unui cont pe lunile anului.</summary>
    Task<IReadOnlyList<LedgerRow>> GeneralLedgerAsync(Guid companyId, Guid accountId, int year, CancellationToken ct = default);
    /// <summary>Rulajele între conturile sintetice (șahmatka) în perioadă.</summary>
    Task<IReadOnlyList<CorrespondenceRow>> CorrespondenceAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
