using System.Text.RegularExpressions;
using CE.Application;
using CE.Infrastructure.Db;
using CE.Platform.Common;
using CE.Platform.Security;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Services;

public sealed partial class UserService(Database db, AppSession session) : IUserService
{
    [GeneratedRegex("^[A-Za-z0-9._-]{2,64}$")]
    private static partial Regex LoginRegex();

    public async Task<bool> AnyUsersAsync(CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<bool>("select exists(select 1 from core.app_user)");
    }

    public async Task<AppUser> CreateInitialAdministratorAsync(string login, string fullName, string password, CancellationToken ct = default)
    {
        var user = new AppUser { Id = Ids.New(), Login = login.Trim(), FullName = fullName.Trim(), Roles = [Permissions.Roles.Admin] };
        var errors = ValidateUser(user).Concat(PasswordHasher.ValidateNew(password, password)).ToList();
        if (errors.Count > 0) throw new ValidationException(errors);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await c.ExecuteAsync("lock table core.app_user in exclusive mode", transaction: tx);
            if (await c.ExecuteScalarAsync<bool>("select exists(select 1 from core.app_user)", transaction: tx))
                throw new DomainException("Administratorul inițial a fost deja creat.");
            await InsertAsync(c, tx, user, PasswordHasher.Hash(password));
            await Audit.WriteAsync(c, tx, user.Id, null, "create_initial_admin", "app_user", user.Id.ToString(), null,
                new { user.Login, user.FullName, user.Roles }, session.ClientInfo);
            user.RowVersion = 1;
            return user;
        }, ct: ct);
    }

    public async Task<AppUser?> AuthenticateAsync(string login, string password, CancellationToken ct = default)
    {
        return await db.InTransactionAsync(async (c, tx) =>
        {
            var row = await c.QuerySingleOrDefaultAsync<(Guid Id, string Hash, bool IsActive)>(
                "select id, password_hash, is_active from core.app_user where lower(login)=lower(@login)", new { login = login.Trim() }, tx);
            var ok = row.Id != Guid.Empty && row.IsActive && PasswordHasher.Verify(password, row.Hash);
            await Audit.WriteAsync(c, tx, row.Id == Guid.Empty ? null : row.Id, null, ok ? "login" : "login_failed", "app_user",
                row.Id == Guid.Empty ? null : row.Id.ToString(), null, new { login = login.Trim() }, session.ClientInfo);
            return ok ? await LoadAsync(c, tx, row.Id) : null;
        }, ct: ct);
    }

    public async Task<AppUser?> FindActiveForCliAsync(string login, CancellationToken ct = default) =>
        await db.InTransactionAsync(async (c, tx) =>
        {
            var id = await c.ExecuteScalarAsync<Guid?>("select id from core.app_user where lower(login)=lower(@login) and is_active",
                new { login = login.Trim() }, tx);
            if (id is null) return null;
            await Audit.WriteAsync(c, tx, id, null, "login_cli", "app_user", id.ToString(), null, new { login }, "CLI " + session.ClientInfo);
            return await LoadAsync(c, tx, id.Value);
        }, ct: ct);

    public async Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken ct = default)
    {
        session.Demand(Permissions.ManageUsers);
        await using var c = await db.OpenAsync(ct);
        var ids = await c.QueryAsync<Guid>("select id from core.app_user order by lower(login)");
        var list = new List<AppUser>();
        foreach (var id in ids) list.Add(await LoadAsync(c, null, id));
        return list;
    }

    public async Task<AppUser> GetAsync(Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.ManageUsers);
        await using var c = await db.OpenAsync(ct);
        return await LoadAsync(c, null, id);
    }

    public async Task<AppUser> SaveAsync(AppUser user, string? newPassword, CancellationToken ct = default)
    {
        session.Demand(Permissions.ManageUsers);
        var actor = session.RequireUser();
        user.Login = user.Login.Trim();
        user.FullName = user.FullName.Trim();
        user.Roles = user.Roles.Distinct().ToList();
        user.CompanyIds = user.CompanyIds.Distinct().ToList();
        var errors = ValidateUser(user).ToList();
        if (user.IsNew && string.IsNullOrEmpty(newPassword)) errors.Add("Parola este obligatorie pentru un utilizator nou.");
        if (!string.IsNullOrEmpty(newPassword)) errors.AddRange(PasswordHasher.ValidateNew(newPassword, newPassword));
        if (errors.Count > 0) throw new ValidationException(errors);

        try
        {
            return await db.InTransactionAsync(async (c, tx) =>
            {
                await c.ExecuteAsync("lock table core.user_role in share row exclusive mode", transaction: tx);
                if (user.IsNew)
                {
                    user.Id = Ids.New();
                    await InsertAsync(c, tx, user, PasswordHasher.Hash(newPassword!));
                    await Audit.WriteAsync(c, tx, actor.Id, null, "create", "app_user", user.Id.ToString(), null,
                        new { user.Login, user.FullName, user.IsActive, user.Roles, user.CompanyIds }, session.ClientInfo);
                    user.RowVersion = 1;
                    return user;
                }

                var old = await LoadAsync(c, tx, user.Id, forUpdate: true);
                if (old.RowVersion != user.RowVersion) throw new ConcurrencyException("Utilizatorul");
                var stillAdmin = user.IsActive && user.IsAdmin;
                if (old.IsAdmin && old.IsActive && !stillAdmin)
                {
                    var otherAdmins = await c.ExecuteScalarAsync<int>("""
                        select count(*) from core.app_user u join core.user_role r on r.user_id=u.id
                         where r.role_code='admin' and u.is_active and u.id<>@Id
                        """, user, tx);
                    if (otherAdmins == 0) throw new DomainException("Nu se poate elimina ultimul administrator activ.");
                }
                await c.ExecuteAsync("""
                    update core.app_user set login=@Login, full_name=@FullName, is_active=@IsActive,
                           password_hash=coalesce(@hash, password_hash), updated_at=now(), row_version=row_version+1
                     where id=@Id;
                    delete from core.user_role where user_id=@Id;
                    delete from core.user_company where user_id=@Id;
                    """, new { user.Login, user.FullName, user.IsActive, user.Id,
                               hash = string.IsNullOrEmpty(newPassword) ? null : PasswordHasher.Hash(newPassword) }, tx);
                await InsertLinksAsync(c, tx, user);
                await Audit.WriteAsync(c, tx, actor.Id, null, "update", "app_user", user.Id.ToString(),
                    new { old.Login, old.FullName, old.IsActive, old.Roles, old.CompanyIds },
                    new { user.Login, user.FullName, user.IsActive, user.Roles, user.CompanyIds, password_changed = !string.IsNullOrEmpty(newPassword) },
                    session.ClientInfo);
                user.RowVersion = old.RowVersion + 1;
                return user;
            }, ct: ct);
        }
        catch (PostgresException e) when (Access.IsUniqueViolation(e, "ux_app_user_login"))
        {
            throw new ValidationException([$"Login-ul „{user.Login}” este deja folosit."]);
        }
    }

    private static IEnumerable<string> ValidateUser(AppUser u)
    {
        if (!LoginRegex().IsMatch(u.Login)) yield return "Login-ul trebuie să aibă 2–64 caractere: litere latine, cifre, „.”, „_”, „-”.";
        if (string.IsNullOrWhiteSpace(u.FullName)) yield return "Numele complet este obligatoriu.";
        if (u.Roles.Count == 0) yield return "Atribuiți cel puțin un rol.";
        foreach (var r in u.Roles.Where(r => Permissions.Roles.All.All(x => x.Code != r))) yield return $"Rol necunoscut: {r}.";
    }

    private static async Task InsertAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppUser u, string hash)
    {
        await c.ExecuteAsync("""
            insert into core.app_user (id, login, full_name, password_hash, is_active, row_version)
            values (@Id, @Login, @FullName, @hash, @IsActive, 1)
            """, new { u.Id, u.Login, u.FullName, hash, u.IsActive }, tx);
        await InsertLinksAsync(c, tx, u);
    }

    private static async Task InsertLinksAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppUser u)
    {
        foreach (var r in u.Roles)
            await c.ExecuteAsync("insert into core.user_role (user_id, role_code) values (@id, @r)", new { id = u.Id, r }, tx);
        foreach (var co in u.CompanyIds)
            await c.ExecuteAsync("insert into core.user_company (user_id, company_id) values (@id, @co)", new { id = u.Id, co }, tx);
    }

    private static async Task<AppUser> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid id, bool forUpdate = false)
    {
        var u = await c.QuerySingleOrDefaultAsync<AppUser>(
            "select id, login, full_name, is_active, row_version from core.app_user where id=@id" + (forUpdate ? " for update" : ""),
            new { id }, tx) ?? throw new NotFoundException("Utilizatorul");
        u.Roles = (await c.QueryAsync<string>("select role_code from core.user_role where user_id=@id order by role_code", new { id }, tx)).AsList();
        u.CompanyIds = (await c.QueryAsync<Guid>("select company_id from core.user_company where user_id=@id", new { id }, tx)).AsList();
        return u;
    }
}
