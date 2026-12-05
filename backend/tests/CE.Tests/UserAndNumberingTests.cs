using CE.Application;
using CE.Infrastructure.Services;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Security;

namespace CE.Tests;

[Collection("pg")]
public class UserAndNumberingTests(PostgresFixture pg)
{
    [Fact]
    public async Task Initial_admin_only_once_and_login()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var users = new UserService(t.Db, new AppSession());
        Assert.False(await users.AnyUsersAsync());
        await users.CreateInitialAdministratorAsync("admin", "Admin", "parola123");
        await Assert.ThrowsAsync<DomainException>(() => users.CreateInitialAdministratorAsync("altul", "Altul", "parola123"));
        Assert.NotNull(await users.AuthenticateAsync("ADMIN", "parola123"));
        Assert.Null(await users.AuthenticateAsync("admin", "gresit"));
        Assert.Null(await users.AuthenticateAsync("nimeni", "parola123"));
    }

    [Fact]
    public async Task Last_admin_cannot_be_removed_and_logins_are_unique()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var users = new UserService(t.Db, s);
        var admin = await users.GetAsync(s.User!.Id);
        admin.Roles = [Permissions.Roles.Accountant];
        await Assert.ThrowsAsync<DomainException>(() => users.SaveAsync(admin, null));

        await users.SaveAsync(new AppUser { Login = "ana", FullName = "Ana", Roles = [Permissions.Roles.Operator] }, "parola123");
        await Assert.ThrowsAsync<ValidationException>(() =>
            users.SaveAsync(new AppUser { Login = "ANA", FullName = "Alta", Roles = [Permissions.Roles.Operator] }, "parola123"));

        var op = await t.SessionAsync(Permissions.Roles.Operator);
        await Assert.ThrowsAsync<AccessDeniedException>(() => new UserService(t.Db, op).ListAsync());
    }

    [Fact]
    public void Password_hash_roundtrip()
    {
        var h = PasswordHasher.Hash("secret!");
        Assert.True(PasswordHasher.Verify("secret!", h));
        Assert.False(PasswordHasher.Verify("Secret!", h));
        Assert.NotEqual(h, PasswordHasher.Hash("secret!"));
    }

    [Fact]
    public async Task Numbering_is_sequential_and_unique_under_concurrency()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var co = await new CompanyService(t.Db, s).SaveAsync(new Company { Name = "N SRL" });
        var n = new NumberingService(t.Db, s);
        Assert.Equal("FA-000001", await n.NextAsync(co.Id, "invoice", "FA-", 2025));
        Assert.Equal("FA-000002", await n.NextAsync(co.Id, "invoice", "FA-", 2025));
        Assert.Equal("FA-000001", await n.NextAsync(co.Id, "invoice", "FA-", 2026));  // numerotarea începe din nou în anul nou
        Assert.Equal("0001", await n.NextAsync(co.Id, "cash_in", "", 2025, width: 4));

        var many = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => n.NextAsync(co.Id, "bank", "", 2025)));
        Assert.Equal(40, many.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 40).Select(i => i.ToString("D6")), many.Order());
    }
}
