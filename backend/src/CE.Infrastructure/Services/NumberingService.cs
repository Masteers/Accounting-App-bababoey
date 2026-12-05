using CE.Application;
using CE.Infrastructure.Db;
using CE.Platform.Common;
using Dapper;

namespace CE.Infrastructure.Services;

public sealed class NumberingService(Database db, AppSession session) : INumberingService
{
    public async Task<string> NextAsync(Guid companyId, string docType, string prefix, int year, int width = 6, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(docType)) throw new DomainException("Tipul documentului este obligatoriu.");
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var n = await c.ExecuteScalarAsync<long>("select core.next_number(@companyId, @docType, @prefix, @year)",
                new { companyId, docType, prefix = prefix ?? "", year }, tx);
            return (prefix ?? "") + n.ToString().PadLeft(width, '0');
        }, ct: ct);
    }
}
