using System.Globalization;
using System.Xml.Linq;
using CE.Application;
using CE.Infrastructure.Db;
using CE.Platform.Common;
using Dapper;

namespace CE.Infrastructure.Catalogs;

/// <summary>Valute și cursuri oficiale. Sursa automată: XML-ul public al Băncii Naționale a Moldovei.</summary>
public sealed class CurrencyService(Database db, AppSession session, HttpClient? http = null) : ICurrencyService
{
    public const string BnmUrl = "https://www.bnm.md/ro/official_exchange_rates?get_xml=1&date={0:dd.MM.yyyy}";

    public async Task<IReadOnlyList<Currency>> ListAsync(CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        return (await c.QueryAsync<Currency>("select code, numeric_code, name_ro from core.currency order by code = 'MDL' desc, code")).AsList();
    }

    public async Task<IReadOnlyList<CurrencyRate>> RatesAsync(string currencyCode, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        return (await c.QueryAsync<CurrencyRate>("""
            select currency_code, rate_date as date, rate, multiplier, source from core.currency_rate
             where currency_code=@currencyCode and rate_date between @from and @to order by rate_date desc
            """, new { currencyCode, from, to })).AsList();
    }

    public async Task<CurrencyRate?> RateAtAsync(string currencyCode, DateOnly date, CancellationToken ct = default)
    {
        if (currencyCode == "MDL") return new CurrencyRate("MDL", date, 1m, 1, "național");
        await using var c = await db.OpenAsync(ct);
        return await c.QuerySingleOrDefaultAsync<CurrencyRate>("""
            select currency_code, rate_date as date, rate, multiplier, source from core.currency_rate
             where currency_code=@currencyCode and rate_date <= @date order by rate_date desc limit 1
            """, new { currencyCode, date });
    }

    public async Task SetRateAsync(CurrencyRate r, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditCurrencyRates);
        if (r.Rate <= 0 || decimal.Round(r.Rate, 6) != r.Rate) throw new ValidationException(["Cursul trebuie să fie pozitiv, cu cel mult 6 zecimale."]);
        if (r.Multiplier <= 0) throw new ValidationException(["Numărul de unități trebuie să fie pozitiv."]);
        if (r.CurrencyCode == "MDL") throw new ValidationException(["Leul moldovenesc este moneda națională; nu are curs."]);
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Upsert(c, tx, r);
            await Audit.WriteAsync(c, tx, session.User!.Id, null, "set_rate", "currency_rate", r.CurrencyCode, null, r, session.ClientInfo);
        }, ct);
    }

    private static Task Upsert(Npgsql.NpgsqlConnection c, Npgsql.NpgsqlTransaction tx, CurrencyRate r) =>
        c.ExecuteAsync("""
            insert into core.currency_rate (currency_code, rate_date, rate, multiplier, source)
            values (@CurrencyCode, @Date, @Rate, @Multiplier, @Source)
            on conflict (currency_code, rate_date) do update set rate=excluded.rate, multiplier=excluded.multiplier, source=excluded.source
            """, r, tx);

    /// <summary>Interpretează XML-ul BNM (ValCurs/Valute: CharCode, Nominal, Value).</summary>
    public static IReadOnlyList<CurrencyRate> ParseBnm(string xml, DateOnly date) =>
        XDocument.Parse(xml).Root!.Elements("Valute").Select(v => new CurrencyRate(
                (string)v.Element("CharCode")!, date,
                decimal.Parse(((string)v.Element("Value")!).Trim(), CultureInfo.InvariantCulture),
                int.Parse(((string)v.Element("Nominal")!).Trim(), CultureInfo.InvariantCulture), "BNM"))
            .ToList();

    public async Task<int> ImportBnmAsync(DateOnly date, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditCurrencyRates);
        var client = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        string xml;
        try { xml = await client.GetStringAsync(string.Format(CultureInfo.InvariantCulture, BnmUrl, date), ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        { throw new DomainException($"Nu s-a putut descărca cursul BNM: {e.Message}"); }
        var rates = ParseBnm(xml, date);
        if (rates.Count == 0) throw new DomainException($"BNM nu a publicat cursuri pentru {date:dd.MM.yyyy}.");
        return await db.InTransactionAsync(async (c, tx) =>
        {
            var known = (await c.QueryAsync<string>("select code from core.currency", transaction: tx)).ToHashSet();
            var saved = 0;
            foreach (var r in rates.Where(r => known.Contains(r.CurrencyCode))) { await Upsert(c, tx, r); saved++; }
            await Audit.WriteAsync(c, tx, session.User!.Id, null, "import_bnm", "currency_rate", date.ToString("yyyy-MM-dd"), null, new { saved }, session.ClientInfo);
            return saved;
        }, ct: ct);
    }
}
