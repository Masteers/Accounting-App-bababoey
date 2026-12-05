using CE.Application;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Common;
using CE.Platform.Security;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CE.Tests;

/// <summary>
/// Un container PostgreSQL pentru toată suita; fiecare test primește o bază de date nouă, migrată.
/// Fără Docker: variabila CE_TEST_PG (șir de conexiune la un server PostgreSQL de test, cu drept de CREATE DATABASE) înlocuiește containerul.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private static readonly string? External = Environment.GetEnvironmentVariable("CE_TEST_PG");
    private readonly PostgreSqlContainer? _container = External is { Length: > 0 } ? null : new PostgreSqlBuilder("postgres:17-alpine").Build();

    public Task InitializeAsync() => _container?.StartAsync() ?? Task.CompletedTask;
    public Task DisposeAsync() => _container?.DisposeAsync().AsTask() ?? Task.CompletedTask;

    private string ServerConnectionString => _container?.GetConnectionString() ?? External!;

    public async Task<TestDb> CreateDatabaseAsync(bool migrate = true)
    {
        var name = "t_" + Guid.NewGuid().ToString("N");
        await using (var c = new NpgsqlConnection(ServerConnectionString))
        {
            await c.OpenAsync();
            await using var cmd = new NpgsqlCommand($"create database {name}", c);
            await cmd.ExecuteNonQueryAsync();
        }
        var cs = new NpgsqlConnectionStringBuilder(ServerConnectionString) { Database = name }.ConnectionString;
        var db = new Database(cs);
        if (migrate) await new MigrationRunner(db).MigrateAsync();
        return new TestDb(db, cs);
    }
}

[CollectionDefinition("pg")]
public sealed class PgCollection : ICollectionFixture<PostgresFixture>;

public sealed class TestDb(Database db, string connectionString) : IAsyncDisposable
{
    public Database Db { get; } = db;
    public string ConnectionString { get; } = connectionString;

    /// <summary>Sesiune cu un utilizator nou cu rolurile date (primul utilizator creat este administratorul inițial).</summary>
    public async Task<AppSession> SessionAsync(params string[] roles)
    {
        var bootstrap = new AppSession();
        var users = new UserService(Db, bootstrap);
        AppUser admin;
        if (!await users.AnyUsersAsync())
            admin = await users.CreateInitialAdministratorAsync("admin", "Administrator", "parola123");
        else
            admin = (await users.AuthenticateAsync("admin", "parola123"))!;
        bootstrap.SignIn(admin);
        if (roles.Length == 0 || roles is [Permissions.Roles.Admin]) return bootstrap;

        var login = "u" + Guid.NewGuid().ToString("N")[..8];
        await users.SaveAsync(new AppUser { Login = login, FullName = "Test " + login, Roles = [.. roles] }, "parola123");
        var s = new AppSession();
        s.SignIn((await users.AuthenticateAsync(login, "parola123"))!);
        return s;
    }

    /// <summary>Acordă utilizatorului din sesiune acces la firmă (ca administrator).</summary>
    public async Task GrantAsync(AppSession adminSession, AppSession userSession, Guid companyId)
    {
        var users = new UserService(Db, adminSession);
        var u = await users.GetAsync(userSession.User!.Id);
        u.CompanyIds.Add(companyId);
        await users.SaveAsync(u, null);
        userSession.SignIn(await users.GetAsync(u.Id));
    }

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
