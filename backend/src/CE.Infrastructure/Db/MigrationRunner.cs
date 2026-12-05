using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Dapper;

namespace CE.Infrastructure.Db;

/// <summary>
/// Aplică scripturile din folderul /migrations (încorporate în assembly), în ordinea numelui.
/// Fiecare script rulează într-o tranzacție; suma de control se verifică la fiecare pornire,
/// astfel încât un script deja aplicat nu poate fi modificat pe ascuns.
/// </summary>
public sealed class MigrationRunner(Database db)
{
    private const long AdvisoryLockKey = 0x43455F4D4947; // "CE_MIG"

    public sealed record Migration(string Id, string Sql, string Checksum);

    public static IReadOnlyList<Migration> Embedded()
    {
        var asm = typeof(MigrationRunner).Assembly;
        return asm.GetManifestResourceNames()
            .Where(n => n.StartsWith("migrations.", StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n =>
            {
                using var s = asm.GetManifestResourceStream(n)!;
                using var r = new StreamReader(s, Encoding.UTF8);
                var sql = r.ReadToEnd().Replace("\r\n", "\n");
                return new Migration(n["migrations.".Length..^".sql".Length], sql, Sha256(sql));
            })
            .ToList();
    }

    /// <returns>Id-urile migrărilor aplicate acum.</returns>
    public async Task<IReadOnlyList<string>> MigrateAsync(IReadOnlyList<Migration>? migrations = null, CancellationToken ct = default)
    {
        migrations ??= Embedded();
        var applied = new List<string>();
        await using var conn = await db.OpenAsync(ct);
        await conn.ExecuteAsync("select pg_advisory_lock(@k)", new { k = AdvisoryLockKey });
        try
        {
            await conn.ExecuteAsync("""
                create schema if not exists core;
                create table if not exists core.schema_migration (
                    id text primary key, checksum text not null, applied_at timestamptz not null default now())
                """);
            var existing = (await conn.QueryAsync<(string Id, string Checksum)>(
                "select id, checksum from core.schema_migration")).ToDictionary(x => x.Id, x => x.Checksum);

            foreach (var m in migrations)
            {
                if (existing.TryGetValue(m.Id, out var sum))
                {
                    if (sum != m.Checksum)
                        throw new InvalidOperationException(
                            $"Migrarea {m.Id} a fost modificată după aplicare (checksum diferit). Creați o migrare nouă în loc să o editați.");
                    continue;
                }
                await using var tx = await conn.BeginTransactionAsync(ct);
                await conn.ExecuteAsync(m.Sql, transaction: tx);
                await conn.ExecuteAsync("insert into core.schema_migration (id, checksum) values (@Id, @Checksum)",
                    new { m.Id, m.Checksum }, tx);
                await tx.CommitAsync(ct);
                applied.Add(m.Id);
            }
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(@k)", new { k = AdvisoryLockKey });
        }
        return applied;
    }

    private static string Sha256(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
}
