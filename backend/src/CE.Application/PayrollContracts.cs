using CE.Platform.Documents;

namespace CE.Application;

public sealed record PayrollParam(string Key, string Name, DateOnly ValidFrom, decimal Value, string? Source);

public sealed record PayrollSummaryRow(Guid EmployeeId, string Employee, decimal Gross, decimal Cnam, decimal IncomeTax, decimal Net, decimal Cnas,
    decimal Paid, decimal Owed);

public interface IPayrollService
{
    /// <summary>Parametrii în vigoare la data dată (fiecare cheie cu ultima valoare cu valid_from ≤ data).</summary>
    Task<PayrollRates> RatesAtAsync(Guid companyId, DateOnly date, CancellationToken ct = default);
    Task<IReadOnlyList<PayrollParam>> ParamsAsync(Guid companyId, CancellationToken ct = default);
    Task SetParamAsync(Guid companyId, string key, DateOnly validFrom, decimal value, string? source, CancellationToken ct = default);
    /// <summary>Completează parametrii lipsă cu valorile implicite (marcate „de verificat”); întoarce câți au fost adăugați.</summary>
    Task<int> EnsureDefaultsAsync(Guid companyId, CancellationToken ct = default);

    Task<PayrollDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Rânduri pentru toți angajații activi în lună (salariul de bază din fișă, zile normă = zilele lucrătoare luni–vineri).</summary>
    Task<IReadOnlyList<PayrollLine>> FillAsync(Guid companyId, DateOnly month, CancellationToken ct = default);
    /// <summary>Rânduri de plată: suma datorată fiecărui angajat (sold Ct 531.1) la data dată.</summary>
    Task<IReadOnlyList<PayrollLine>> FillPaymentAsync(Guid companyId, DateOnly date, CancellationToken ct = default);
    Task<PayrollDocument> SaveAsync(PayrollDocument doc, bool post, CancellationToken ct = default);
    /// <summary>Situația salariilor pe lună: calculat, reținut, plătit, datorat.</summary>
    Task<IReadOnlyList<PayrollSummaryRow>> SummaryAsync(Guid companyId, DateOnly month, CancellationToken ct = default);
}
