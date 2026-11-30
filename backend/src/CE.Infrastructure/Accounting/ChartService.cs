using CE.Application;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Accounting;

public sealed class ChartService(Database db, AppSession session) : IChartService
{
    private sealed class Row
    {
        public Guid Id { get; set; }
        public Guid CompanyId { get; set; }
        public string Code { get; set; } = "";
        public Guid? ParentId { get; set; }
        public string? ParentCode { get; set; }
        public string NameRo { get; set; } = "";
        public string? NameRu { get; set; }
        public string Kind { get; set; } = "A";
        public bool IsCurrency { get; set; }
        public bool IsQuantity { get; set; }
        public bool IsOffBalance { get; set; }
        public bool IsGroup { get; set; }
        public bool IsActive { get; set; }
        public int RowVersion { get; set; }
        public string? Sc1 { get; set; }
        public string? Sc2 { get; set; }
        public string? Sc3 { get; set; }

        public Account ToAccount() => new()
        {
            Id = Id, CompanyId = CompanyId, Code = Code, ParentId = ParentId, ParentCode = ParentCode, NameRo = NameRo, NameRu = NameRu,
            Kind = Enum.Parse<AccountKind>(Kind), IsCurrency = IsCurrency, IsQuantity = IsQuantity, IsOffBalance = IsOffBalance,
            IsGroup = IsGroup, IsActive = IsActive, RowVersion = RowVersion, Subconto = [Sc1, Sc2, Sc3],
        };
    }

    internal const string SelectSql = """
        select a.id, a.company_id, a.code, a.parent_id, p.code as parent_code, a.name_ro, a.name_ru, a.kind, a.is_currency,
               a.is_quantity, a.is_off_balance, a.is_group, a.is_active, a.row_version,
               (select kind_code from acc.account_subconto s where s.account_id = a.id and s.position = 1) as sc1,
               (select kind_code from acc.account_subconto s where s.account_id = a.id and s.position = 2) as sc2,
               (select kind_code from acc.account_subconto s where s.account_id = a.id and s.position = 3) as sc3
          from acc.account a left join acc.account p on p.id = a.parent_id
        """;

    internal static async Task<List<Account>> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId) =>
        (await c.QueryAsync<Row>(SelectSql + " where a.company_id = @companyId order by a.sort_key", new { companyId }, tx))
        .Select(r => r.ToAccount()).ToList();

    public async Task<int> EnsureChartAsync(Guid companyId, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditChart);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var n = await c.ExecuteScalarAsync<int>("select acc.copy_chart_template(@companyId)", new { companyId }, tx);
            if (n > 0)
                await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "load_chart", "account", null, null, new { accounts = n }, session.ClientInfo);
            return n;
        }, ct: ct);
    }

    public async Task<IReadOnlyList<Account>> ListAsync(Guid companyId, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadAsync(c, null, companyId);
    }

    public async Task<Account> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var r = await c.QuerySingleOrDefaultAsync<Row>(SelectSql + " where a.company_id=@companyId and a.id=@id", new { companyId, id })
                ?? throw new NotFoundException("Contul");
        return r.ToAccount();
    }

    public async Task<Account?> FindByCodeAsync(Guid companyId, string code, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var r = await c.QuerySingleOrDefaultAsync<Row>(SelectSql + " where a.company_id=@companyId and a.code=@code", new { companyId, code = code.Trim() });
        return r?.ToAccount();
    }

    public async Task<IReadOnlyList<SubcontoKind>> SubcontoKindsAsync(CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        return (await c.QueryAsync<SubcontoKind>("select code, name_ro, name_1c from acc.subconto_kind order by sort")).AsList();
    }

    private static Task<bool> HasEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id) =>
        c.ExecuteScalarAsync<bool>("""
            select exists(select 1 from acc.entry where debit_account_id=@id or credit_account_id=@id)
                or exists(select 1 from doc.manual_operation_line where debit_account_id=@id or credit_account_id=@id)
            """, new { id }, tx);

    public async Task<Account> SaveAsync(Account account, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditChart);
        var a = account.Clone();
        var errors = a.Validate().ToList();
        if (errors.Count > 0) throw new ValidationException(errors);
        var user = session.RequireUser();
        try
        {
            return await db.InTransactionAsync(async (c, tx) =>
            {
                await Access.EnsureCompanyAsync(session, c, tx, a.CompanyId);
                if (a.IsNew)
                {
                    var parentCode = Account.ParentCodeOf(a.Code);
                    Guid? parentId = null;
                    if (parentCode is not null)
                    {
                        var parent = await c.QuerySingleOrDefaultAsync<(Guid Id, bool IsGroup)>(
                            "select id, is_group from acc.account where company_id=@CompanyId and code=@parentCode for update",
                            new { a.CompanyId, parentCode }, tx);
                        if (parent.Id == Guid.Empty) throw new ValidationException([$"Contul părinte {parentCode} nu există."]);
                        if (!parent.IsGroup)
                        {
                            if (await HasEntriesAsync(c, tx, parent.Id))
                                throw new ValidationException([$"Contul {parentCode} are deja înregistrări; nu i se pot adăuga subconturi."]);
                            await c.ExecuteAsync("update acc.account set is_group=true, updated_at=now(), row_version=row_version+1 where id=@id",
                                new { id = parent.Id }, tx);
                        }
                        parentId = parent.Id;
                    }
                    a.Id = Ids.New();
                    a.ParentId = parentId;
                    await c.ExecuteAsync("""
                        insert into acc.account (id, company_id, code, parent_id, name_ro, name_ru, kind, is_currency, is_quantity,
                                                 is_off_balance, is_group, is_active, sort_key)
                        values (@Id, @CompanyId, @Code, @ParentId, @NameRo, @NameRu, @kind, @IsCurrency, @IsQuantity,
                                @IsOffBalance, @IsGroup, @IsActive, @sortKey)
                        """, new { a.Id, a.CompanyId, a.Code, a.ParentId, a.NameRo, a.NameRu, kind = a.Kind.ToString(), a.IsCurrency,
                                   a.IsQuantity, a.IsOffBalance, a.IsGroup, a.IsActive, sortKey = Account.SortKey(a.Code) }, tx);
                    await WriteSubcontoAsync(c, tx, a);
                    await Audit.WriteAsync(c, tx, user.Id, a.CompanyId, "create", "account", a.Id.ToString(), null, a, session.ClientInfo);
                    a.RowVersion = 1;
                    return a;
                }

                var old = (await c.QuerySingleOrDefaultAsync<Row>(SelectSql + " where a.id=@Id and a.company_id=@CompanyId for update of a", a, tx))?.ToAccount()
                          ?? throw new NotFoundException("Contul");
                if (old.RowVersion != a.RowVersion) throw new ConcurrencyException("Contul");
                if (old.Code != a.Code) throw new ValidationException(["Codul unui cont existent nu se modifică; creați un cont nou."]);
                var structural = old.Kind != a.Kind || old.IsCurrency != a.IsCurrency || old.IsQuantity != a.IsQuantity
                                 || old.IsOffBalance != a.IsOffBalance || !old.Subconto.SequenceEqual(a.Subconto) || old.IsGroup != a.IsGroup;
                if (structural)
                {
                    if (await HasEntriesAsync(c, tx, a.Id))
                        throw new ValidationException(["Contul are înregistrări: se pot modifica doar denumirea și starea activ/inactiv."]);
                    if (old.IsGroup && !a.IsGroup &&
                        await c.ExecuteScalarAsync<bool>("select exists(select 1 from acc.account where parent_id=@Id)", a, tx))
                        throw new ValidationException(["Contul are subconturi și trebuie să rămână cont-grup."]);
                }
                await c.ExecuteAsync("""
                    update acc.account set name_ro=@NameRo, name_ru=@NameRu, kind=@kind, is_currency=@IsCurrency, is_quantity=@IsQuantity,
                           is_off_balance=@IsOffBalance, is_group=@IsGroup, is_active=@IsActive, updated_at=now(), row_version=row_version+1
                     where id=@Id
                    """, new { a.Id, a.NameRo, a.NameRu, kind = a.Kind.ToString(), a.IsCurrency, a.IsQuantity, a.IsOffBalance, a.IsGroup, a.IsActive }, tx);
                if (!old.Subconto.SequenceEqual(a.Subconto)) await WriteSubcontoAsync(c, tx, a);
                await Audit.WriteAsync(c, tx, user.Id, a.CompanyId, "update", "account", a.Id.ToString(), old, a, session.ClientInfo);
                a.ParentId = old.ParentId;
                a.ParentCode = old.ParentCode;
                a.RowVersion = old.RowVersion + 1;
                return a;
            }, ct: ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new ValidationException([$"Contul {a.Code} există deja."]);
        }
    }

    private static async Task WriteSubcontoAsync(NpgsqlConnection c, NpgsqlTransaction tx, Account a)
    {
        await c.ExecuteAsync("delete from acc.account_subconto where account_id=@Id", a, tx);
        for (var i = 0; i < 3; i++)
            if (a.Subconto[i] is { } k)
                await c.ExecuteAsync("insert into acc.account_subconto (account_id, position, kind_code) values (@id, @pos, @k)",
                    new { id = a.Id, pos = (short)(i + 1), k }, tx);
    }
}
