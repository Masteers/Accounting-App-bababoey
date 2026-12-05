using CE.Platform.Documents;

namespace CE.Application;

public sealed record AssetRegisterRow(Guid AssetId, string Code, string Name, string? InventoryNo, string? Account, DateOnly? CommissioningDate,
    decimal Cost, decimal Accumulated, decimal MonthlyAmount, string Status)
{
    public decimal BookValue => Cost - Accumulated;
}

public interface IAssetService
{
    Task<AssetDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    Task<AssetDocument> SaveAsync(AssetDocument doc, bool post, CancellationToken ct = default);
    /// <summary>Calculează amortizarea lunii (rândurile documentului „Calculul amortizării”) pentru toate mijloacele fixe în exploatare.</summary>
    Task<IReadOnlyList<AssetLine>> CalculateDepreciationAsync(Guid companyId, DateOnly month, CancellationToken ct = default);
    /// <summary>Registrul mijloacelor fixe la data dată: valoarea de intrare, amortizarea cumulată, valoarea contabilă, amortizarea lunii.</summary>
    Task<IReadOnlyList<AssetRegisterRow>> RegisterAsync(Guid companyId, DateOnly date, CancellationToken ct = default);
}
