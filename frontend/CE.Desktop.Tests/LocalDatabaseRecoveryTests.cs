using CE.Desktop.Services;
using Npgsql;
using Xunit;

namespace CE.Desktop.Tests;

/// <summary>
/// Baza locală există, dar setările ei s-au pierdut: SetupAsync trebuie să refacă accesul fără să piardă datele.
/// Rulează doar cu CE_PGBIN (dosarul pgsql\bin al pachetului Windows).
/// </summary>
public class LocalDatabaseRecoveryTests
{
    [Fact]
    public async Task Existing_cluster_without_settings_is_recovered_and_keeps_data()
    {
        var bin = Environment.GetEnvironmentVariable("CE_PGBIN");
        if (string.IsNullOrEmpty(bin)) return;
        var root = Path.Combine(Path.GetTempPath(), "ce_recover_" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("CE_PGDATA", Path.Combine(root, "pgdata"));
        try
        {
            // prima configurare: baza nouă, un tabel cu date
            var first = await LocalDatabase.SetupAsync();
            await using (var c = new NpgsqlConnection(first))
            {
                await c.OpenAsync();
                await new NpgsqlCommand("create table marker(v text); insert into marker values ('date-pastrate')", c).ExecuteNonQueryAsync();
            }
            LocalDatabase.Stop();
            var hbaBefore = await File.ReadAllTextAsync(Path.Combine(root, "pgdata", "pg_hba.conf"));

            // setările (parola) pierdute: o nouă configurare refolosește clusterul
            var second = await LocalDatabase.SetupAsync();
            Assert.NotEqual(new NpgsqlConnectionStringBuilder(first).Password, new NpgsqlConnectionStringBuilder(second).Password);
            Assert.Equal(new NpgsqlConnectionStringBuilder(first).Port, new NpgsqlConnectionStringBuilder(second).Port);
            await using (var c = new NpgsqlConnection(second))
            {
                await c.OpenAsync();
                Assert.Equal("date-pastrate", await new NpgsqlCommand("select v from marker", c).ExecuteScalarAsync());
            }
            // autentificarea cu parolă este din nou obligatorie
            Assert.Equal(hbaBefore, await File.ReadAllTextAsync(Path.Combine(root, "pgdata", "pg_hba.conf")));
            await using (var wrong = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(second) { Password = "gresit" }.ConnectionString))
                await Assert.ThrowsAsync<PostgresException>(() => wrong.OpenAsync());
        }
        finally
        {
            LocalDatabase.Stop();
            Environment.SetEnvironmentVariable("CE_PGDATA", null);
            try { Directory.Delete(root, true); } catch { }
        }
    }
}
