using CE.Infrastructure.Services;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Periods;

namespace CE.Tests;

[Collection("pg")]
public class PeriodTests(PostgresFixture pg)
{
    private static DateOnly M(int y, int m) => new(y, m, 1);

    [Fact]
    public async Task Close_and_reopen_keep_a_monotonic_boundary()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var co = await new CompanyService(t.Db, s).SaveAsync(new Company { Name = "P SRL" });
        var p = new PeriodService(t.Db, s);

        Assert.Null(await p.ClosedThroughAsync(co.Id));
        Assert.False(await p.IsClosedAsync(co.Id, new DateOnly(2025, 3, 15)));

        await p.CloseThroughAsync(co.Id, new DateOnly(2025, 3, 20));   // orice zi din lună
        Assert.Equal(M(2025, 3), await p.ClosedThroughAsync(co.Id));
        Assert.True(await p.IsClosedAsync(co.Id, new DateOnly(2024, 11, 5)));   // lunile anterioare sunt închise automat
        Assert.True(await p.IsClosedAsync(co.Id, new DateOnly(2025, 3, 31)));
        Assert.False(await p.IsClosedAsync(co.Id, new DateOnly(2025, 4, 1)));
        await Assert.ThrowsAsync<DomainException>(() => p.CloseThroughAsync(co.Id, M(2025, 2)));

        await p.CloseThroughAsync(co.Id, M(2025, 9));
        await p.ReopenFromAsync(co.Id, M(2025, 6));
        Assert.Equal(M(2025, 5), await p.ClosedThroughAsync(co.Id));
        Assert.True(await p.IsClosedAsync(co.Id, new DateOnly(2025, 4, 10)));
        Assert.False(await p.IsClosedAsync(co.Id, new DateOnly(2025, 6, 1)));
        Assert.False(await p.IsClosedAsync(co.Id, new DateOnly(2025, 9, 1)));
        await Assert.ThrowsAsync<DomainException>(() => p.ReopenFromAsync(co.Id, M(2025, 7)));

        var year = await p.ListYearAsync(co.Id, 2025);
        Assert.Equal(12, year.Count);
        Assert.Equal(5, year.Count(x => x.Status == PeriodStatus.Closed));
    }

    [Fact]
    public async Task Accountant_cannot_close_periods()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var admin = await t.SessionAsync();
        var co = await new CompanyService(t.Db, admin).SaveAsync(new Company { Name = "P SRL" });
        var acc = await t.SessionAsync(Permissions.Roles.Accountant);
        await t.GrantAsync(admin, acc, co.Id);
        await Assert.ThrowsAsync<AccessDeniedException>(() => new PeriodService(t.Db, acc).CloseThroughAsync(co.Id, M(2025, 1)));

        var chief = await t.SessionAsync(Permissions.Roles.Chief);
        await t.GrantAsync(admin, chief, co.Id);
        await new PeriodService(t.Db, chief).CloseThroughAsync(co.Id, M(2025, 1));
        Assert.True(await new PeriodService(t.Db, acc).IsClosedAsync(co.Id, M(2025, 1)));
    }
}
