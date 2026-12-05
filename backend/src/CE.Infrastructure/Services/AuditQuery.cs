using CE.Application;
using CE.Infrastructure.Db;
using Dapper;

namespace CE.Infrastructure.Services;

public sealed class AuditQuery(Database db, AppSession session) : IAuditQuery
{
    public async Task<IReadOnlyList<AuditEntry>> RecentAsync(Guid? companyId, int limit, CancellationToken ct = default)
    {
        session.RequireUser();
        // evenimentele globale (utilizatori, autentificări) și cele ale tuturor firmelor: doar administratorul
        if (companyId is null) session.Demand(CE.Platform.Common.Permissions.ManageUsers);
        await using var c = await db.OpenAsync(ct);
        if (companyId is { } id) await Access.EnsureCompanyAsync(session, c, null, id);
        var rows = await c.QueryAsync<(long Id, DateTime At, string? Login, string Action, string ObjectType, string? ObjectId, string? NewValue)>("""
            select l.id, l.at, u.login, l.action, l.object_type, l.object_id, l.new_value::text
              from audit.log l left join core.app_user u on u.id = l.user_id
             where (@companyId::uuid is null or l.company_id = @companyId)
             order by l.id desc limit @limit
            """, new { companyId, limit });
        return rows.Select(r => new AuditEntry(r.Id, new DateTimeOffset(DateTime.SpecifyKind(r.At, DateTimeKind.Utc)),
            r.Login, r.Action, r.ObjectType, r.ObjectId, r.NewValue)).ToList();
    }
}
