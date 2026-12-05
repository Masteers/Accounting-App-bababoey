using CE.Application;
using CE.Platform.Common;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Services;

internal static class Access
{
    /// <summary>Verifică dacă utilizatorul curent are acces la firmă (administratorul are acces la toate).</summary>
    public static async Task EnsureCompanyAsync(AppSession session, NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId)
    {
        var user = session.RequireUser();
        if (user.IsAdmin)
        {
            if (!await c.ExecuteScalarAsync<bool>("select exists(select 1 from core.company where id=@companyId)", new { companyId }, tx))
                throw new NotFoundException("Firma");
            return;
        }
        var ok = await c.ExecuteScalarAsync<bool>(
            "select exists(select 1 from core.user_company where user_id=@u and company_id=@companyId)",
            new { u = user.Id, companyId }, tx);
        if (!ok) throw new DomainException("Nu aveți acces la această firmă.");
    }

    public static bool IsUniqueViolation(PostgresException e, string constraint) =>
        e.SqlState == PostgresErrorCodes.UniqueViolation && e.ConstraintName == constraint;
}
