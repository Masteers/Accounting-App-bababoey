using CE.Application;
using CE.Infrastructure.Db;
using CE.Platform.Common;
using CE.Platform.Periods;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Services;

/// <summary>Perioade contabile cu graniță monotonă de închidere (D-015), analog „data interdicției editării” din 1C 7.7.</summary>
public sealed class PeriodService(Database db, AppSession session) : IPeriodService
{
    public async Task<IReadOnlyList<AccountingPeriod>> ListYearAsync(Guid companyId, int year, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var boundary = await c.ExecuteScalarAsync<DateOnly?>("select core.closed_through(@companyId)", new { companyId });
        var rows = (await c.QueryAsync<(DateOnly Period, DateTime ChangedAt, string? Login)>("""
                select p.period, p.changed_at, u.login
                  from core.accounting_period p left join core.app_user u on u.id = p.changed_by
                 where p.company_id=@companyId and extract(year from p.period) = @year
                """, new { companyId, year }))
            .ToDictionary(r => r.Period);
        return Enumerable.Range(1, 12).Select(m =>
        {
            var month = new DateOnly(year, m, 1);
            var status = boundary is { } b && month <= b ? PeriodStatus.Closed : PeriodStatus.Open;
            return rows.TryGetValue(month, out var r)
                ? new AccountingPeriod(month, status, new DateTimeOffset(DateTime.SpecifyKind(r.ChangedAt, DateTimeKind.Utc)), r.Login)
                : new AccountingPeriod(month, status, null, null);
        }).ToList();
    }

    public async Task<bool> IsClosedAsync(Guid companyId, DateOnly date, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<bool>("select core.is_period_closed(@companyId, @date)", new { companyId, date });
    }

    public async Task<DateOnly?> ClosedThroughAsync(Guid companyId, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<DateOnly?>("select core.closed_through(@companyId)", new { companyId });
    }

    public async Task CloseThroughAsync(Guid companyId, DateOnly month, CancellationToken ct = default)
    {
        session.Demand(Permissions.ClosePeriods);
        month = PeriodMath.MonthStart(month);
        var user = session.RequireUser();
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await LockAsync(c, tx, companyId);
            var boundary = await c.ExecuteScalarAsync<DateOnly?>("select core.closed_through(@companyId)", new { companyId }, tx);
            if (boundary is { } b && month <= b)
                throw new DomainException($"Luna {PeriodMath.Describe(month)} este deja închisă (închis până la {PeriodMath.Describe(b)} inclusiv).");
            await c.ExecuteAsync("""
                update core.accounting_period set status='closed', changed_at=now(), changed_by=@uid
                 where company_id=@companyId and period < @month and status='open';
                insert into core.accounting_period (company_id, period, status, changed_by)
                values (@companyId, @month, 'closed', @uid)
                on conflict (company_id, period) do update set status='closed', changed_at=now(), changed_by=excluded.changed_by;
                """, new { companyId, month, uid = user.Id }, tx);
            await Audit.WriteAsync(c, tx, user.Id, companyId, "close_period", "accounting_period", month.ToString("yyyy-MM"),
                new { closed_through = boundary?.ToString("yyyy-MM") }, new { closed_through = month.ToString("yyyy-MM") }, session.ClientInfo);
        }, ct);
    }

    public async Task ReopenFromAsync(Guid companyId, DateOnly month, CancellationToken ct = default)
    {
        session.Demand(Permissions.ReopenPeriods);
        month = PeriodMath.MonthStart(month);
        var user = session.RequireUser();
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await LockAsync(c, tx, companyId);
            var boundary = await c.ExecuteScalarAsync<DateOnly?>("select core.closed_through(@companyId)", new { companyId }, tx);
            if (boundary is not { } b || month > b)
                throw new DomainException($"Luna {PeriodMath.Describe(month)} este deja deschisă.");
            var previous = month.AddMonths(-1);
            await c.ExecuteAsync("""
                update core.accounting_period set status='open', changed_at=now(), changed_by=@uid
                 where company_id=@companyId and period >= @month and status='closed';
                -- lunile anterioare rămân închise: fixăm granița pe luna precedentă
                insert into core.accounting_period (company_id, period, status, changed_by)
                values (@companyId, @previous, 'closed', @uid)
                on conflict (company_id, period) do nothing;
                """, new { companyId, month, previous, uid = user.Id }, tx);
            await Audit.WriteAsync(c, tx, user.Id, companyId, "reopen_period", "accounting_period", month.ToString("yyyy-MM"),
                new { closed_through = b.ToString("yyyy-MM") }, new { closed_through = previous.ToString("yyyy-MM") }, session.ClientInfo);
        }, ct);
    }

    private static Task LockAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId) =>
        c.ExecuteAsync("select pg_advisory_xact_lock(hashtextextended('period:' || @id::text, 0))", new { id = companyId }, tx);
}
