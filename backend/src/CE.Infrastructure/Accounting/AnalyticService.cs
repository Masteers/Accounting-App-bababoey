using CE.Application;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Accounting;

/// <summary>Obiecte analitice (valori de subconto) — nomenclator universal până la nomenclatoarele specializate (Etapa 3).</summary>
public sealed class AnalyticService(Database db, AppSession session) : IAnalyticService
{
    private const string Columns = "id, kind_code, code, name, is_marked_deleted, row_version";

    public async Task<IReadOnlyList<AnalyticItem>> ListAsync(Guid companyId, string kindCode, bool includeMarkedDeleted, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (await c.QueryAsync<AnalyticItem>($"""
            select {Columns} from ref.analytic
             where company_id=@companyId and kind_code=@kindCode and (@all or not is_marked_deleted)
             order by lower(name), code
            """, new { companyId, kindCode, all = includeMarkedDeleted })).AsList();
    }

    public async Task<IReadOnlyDictionary<Guid, AnalyticItem>> GetManyAsync(Guid companyId, IEnumerable<Guid> ids, CancellationToken ct = default)
    {
        var arr = ids.Distinct().ToArray();
        if (arr.Length == 0) return new Dictionary<Guid, AnalyticItem>();
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (await c.QueryAsync<AnalyticItem>($"select {Columns} from ref.analytic where company_id=@companyId and id = any(@arr)",
            new { companyId, arr })).ToDictionary(x => x.Id);
    }

    public async Task<AnalyticItem> SaveAsync(Guid companyId, AnalyticItem item, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditAnalytics);
        var user = session.RequireUser();
        var x = new AnalyticItem
        {
            Id = item.Id, KindCode = item.KindCode, Code = item.Code.Trim(), Name = item.Name.Trim(),
            IsMarkedDeleted = item.IsMarkedDeleted, RowVersion = item.RowVersion,
        };
        if (x.Name.Length == 0) throw new ValidationException(["Denumirea este obligatorie."]);
        try
        {
            return await db.InTransactionAsync(async (c, tx) =>
            {
                await Access.EnsureCompanyAsync(session, c, tx, companyId);
                if (x.IsNew)
                {
                    if (!await c.ExecuteScalarAsync<bool>("select exists(select 1 from acc.subconto_kind where code=@KindCode)", x, tx))
                        throw new ValidationException([$"Tip de subconto necunoscut: {x.KindCode}."]);
                    if (x.Code.Length == 0) x.Code = await NextCodeAsync(c, tx, companyId, x.KindCode);
                    x.Id = Ids.New();
                    await c.ExecuteAsync("""
                        insert into ref.analytic (id, company_id, kind_code, code, name) values (@Id, @companyId, @KindCode, @Code, @Name)
                        """, new { x.Id, companyId, x.KindCode, x.Code, x.Name }, tx);
                    await Audit.WriteAsync(c, tx, user.Id, companyId, "create", "analytic", x.Id.ToString(), null, x, session.ClientInfo);
                    x.RowVersion = 1;
                    return x;
                }
                if (x.Code.Length == 0) throw new ValidationException(["Codul este obligatoriu."]);
                var n = await c.ExecuteAsync("""
                    update ref.analytic set code=@Code, name=@Name, row_version=row_version+1
                     where id=@Id and company_id=@companyId and row_version=@RowVersion
                    """, new { x.Id, companyId, x.Code, x.Name, x.RowVersion }, tx);
                if (n == 0) throw new ConcurrencyException("Obiectul analitic");
                await Audit.WriteAsync(c, tx, user.Id, companyId, "update", "analytic", x.Id.ToString(), null, x, session.ClientInfo);
                x.RowVersion++;
                return x;
            }, ct: ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new ValidationException([$"Codul {x.Code} este deja folosit pentru acest tip."]);
        }
    }

    /// <summary>Următorul cod numeric liber pentru tipul dat (00001, 00002…), sub blocare pe (firmă, tip).</summary>
    internal static async Task<string> NextCodeAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, string kind)
    {
        await c.ExecuteAsync("select pg_advisory_xact_lock(hashtextextended('analytic:' || @companyId::text || @kind, 0))",
            new { companyId, kind }, tx);
        var next = await c.ExecuteScalarAsync<long>("""
            select coalesce(max(code::bigint), 0) + 1 from ref.analytic
             where company_id=@companyId and kind_code=@kind and code ~ '^[0-9]{1,15}$'
            """, new { companyId, kind }, tx);
        return next.ToString().PadLeft(5, '0');
    }

    public async Task SetMarkedDeletedAsync(Guid companyId, Guid id, bool marked, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditAnalytics);
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await c.ExecuteAsync("update ref.analytic set is_marked_deleted=@marked, row_version=row_version+1 where id=@id and company_id=@companyId",
                new { id, companyId, marked }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, marked ? "mark_delete" : "unmark_delete", "analytic", id.ToString(),
                null, null, session.ClientInfo);
        }, ct);
    }
}
