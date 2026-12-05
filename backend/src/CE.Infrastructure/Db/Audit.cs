using System.Text.Json;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Db;

/// <summary>Scrie în audit.log în aceeași tranzacție cu modificarea auditată.</summary>
internal static class Audit
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static Task WriteAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid? userId, Guid? companyId,
        string action, string objectType, string? objectId, object? oldValue, object? newValue, string? clientInfo) =>
        c.ExecuteAsync("""
            insert into audit.log (user_id, company_id, action, object_type, object_id, old_value, new_value, client_info)
            values (@userId, @companyId, @action, @objectType, @objectId, @oldValue::jsonb, @newValue::jsonb, @clientInfo)
            """,
            new
            {
                userId, companyId, action, objectType, objectId,
                oldValue = oldValue is null ? null : JsonSerializer.Serialize(oldValue, Json),
                newValue = newValue is null ? null : JsonSerializer.Serialize(newValue, Json),
                clientInfo,
            }, tx);
}
