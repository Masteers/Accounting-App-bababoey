using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Catalogs;

/// <summary>
/// Nomenclatoare generice după descriere (CatalogRegistry). Numele tabelelor și coloanelor provin exclusiv din
/// descrierile declarate în cod, niciodată din datele utilizatorului.
/// </summary>
public sealed class CatalogService(Database db, AppSession session) : ICatalogService
{
    private static string Select(CatalogDef def) =>
        "select a.id, a.kind_code, a.code, a.name, a.is_marked_deleted, a.row_version" +
        string.Concat(def.Fields.Select(f => $", t.{f.Column} as f_{f.Column}")) +
        " from ref.analytic a" + (def.Table is null ? "" : $" left join {def.Table} t on t.id = a.id");

    private static CatalogItem Map(CatalogDef def, IDictionary<string, object> row)
    {
        var item = new CatalogItem
        {
            Base = new AnalyticItem
            {
                Id = (Guid)row["id"], KindCode = (string)row["kind_code"], Code = (string)row["code"], Name = (string)row["name"],
                IsMarkedDeleted = (bool)row["is_marked_deleted"], RowVersion = (int)row["row_version"],
            },
        };
        foreach (var f in def.Fields)
        {
            var v = row["f_" + f.Column];
            item[f.Column] = v switch
            {
                null => null,
                DateTime dt when f.Type == FieldType.Date => DateOnly.FromDateTime(dt),
                string s when f.Type == FieldType.Currency => s.Trim(),
                _ => v,
            };
        }
        return item;
    }

    public async Task<IReadOnlyList<CatalogItem>> ListAsync(Guid companyId, string kind, bool includeMarkedDeleted, CancellationToken ct = default)
    {
        var def = CatalogRegistry.Get(kind);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var rows = await c.QueryAsync(Select(def) + """
             where a.company_id=@companyId and a.kind_code=@kind and (@all or not a.is_marked_deleted)
             order by lower(a.name), a.code
            """, new { companyId, kind, all = includeMarkedDeleted });
        return rows.Select(r => Map(def, (IDictionary<string, object>)r)).ToList();
    }

    public async Task<CatalogItem> GetAsync(Guid companyId, string kind, Guid id, CancellationToken ct = default)
    {
        var def = CatalogRegistry.Get(kind);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var row = await c.QuerySingleOrDefaultAsync(Select(def) + " where a.company_id=@companyId and a.kind_code=@kind and a.id=@id",
            new { companyId, kind, id }) ?? throw new NotFoundException("Elementul");
        return Map(def, (IDictionary<string, object>)row);
    }

    public async Task<CatalogItem> SaveAsync(Guid companyId, string kind, CatalogItem item, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditAnalytics);
        var user = session.RequireUser();
        var def = CatalogRegistry.Get(kind);
        var x = new CatalogItem
        {
            Base = new AnalyticItem { Id = item.Base.Id, KindCode = kind, Code = item.Base.Code.Trim(), Name = item.Base.Name.Trim(), RowVersion = item.Base.RowVersion },
            Values = def.Fields.ToDictionary(f => f.Column, f => item.Values.GetValueOrDefault(f.Column)),
        };
        var errors = CatalogRegistry.Validate(def, x);
        if (errors.Count > 0) throw new ValidationException(errors);
        try
        {
            return await db.InTransactionAsync(async (c, tx) =>
            {
                await Access.EnsureCompanyAsync(session, c, tx, companyId);
                await SaveCoreAsync(c, tx, companyId, def, x, null);
                await Audit.WriteAsync(c, tx, user.Id, companyId, item.Base.IsNew ? "create" : "update", kind, x.Base.Id.ToString(), null,
                    new { x.Base.Code, x.Base.Name, x.Values }, session.ClientInfo);
                return x;
            }, ct: ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new ValidationException([$"Codul {x.Base.Code} este deja folosit în „{def.Title}”."]);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.CheckViolation)
        {
            throw new ValidationException([$"Valoare incorectă: {e.ConstraintName}."]);
        }
    }

    /// <summary>Scrie elementul în tranzacția dată (folosit și de importator). Actualizează Id, Code și RowVersion.</summary>
    internal static async Task SaveCoreAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, CatalogDef def, CatalogItem x, string? externalRef)
    {
        var b = x.Base;
        if (b.IsNew)
        {
            if (b.Code.Length == 0) b.Code = await AnalyticService.NextCodeAsync(c, tx, companyId, def.Kind);
            b.Id = b.Id == Guid.Empty ? Ids.New() : b.Id;
            await c.ExecuteAsync("""
                insert into ref.analytic (id, company_id, kind_code, code, name, is_marked_deleted, external_ref)
                values (@Id, @companyId, @kind, @Code, @Name, @IsMarkedDeleted, @externalRef)
                """, new { b.Id, companyId, kind = def.Kind, b.Code, b.Name, b.IsMarkedDeleted, externalRef }, tx);
            b.RowVersion = 1;
        }
        else
        {
            if (b.Code.Length == 0) throw new ValidationException(["Codul este obligatoriu."]);
            var n = await c.ExecuteAsync("""
                update ref.analytic set code=@Code, name=@Name, row_version=row_version+1
                 where id=@Id and company_id=@companyId and kind_code=@kind and row_version=@RowVersion
                """, new { b.Id, companyId, kind = def.Kind, b.Code, b.Name, b.RowVersion }, tx);
            if (n == 0) throw new ConcurrencyException(def.ItemTitle);
            b.RowVersion++;
        }
        if (def.Table is null || def.Fields.Count == 0) return;

        var p = new DynamicParameters();
        p.Add("id", b.Id);
        foreach (var f in def.Fields) p.Add("f_" + f.Column, x[f.Column] ?? f.Default);
        var cols = string.Join(", ", def.Fields.Select(f => f.Column));
        var vals = string.Join(", ", def.Fields.Select(f => "@f_" + f.Column));
        var set = string.Join(", ", def.Fields.Select(f => $"{f.Column} = excluded.{f.Column}"));
        await c.ExecuteAsync($"insert into {def.Table} (id, {cols}) values (@id, {vals}) on conflict (id) do update set {set}", p, tx);
        foreach (var f in def.Fields) x[f.Column] ??= f.Default;
    }
}
