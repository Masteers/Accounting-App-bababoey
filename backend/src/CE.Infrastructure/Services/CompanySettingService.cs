using System.Text.Json;
using CE.Application;
using CE.Infrastructure.Db;
using CE.Platform.Common;
using Dapper;

namespace CE.Infrastructure.Services;

/// <summary>Setări periodice (analog constantelor periodice 1C): fiecare valoare are o dată de la care e valabilă.</summary>
public sealed class CompanySettingService(Database db, AppSession session) : ICompanySettingService
{
    public async Task<string?> GetAsync(Guid companyId, string key, DateOnly at, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var json = await c.ExecuteScalarAsync<string?>("""
            select value::text from core.company_setting
             where company_id=@companyId and key=@key and valid_from <= @at
             order by valid_from desc limit 1
            """, new { companyId, key, at });
        return Decode(json);
    }

    public async Task SetAsync(Guid companyId, string key, DateOnly validFrom, string? value, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditCompanies);
        var user = session.RequireUser();
        value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var current = Decode(await c.ExecuteScalarAsync<string?>("""
                select value::text from core.company_setting
                 where company_id=@companyId and key=@key and valid_from <= @validFrom
                 order by valid_from desc limit 1
                """, new { companyId, key, validFrom }, tx));
            if (current == value) return;  // nimic nou — nu creăm rânduri redundante
            await c.ExecuteAsync("""
                insert into core.company_setting (company_id, key, valid_from, value, changed_by)
                values (@companyId, @key, @validFrom, @json::jsonb, @uid)
                on conflict (company_id, key, valid_from)
                do update set value = excluded.value, changed_at = now(), changed_by = excluded.changed_by
                """, new { companyId, key, validFrom, json = JsonSerializer.Serialize(value), uid = user.Id }, tx);
            await Audit.WriteAsync(c, tx, user.Id, companyId, "set_setting", "company_setting", key,
                new { value = current }, new { value, valid_from = validFrom.ToString("yyyy-MM-dd") }, session.ClientInfo);
        }, ct);
    }

    public async Task<IReadOnlyList<(DateOnly ValidFrom, string? Value)>> HistoryAsync(Guid companyId, string key, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var rows = await c.QueryAsync<(DateOnly, string)>("""
            select valid_from, value::text from core.company_setting where company_id=@companyId and key=@key order by valid_from
            """, new { companyId, key });
        return rows.Select(r => (r.Item1, Decode(r.Item2))).ToList();
    }

    private static string? Decode(string? json) => json is null ? null : JsonSerializer.Deserialize<string?>(json);
}
