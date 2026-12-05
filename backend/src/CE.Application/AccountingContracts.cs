using CE.Platform.Accounting;
using CE.Platform.Documents;

namespace CE.Application;

public interface IChartService
{
    /// <summary>Copiază planul de conturi RM în firmă dacă aceasta nu are conturi; întoarce numărul de conturi create.</summary>
    Task<int> EnsureChartAsync(Guid companyId, CancellationToken ct = default);
    Task<IReadOnlyList<Account>> ListAsync(Guid companyId, CancellationToken ct = default);
    Task<Account> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    Task<Account?> FindByCodeAsync(Guid companyId, string code, CancellationToken ct = default);
    Task<Account> SaveAsync(Account account, CancellationToken ct = default);
    Task<IReadOnlyList<SubcontoKind>> SubcontoKindsAsync(CancellationToken ct = default);
}

public interface IAnalyticService
{
    Task<IReadOnlyList<AnalyticItem>> ListAsync(Guid companyId, string kindCode, bool includeMarkedDeleted, CancellationToken ct = default);
    Task<IReadOnlyDictionary<Guid, AnalyticItem>> GetManyAsync(Guid companyId, IEnumerable<Guid> ids, CancellationToken ct = default);
    Task<AnalyticItem> SaveAsync(Guid companyId, AnalyticItem item, CancellationToken ct = default);
    Task SetMarkedDeletedAsync(Guid companyId, Guid id, bool marked, CancellationToken ct = default);
}

public sealed record DocumentListItem(Guid Id, string DocType, string TypeName, string Number, DateOnly DocDate, bool IsPosted,
    bool IsMarkedDeleted, decimal Total, string? Comment, string? Partner = null, string? Warehouse = null,
    string? Currency = null, string? MoneyAccount = null, string? Operation = null, decimal Inflow = 0, decimal Outflow = 0, string? Author = null,
    string Journal = "operations", string? ClassifyReason = null, string? SourceType = null, string Series = "", string NumberOnly = "",
    Guid? CopiedFromId = null);

public interface IDocumentJournal
{
    /// <summary>Jurnalul general al documentelor (1C: Общий журнал / Журнал операций).</summary>
    Task<IReadOnlyList<DocumentListItem>> ListAsync(Guid companyId, DateOnly from, DateOnly to, string? docType, CancellationToken ct = default);
    Task<string> TypeOfAsync(Guid companyId, Guid documentId, CancellationToken ct = default);
}

public interface IManualOperationService
{
    Task<ManualOperation> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Salvează documentul (fără contabilizare). Numărul se atribuie automat la prima salvare dacă e gol.</summary>
    Task<ManualOperation> SaveAsync(ManualOperation op, CancellationToken ct = default);
    /// <summary>Salvează și contabilizează într-o singură tranzacție.</summary>
    Task<ManualOperation> SaveAndPostAsync(ManualOperation op, CancellationToken ct = default);
    /// <summary>Creează (nesalvat) un document storno al unui document contabilizat, la data indicată.</summary>
    Task<ManualOperation> CreateReversalAsync(Guid companyId, Guid documentId, DateOnly date, CancellationToken ct = default);
}

public interface IPostingService
{
    Task PostAsync(Guid companyId, Guid documentId, CancellationToken ct = default);
    Task UnpostAsync(Guid companyId, Guid documentId, CancellationToken ct = default);
    Task SetMarkedDeletedAsync(Guid companyId, Guid documentId, bool marked, CancellationToken ct = default);
    /// <summary>Reconstruiește rulajele din înregistrări; întoarce numărul de rânduri de rulaj care difereau.</summary>
    Task<int> RecalculateTurnoverAsync(Guid companyId, CancellationToken ct = default);
}

// ---------------------------------------------------------------- rapoarte

public sealed record SubcontoFilter(int Position, Guid Value);

public sealed record TrialBalanceRow(Guid AccountId, string Code, string Name, int Level, bool IsGroup,
    decimal OpeningDt, decimal OpeningCt, decimal TurnoverDt, decimal TurnoverCt, decimal ClosingDt, decimal ClosingCt);

public sealed record TrialBalance(DateOnly From, DateOnly To, IReadOnlyList<TrialBalanceRow> Rows, TrialBalanceRow Total);

public sealed record AccountCardRow(DateOnly Date, Guid DocumentId, string Document, string? Content, string CorrAccount,
    string? Subconto, decimal Dt, decimal Ct, decimal BalanceDt, decimal BalanceCt);

public sealed record AccountCard(string Account, DateOnly From, DateOnly To, decimal OpeningDt, decimal OpeningCt,
    IReadOnlyList<AccountCardRow> Rows, decimal TurnoverDt, decimal TurnoverCt, decimal ClosingDt, decimal ClosingCt);

public sealed record JournalRow(DateOnly Date, Guid DocumentId, string Document, int LineNo, string? DebitAccount, string? DebitSubconto,
    string? CreditAccount, string? CreditSubconto, decimal Amount, decimal Quantity, string? CurrencyCode, decimal CurrencyAmount, string? Content);

public sealed record AccountAnalysisRow(string CorrAccount, string CorrName, decimal Dt, decimal Ct);

public sealed record AccountAnalysis(string Account, DateOnly From, DateOnly To, decimal OpeningDt, decimal OpeningCt,
    IReadOnlyList<AccountAnalysisRow> Rows, decimal TurnoverDt, decimal TurnoverCt, decimal ClosingDt, decimal ClosingCt);

public interface IReportService
{
    /// <summary>Balanța de verificare (ОборотноСальдоваяВедомость) pe intervalul [from, to], până la nivelul maxLevel.</summary>
    Task<TrialBalance> TrialBalanceAsync(Guid companyId, DateOnly from, DateOnly to, int maxLevel = 3, bool includeOffBalance = true, CancellationToken ct = default);
    /// <summary>Fișa contului (КарточкаСчета), inclusiv subconturile, cu filtru opțional pe subconto.</summary>
    Task<AccountCard> AccountCardAsync(Guid companyId, Guid accountId, DateOnly from, DateOnly to, SubcontoFilter? filter = null, CancellationToken ct = default);
    /// <summary>Registrul jurnal al înregistrărilor (ОтчетПоПроводкам), cu filtre opționale pe contul Dt/Ct (inclusiv subconturi).</summary>
    Task<IReadOnlyList<JournalRow>> EntryJournalAsync(Guid companyId, DateOnly from, DateOnly to, Guid? debitAccountId = null, Guid? creditAccountId = null, CancellationToken ct = default);
    /// <summary>Analiza contului (АнализСчета): rulaje pe conturi corespondente.</summary>
    Task<AccountAnalysis> AccountAnalysisAsync(Guid companyId, Guid accountId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
