using CE.Desktop.Services;
using Npgsql;

namespace CE.Desktop.Tests;

/// <summary>
/// Baza locală inclusă (D-082), cu binarele PostgreSQL ale sistemului în locul dosarului „pgsql” al pachetului Windows:
/// prima configurare (initdb, parolă aleatoare, port liber, doar localhost), migrările, oprirea și repornirea.
/// Nu atinge setările utilizatorului (SetupAsync nu le salvează) și nici serverul de dezvoltare.
/// </summary>
public class LocalDatabaseTests
{
    private const string SystemBin = "/usr/lib/postgresql/17/bin";

    [Fact]
    public async Task Bundled_server_is_created_migrated_stopped_and_restarted()
    {
        if (!File.Exists(Path.Combine(SystemBin, "pg_ctl"))) return;   // fără PostgreSQL 17 local testul nu are ce verifica
        var data = Path.Combine(Path.GetTempPath(), "ce-localdb-" + Guid.NewGuid().ToString("N"), "pgdata");
        Environment.SetEnvironmentVariable("CE_PGBIN", SystemBin);
        Environment.SetEnvironmentVariable("CE_PGDATA", data);
        try
        {
            Assert.True(LocalDatabase.Available);
            var cs = await LocalDatabase.SetupAsync();
            var b = new NpgsqlConnectionStringBuilder(cs);
            Assert.Equal(("localhost", LocalDatabase.DatabaseName, LocalDatabase.UserName), (b.Host, b.Database, b.Username));
            Assert.True(b.Port >= 55432);
            Assert.Equal(36, b.Password!.Length);
            Assert.Contains("listen_addresses = 'localhost'", await File.ReadAllTextAsync(Path.Combine(data, "postgresql.conf")));
            Assert.DoesNotContain(Directory.GetFiles(Path.GetDirectoryName(data)!), f => f.EndsWith("initdb.pw"));   // parola nu rămâne pe disc

            await using (var s = new AppServices(cs, new ClientState())) await s.MigrateAsync();
            Assert.Contains($"port = {b.Port}", await File.ReadAllTextAsync(Path.Combine(data, "postgresql.conf")));   // portul fix din șirul de conexiune
            // setările pierdute peste aceleași date: SetupAsync reface accesul (parolă nouă, același port), datele rămân (RecoverAsync)
            var recovered = await LocalDatabase.SetupAsync();
            var rb = new NpgsqlConnectionStringBuilder(recovered);
            Assert.Equal((b.Port, LocalDatabase.DatabaseName), (rb.Port, rb.Database));
            Assert.NotEqual(b.Password, rb.Password);
            await using (var old = new NpgsqlConnection(cs)) await Assert.ThrowsAsync<PostgresException>(() => old.OpenAsync());   // parola veche nu mai merge
            cs = recovered;
            Assert.Contains("scram-sha-256", await File.ReadAllTextAsync(Path.Combine(data, "pg_hba.conf")));                     // pg_hba restaurat

            LocalDatabase.Stop();
            await Assert.ThrowsAnyAsync<Exception>(async () => { await using var c = new NpgsqlConnection(cs); await c.OpenAsync(); });
            await LocalDatabase.StartAsync(cs);
            await using (var c = new NpgsqlConnection(cs))
            {
                await c.OpenAsync();
                await using var cmd = new NpgsqlCommand("select count(*) from information_schema.schemata where schema_name in ('core','doc','tax')", c);
                Assert.Equal(3L, await cmd.ExecuteScalarAsync());
            }
            await using (var wrong = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(cs) { Password = "gresit" }.ConnectionString))
                await Assert.ThrowsAsync<PostgresException>(() => wrong.OpenAsync());                     // autentificare cu parolă (scram)
        }
        finally
        {
            LocalDatabase.Stop();
            Environment.SetEnvironmentVariable("CE_PGBIN", null);
            Environment.SetEnvironmentVariable("CE_PGDATA", null);
            try { Directory.Delete(Path.GetDirectoryName(data)!, true); } catch { }
        }
    }
}
