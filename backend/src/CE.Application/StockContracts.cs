using CE.Platform.Documents;

namespace CE.Application;

public sealed record StockBalanceRow(Guid AccountId, string Account, Guid? ItemId, string Item, Guid? WarehouseId, string Warehouse,
    decimal Quantity, decimal Amount)
{
    public decimal AveragePrice => Quantity == 0 ? 0 : decimal.Round(Amount / Quantity, 4);
}

public sealed record ItemCardRow(DateOnly Date, Guid? DocumentId, string Document, string? Content, decimal InQty, decimal InAmount,
    decimal OutQty, decimal OutAmount, decimal BalanceQty, decimal BalanceAmount, bool IsTotal);

public sealed record SalesRow(DateOnly Date, Guid DocumentId, string Number, string Customer, decimal Net, decimal Vat, decimal Total, bool Posted);

public interface IStockService
{
    Task<StockDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Recalculează sumele, salvează și (opțional) contabilizează. Ieșirile se evaluează la cost mediu ponderat.</summary>
    Task<StockDocument> SaveAsync(StockDocument doc, bool post, CancellationToken ct = default);
    /// <summary>Soldul (cantitate, valoare) pe cont + articol + gestionar, inclusiv ziua dată.</summary>
    Task<(decimal Quantity, decimal Amount)> BalanceAsync(Guid companyId, Guid accountId, Guid itemId, Guid? warehouseId, DateOnly date, CancellationToken ct = default);
    /// <summary>Data de la care secvența documentelor de stoc este încălcată (document contabilizat „în trecut”), sau null.</summary>
    Task<DateOnly?> SequenceBrokenFromAsync(Guid companyId, CancellationToken ct = default);
    /// <summary>Recontabilizează în ordine cronologică documentele de ieșire începând cu data dată; întoarce numărul lor.</summary>
    Task<int> RestoreSequenceAsync(Guid companyId, DateOnly? from = null, CancellationToken ct = default);

    Task<IReadOnlyList<StockBalanceRow>> StockBalanceAsync(Guid companyId, Guid accountId, DateOnly date, Guid? warehouseId = null, CancellationToken ct = default);
    Task<IReadOnlyList<ItemCardRow>> ItemCardAsync(Guid companyId, Guid accountId, Guid itemId, Guid? warehouseId, DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<IReadOnlyList<SalesRow>> SalesRegisterAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
