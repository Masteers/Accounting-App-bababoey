using CE.Infrastructure.Catalogs;
using CE.Platform.Catalogs;
using CE.Platform.Common;

namespace CE.Tests;

[Collection("pg")]
public class CatalogTests(PostgresFixture pg)
{
    [Fact]
    public async Task Counterparty_with_attributes_roundtrip_and_validation()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var svc = new CatalogService(t.Db, b.S);
        var p = new CatalogItem();
        p.Base.Name = "Partener Test SRL";
        p["fiscal_code"] = "1000000000002";
        p["iban"] = "MD00AG000000000000000000";
        p["legal_address"] = "  mun. Chișinău  ";
        var saved = await svc.SaveAsync(b.CompanyId, "counterparty", p);
        Assert.Equal("00001", saved.Base.Code);
        var loaded = await svc.GetAsync(b.CompanyId, "counterparty", saved.Base.Id);
        Assert.Equal("1000000000002", loaded["fiscal_code"]);
        Assert.Equal("mun. Chișinău", loaded["legal_address"]);
        Assert.Equal(true, loaded["is_resident"]);   // valoarea implicită

        loaded["fiscal_code"] = "12AB";
        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(b.CompanyId, "counterparty", loaded));
        Assert.Contains("Cod fiscal", ex.Errors[0]);

        // partenerul este și valoare de subconto: se poate folosi în înregistrări
        var cl = await b.Analytics.GetManyAsync(b.CompanyId, [saved.Base.Id]);
        Assert.Equal("Partener Test SRL", cl[saved.Base.Id].Name);
        await b.PostAsync(new DateOnly(2026, 5, 1), Books.L(b.A("221.1"), b.A("611.3"), 100, [saved.Base.Id]));

        var c = new CatalogItem();
        c.Base.Name = "Contract nr. 1";
        c["counterparty_id"] = saved.Base.Id;
        c["contract_date"] = new DateOnly(2026, 1, 15);
        c["currency_code"] = "EUR";
        var contract = await svc.SaveAsync(b.CompanyId, "contract", c);
        var list = await svc.ListAsync(b.CompanyId, "contract", false);
        Assert.Equal(new DateOnly(2026, 1, 15), Assert.Single(list)["contract_date"]);
        Assert.Equal("EUR", list[0]["currency_code"]);
        Assert.Equal(saved.Base.Id, list[0]["counterparty_id"]);

        var item = new CatalogItem();
        item.Base.Name = "Servicii contabile";
        item["item_kind"] = "service";
        item["vat_rate"] = 20m;
        item["price"] = 1500.5m;
        var it = await svc.SaveAsync(b.CompanyId, "item", item);
        Assert.Equal(20m, (await svc.GetAsync(b.CompanyId, "item", it.Base.Id))["vat_rate"]);
        _ = contract;
    }

    [Fact]
    public async Task Currency_rates_manual_and_bnm_parsing()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var svc = new CurrencyService(t.Db, s);
        Assert.Equal("MDL", (await svc.ListAsync())[0].Code);
        await svc.SetRateAsync(new CE.Application.CurrencyRate("EUR", new DateOnly(2026, 1, 10), 19.5m, 1, "manual"));
        await svc.SetRateAsync(new CE.Application.CurrencyRate("EUR", new DateOnly(2026, 1, 12), 19.7m, 1, "manual"));
        Assert.Equal(19.5m, (await svc.RateAtAsync("EUR", new DateOnly(2026, 1, 11)))!.Rate);
        Assert.Equal(19.7m, (await svc.RateAtAsync("EUR", new DateOnly(2026, 2, 1)))!.Rate);
        Assert.Null(await svc.RateAtAsync("EUR", new DateOnly(2026, 1, 1)));
        Assert.Equal(2, (await svc.RatesAsync("EUR", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31))).Count);
        await Assert.ThrowsAsync<ValidationException>(() => svc.SetRateAsync(new CE.Application.CurrencyRate("EUR", new DateOnly(2026, 1, 1), 0m, 1, "manual")));

        var xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <ValCurs Date="28.11.2026" name="Official exchange rate">
              <Valute ID="47"><NumCode>978</NumCode><CharCode>EUR</CharCode><Nominal>1</Nominal><Name>Euro</Name><Value>20.1312</Value></Valute>
              <Valute ID="1"><NumCode>392</NumCode><CharCode>JPY</CharCode><Nominal>100</Nominal><Name>Yen</Name><Value>11.9000</Value></Valute>
            </ValCurs>
            """;
        var parsed = CurrencyService.ParseBnm(xml, new DateOnly(2026, 11, 28));
        Assert.Equal(2, parsed.Count);
        Assert.Equal(20.1312m, parsed[0].Rate);
        Assert.Equal(100, parsed[1].Multiplier);
    }

    [Fact]
    public async Task Chart_names_have_diacritics()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        Assert.Equal("Cont auxiliar", b.Accounts["000"].NameRo);
        Assert.Equal("Venituri din vânzări", b.Accounts["611"].NameRo);
        Assert.Equal("Activități de bază", b.Accounts["811"].NameRo);
    }
}
