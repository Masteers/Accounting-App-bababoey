using CE.Platform.Documents;

namespace CE.Application;

public interface IBankCashService
{
    Task<BankStatement> GetBankStatementAsync(Guid companyId, Guid id, CancellationToken ct = default);
    Task<BankStatement> SaveBankStatementAsync(BankStatement doc, bool post, CancellationToken ct = default);

    Task<CashOrder> GetCashOrderAsync(Guid companyId, Guid id, CancellationToken ct = default);
    Task<CashOrder> SaveCashOrderAsync(CashOrder doc, bool post, CancellationToken ct = default);

    Task<PaymentOrder> GetPaymentOrderAsync(Guid companyId, Guid id, CancellationToken ct = default);
    Task<PaymentOrder> SavePaymentOrderAsync(PaymentOrder doc, CancellationToken ct = default);

    /// <summary>Soldul net (Dt − Ct) al contului (și al subconto-ului 1, dacă e dat) la începutul zilei.</summary>
    Task<decimal> BalanceAtAsync(Guid companyId, Guid accountId, Guid? subconto1, DateOnly date, CancellationToken ct = default);
}

public sealed record CashBookRow(DateOnly Date, Guid? DocumentId, string Number, string? Person, string? CorrAccount,
    decimal Receipt, decimal Payment, string? Basis, bool IsTotal);

public sealed record SubcontoBalanceRow(Guid? Value, string Name, decimal OpeningDt, decimal OpeningCt, decimal TurnoverDt, decimal TurnoverCt,
    decimal ClosingDt, decimal ClosingCt);

public sealed record SubcontoBalance(string Account, string KindName, IReadOnlyList<SubcontoBalanceRow> Rows, SubcontoBalanceRow Total);

public sealed record ActRow(DateOnly Date, string Document, string? Content, string Account, decimal Dt, decimal Ct);

/// <summary>Act de verificare: din perspectiva firmei, Dt = creanța partenerului crește (sau datoria noastră scade).</summary>
public sealed record ReconciliationAct(string Counterparty, DateOnly From, DateOnly To, decimal Opening, IReadOnlyList<ActRow> Rows,
    decimal TurnoverDt, decimal TurnoverCt, decimal Closing);

public interface IBankCashReports
{
    /// <summary>Registrul de casă: pe zile, cu sold la începutul și sfârșitul zilei.</summary>
    Task<IReadOnlyList<CashBookRow>> CashBookAsync(Guid companyId, Guid cashAccountId, DateOnly from, DateOnly to, CancellationToken ct = default);
    /// <summary>Solduri și rulaje pe valorile subconto-ului de pe poziția dată (ex. pe parteneri pentru 221 / 521).</summary>
    Task<SubcontoBalance> SubcontoBalanceAsync(Guid companyId, Guid accountId, int position, DateOnly from, DateOnly to, CancellationToken ct = default);
    /// <summary>Actul de verificare cu un partener, pe toate conturile la care partenerul este subconto.</summary>
    Task<ReconciliationAct> ReconciliationActAsync(Guid companyId, Guid counterpartyId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
