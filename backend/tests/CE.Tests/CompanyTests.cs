using CE.Infrastructure.Services;
using CE.Platform.Common;
using CE.Platform.Companies;
using Dapper;

namespace CE.Tests;

[Collection("pg")]
public class CompanyTests(PostgresFixture pg)
{
    private static Company Sample(string fiscal = "1003600012345") => new()
    {
        Name = "  Test SRL ", LegalForm = "SRL", FiscalCode = fiscal, VatCode = "0201234", IsVatPayer = true,
        LegalAddress = "mun. Chișinău", FunctionalCurrency = "mdl",
    };

    [Fact]
    public async Task Create_update_and_audit()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var svc = new CompanyService(t.Db, s);

        var created = await svc.SaveAsync(Sample());
        Assert.Equal("Test SRL", created.Name);
        Assert.Equal("MDL", created.FunctionalCurrency);
        Assert.Equal(1, created.RowVersion);

        var loaded = await svc.GetAsync(created.Id);
        loaded.Phone = "022 000 000";
        var updated = await svc.SaveAsync(loaded);
        Assert.Equal(2, updated.RowVersion);
        Assert.Equal("022 000 000", (await svc.GetAsync(created.Id)).Phone);

        await using var c = await t.Db.OpenAsync();
        var actions = (await c.QueryAsync<string>(
            "select action from audit.log where object_type='company' and object_id=@id order by id", new { id = created.Id.ToString() })).ToList();
        Assert.Equal(["create", "update"], actions);
    }

    [Fact]
    public async Task Stale_row_version_is_rejected()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var svc = new CompanyService(t.Db, await t.SessionAsync());
        var c1 = await svc.SaveAsync(Sample());
        var a = await svc.GetAsync(c1.Id);
        var b = await svc.GetAsync(c1.Id);
        a.Phone = "1"; await svc.SaveAsync(a);
        b.Phone = "2";
        await Assert.ThrowsAsync<ConcurrencyException>(() => svc.SaveAsync(b));
    }

    [Fact]
    public async Task Validation_and_duplicate_fiscal_code()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var svc = new CompanyService(t.Db, await t.SessionAsync());
        var bad = Sample(); bad.Name = " "; bad.FiscalCode = "12AB"; bad.VatCode = null;
        var ex = await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(bad));
        Assert.Equal(3, ex.Errors.Count);

        var first = await svc.SaveAsync(Sample());
        await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(Sample()));

        // după marcarea pentru ștergere codul fiscal poate fi refolosit; restabilirea primei firme e refuzată
        await svc.SetMarkedDeletedAsync(first.Id, true);
        await svc.SaveAsync(Sample());
        await Assert.ThrowsAsync<ValidationException>(() => svc.SetMarkedDeletedAsync(first.Id, false));
        Assert.Single(await svc.ListAsync(includeMarkedDeleted: false));
        Assert.Equal(2, (await svc.ListAsync(includeMarkedDeleted: true)).Count);
    }

    [Fact]
    public async Task Non_admin_sees_only_granted_companies_and_operator_cannot_edit()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var admin = await t.SessionAsync();
        var adminSvc = new CompanyService(t.Db, admin);
        var a = await adminSvc.SaveAsync(Sample("1003600012346"));
        await adminSvc.SaveAsync(Sample("1003600012347"));

        var op = await t.SessionAsync(Permissions.Roles.Operator);
        var opSvc = new CompanyService(t.Db, op);
        Assert.Empty(await opSvc.ListAsync(false));
        await Assert.ThrowsAsync<DomainException>(() => opSvc.GetAsync(a.Id));

        await t.GrantAsync(admin, op, a.Id);
        Assert.Single(await opSvc.ListAsync(false));
        var loaded = await opSvc.GetAsync(a.Id);
        await Assert.ThrowsAsync<AccessDeniedException>(() => opSvc.SaveAsync(loaded));
    }

    [Fact]
    public async Task Periodic_settings_return_value_valid_at_date()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var co = await new CompanyService(t.Db, s).SaveAsync(Sample());
        var set = new CompanySettingService(t.Db, s);
        await set.SetAsync(co.Id, CompanySettingKeys.Director, new DateOnly(2024, 1, 1), "Director A");
        await set.SetAsync(co.Id, CompanySettingKeys.Director, new DateOnly(2025, 7, 1), "Director B");
        await set.SetAsync(co.Id, CompanySettingKeys.Director, new DateOnly(2025, 8, 1), "Director B"); // fără schimbare → ignorat

        Assert.Null(await set.GetAsync(co.Id, CompanySettingKeys.Director, new DateOnly(2023, 12, 31)));
        Assert.Equal("Director A", await set.GetAsync(co.Id, CompanySettingKeys.Director, new DateOnly(2025, 6, 30)));
        Assert.Equal("Director B", await set.GetAsync(co.Id, CompanySettingKeys.Director, new DateOnly(2025, 7, 1)));
        Assert.Equal(2, (await set.HistoryAsync(co.Id, CompanySettingKeys.Director)).Count);
    }
}
