using CE.Infrastructure.Db;
using Dapper;
using Npgsql;

namespace CE.Tests;

[Collection("pg")]
public class MigrationTests(PostgresFixture pg)
{
    [Fact]
    public async Task Migrations_apply_once_and_are_idempotent()
    {
        await using var t = await pg.CreateDatabaseAsync(migrate: false);
        var runner = new MigrationRunner(t.Db);
        var first = await runner.MigrateAsync();
        var second = await runner.MigrateAsync();
        Assert.Contains("0001_core", first);
        Assert.Empty(second);
        await using var c = await t.Db.OpenAsync();
        Assert.Equal(6, await c.ExecuteScalarAsync<int>("select count(*) from core.currency"));
    }

    [Fact]
    public async Task Edited_migration_is_detected()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var tampered = MigrationRunner.Embedded()
            .Select(m => m with { Checksum = m.Id == "0001_core" ? "deadbeef" : m.Checksum }).ToList();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new MigrationRunner(t.Db).MigrateAsync(tampered));
        Assert.Contains("0001_core", ex.Message);
    }

    [Fact]
    public async Task Failed_migration_is_rolled_back()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var bad = MigrationRunner.Embedded().Append(new MigrationRunner.Migration("9999_bad",
            "create table core.should_not_exist(x int); select 1/0;", "x")).ToList();
        await Assert.ThrowsAsync<PostgresException>(() => new MigrationRunner(t.Db).MigrateAsync(bad));
        await using var c = await t.Db.OpenAsync();
        Assert.Null(await c.ExecuteScalarAsync<string?>("select to_regclass('core.should_not_exist')::text"));
        Assert.False(await c.ExecuteScalarAsync<bool>("select exists(select 1 from core.schema_migration where id='9999_bad')"));
    }

    [Fact]
    public async Task Audit_log_is_append_only()
    {
        await using var t = await pg.CreateDatabaseAsync();
        await t.SessionAsync(); // scrie cel puțin un rând de audit
        await using var c = await t.Db.OpenAsync();
        Assert.True(await c.ExecuteScalarAsync<long>("select count(*) from audit.log") > 0);
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("update audit.log set action='x'"));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("delete from audit.log"));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("truncate audit.log"));
    }
}
