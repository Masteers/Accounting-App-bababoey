using CE.Platform.Catalogs;

namespace CE.Application;

public interface ICatalogService
{
    Task<IReadOnlyList<CatalogItem>> ListAsync(Guid companyId, string kind, bool includeMarkedDeleted, CancellationToken ct = default);
    Task<CatalogItem> GetAsync(Guid companyId, string kind, Guid id, CancellationToken ct = default);
    /// <summary>Salvează codul/denumirea (ref.analytic) și atributele (tabelul nomenclatorului) într-o singură tranzacție.</summary>
    Task<CatalogItem> SaveAsync(Guid companyId, string kind, CatalogItem item, CancellationToken ct = default);
}

public sealed record Currency(string Code, string NumericCode, string NameRo);
public sealed record CurrencyRate(string CurrencyCode, DateOnly Date, decimal Rate, int Multiplier, string Source);

public interface ICurrencyService
{
    Task<IReadOnlyList<Currency>> ListAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CurrencyRate>> RatesAsync(string currencyCode, DateOnly from, DateOnly to, CancellationToken ct = default);
    /// <summary>Cursul valabil la data dată (ultimul cu data ≤ data) sau null.</summary>
    Task<CurrencyRate?> RateAtAsync(string currencyCode, DateOnly date, CancellationToken ct = default);
    Task SetRateAsync(CurrencyRate rate, CancellationToken ct = default);
    /// <summary>Descarcă cursul oficial BNM pentru data dată; întoarce numărul de cursuri salvate.</summary>
    Task<int> ImportBnmAsync(DateOnly date, CancellationToken ct = default);
}
