using System.Text.Json;
using System.Text.Json.Nodes;
using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Infrastructure.Tax;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;

namespace CE.Infrastructure.Mcp;

/// <summary>
/// Server MCP propriu (Model Context Protocol, transport stdio, JSON-RPC 2.0) pentru inspectarea și diagnosticarea datelor contabile
/// cu instrumente AI (D-072, docs/MCP_SECURITY.md). Strict DOAR CITIRE: nu există instrumente de scriere; interogările directe rulează
/// într-o tranzacție READ ONLY; drepturile sunt ale utilizatorului indicat la pornire (--as), iar accesul pe firme se verifică la fiecare apel.
/// </summary>
public sealed class McpServer(Database db, AppSession session)
{
    public const string ProtocolVersion = "2025-06-18";
    // diacriticele rămân lizibile în răspunsuri (textul e conținut JSON, nu HTML)
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Tool(string Name, string Description, JsonObject Schema, Func<JsonObject, Task<object>> Run);

    private static JsonObject Schema(params (string Name, string Type, string Desc, bool Required)[] props)
    {
        var p = new JsonObject();
        foreach (var x in props) p[x.Name] = new JsonObject { ["type"] = x.Type, ["description"] = x.Desc };
        return new JsonObject
        {
            ["type"] = "object", ["properties"] = p,
            ["required"] = new JsonArray(props.Where(x => x.Required).Select(x => (JsonNode)JsonValue.Create(x.Name)!).ToArray()),
        };
    }

    private IReadOnlyList<Tool> Tools() =>
    [
        new("list_companies", "Firmele vizibile utilizatorului (id, denumire, cod fiscal, regim TVA, activă).", Schema(),
            async _ => await new CompanyService(db, session).ListAsync(false)),
        new("list_documents", "Documentele unei firme într-o perioadă, cu jurnalul în care sunt clasificate (achiziții, vânzări, bancă, casă, gestiune, operații, neclasificate).",
            Schema(("company_id", "string", "id-ul firmei", true), ("from", "string", "data de început yyyy-mm-dd", true), ("to", "string", "data de sfârșit yyyy-mm-dd", true),
                ("journal", "string", "opțional: purchases, sales, bank, cash, stock, operations, assets, payroll, unclassified", false)),
            async a =>
            {
                var list = await new DocumentJournal(db, session).ListAsync(G(a, "company_id"), D(a, "from"), D(a, "to"), null);
                var j = a["journal"]?.GetValue<string>();
                return list.Where(d => j is null || d.Journal == j).Select(d => new
                {
                    d.Id, date = d.DocDate.ToString("yyyy-MM-dd"), d.Number, d.Series, type = d.TypeName, d.Journal, d.Partner, d.Total, posted = d.IsPosted,
                    deleted = d.IsMarkedDeleted, reason = d.ClassifyReason,
                }).Take(2000).ToList();
            }),
        new("get_document", "Antetul unui document și înregistrările lui contabile (Dt, Ct, sumă, analitică).",
            Schema(("company_id", "string", "id-ul firmei", true), ("document_id", "string", "id-ul documentului", true)),
            async a => await ReadOnlyAsync(G(a, "company_id"), async c =>
            {
                var head = await c.QuerySingleOrDefaultAsync("""
                    select id, doc_type, source_type, number, doc_date, status, is_marked_deleted, total, comment, created_at from doc.document
                     where id=@id and company_id=@co
                    """, new { id = G(a, "document_id"), co = G(a, "company_id") }) ?? throw new NotFoundException("Documentul");
                var entries = await c.QueryAsync("""
                    select e.line_no, da.code as debit, ca.code as credit, e.amount, e.quantity, e.currency_code, e.currency_amount, e.content,
                           (select string_agg(x.name, ' / ') from ref.analytic x where x.id in (e.dt_sc1, e.dt_sc2, e.dt_sc3)) as debit_analytics,
                           (select string_agg(x.name, ' / ') from ref.analytic x where x.id in (e.ct_sc1, e.ct_sc2, e.ct_sc3)) as credit_analytics
                      from acc.entry e join acc.account da on da.id = e.debit_account_id join acc.account ca on ca.id = e.credit_account_id
                     where e.document_id = @id order by e.line_no
                    """, new { id = G(a, "document_id") });
                return new { header = head, entries };
            })),
        new("trial_balance", "Balanța de verificare (conturi sintetice) pe o perioadă.",
            Schema(("company_id", "string", "id-ul firmei", true), ("from", "string", "yyyy-mm-dd", true), ("to", "string", "yyyy-mm-dd", true)),
            async a =>
            {
                var tb = await new ReportService(db, session).TrialBalanceAsync(G(a, "company_id"), D(a, "from"), D(a, "to"));
                return new { rows = tb.Rows, total = tb.Total };
            }),
        new("diagnose_document", "Diagnosticul unui document: concordanța stare ↔ înregistrări, sume, conturi, perioada închisă, clasificarea pe jurnal.",
            Schema(("company_id", "string", "id-ul firmei", true), ("document_id", "string", "id-ul documentului", true)),
            async a => await DiagnoseAsync(G(a, "company_id"), G(a, "document_id"))),
        new("tax_declarations", "Declarațiile fiscale ale firmei (formular, perioadă, versiune, stare, erori, avertismente).",
            Schema(("company_id", "string", "id-ul firmei", true)),
            async a => await new TaxDeclarationService(db, session).ListAsync(G(a, "company_id"))),
    ];

    private static Guid G(JsonObject a, string k) =>
        Guid.TryParse(a[k]?.GetValue<string>(), out var g) ? g : throw new ValidationException([$"Parametrul {k} lipsește sau nu este un id valid."]);

    private static DateOnly D(JsonObject a, string k) =>
        DateOnly.TryParse(a[k]?.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : throw new ValidationException([$"Parametrul {k} trebuie să fie o dată yyyy-mm-dd."]);

    /// <summary>Interogare directă într-o tranzacție READ ONLY, după verificarea accesului la firmă.</summary>
    private async Task<T> ReadOnlyAsync<T>(Guid company, Func<Npgsql.NpgsqlConnection, Task<T>> work)
    {
        await using var c = await db.OpenAsync();
        await Access.EnsureCompanyAsync(session, c, null, company);
        await using var tx = await c.BeginTransactionAsync();
        await c.ExecuteAsync("set transaction read only", transaction: tx);
        var r = await work(c);
        await tx.RollbackAsync();
        return r;
    }

    private async Task<object> DiagnoseAsync(Guid company, Guid id)
    {
        var findings = new List<string>();
        var info = await ReadOnlyAsync(company, async c =>
        {
            var h = await c.QuerySingleOrDefaultAsync<(string Status, bool Deleted, decimal Total, DateOnly Date, string Type)>(
                "select status, is_marked_deleted, total, doc_date, doc_type from doc.document where id=@id and company_id=@company", new { id, company })
                ;
            if (h.Type is null) throw new NotFoundException("Documentul");
            var (n, sum, bad, groups) = await c.QuerySingleAsync<(int, decimal, int, int)>("""
                select count(*), coalesce(sum(e.amount),0), count(*) filter (where e.amount <= 0),
                       count(*) filter (where exists (select 1 from acc.account x where x.parent_id = e.debit_account_id)
                                           or exists (select 1 from acc.account x where x.parent_id = e.credit_account_id))
                  from acc.entry e where e.document_id = @id
                """, new { id });
            var closed = await c.ExecuteScalarAsync<bool>("select core.is_period_closed(@company, @d)", new { company, d = h.Date });
            if (h.Status == "posted" && n == 0) findings.Add("EROARE: documentul este contabilizat, dar nu are înregistrări.");
            if (h.Status != "posted" && n > 0) findings.Add("EROARE: documentul nu este contabilizat, dar are înregistrări.");
            if (h.Deleted && n > 0) findings.Add("EROARE: document marcat pentru ștergere cu înregistrări active.");
            if (bad > 0) findings.Add($"EROARE: {bad} înregistrări cu sumă nepozitivă.");
            if (groups > 0) findings.Add($"AVERTISMENT: {groups} înregistrări pe conturi-grup (au subconturi).");
            if (closed) findings.Add("INFO: documentul este într-o perioadă închisă (nu se mai poate modifica).");
            return new { status = h.Status, deleted = h.Deleted, total = h.Total, date = h.Date, entries = n, entries_sum = sum, period_closed = closed };
        });
        var doc = (await new DocumentJournal(db, session).ListAsync(company, info.date, info.date, null)).FirstOrDefault(d => d.Id == id);
        if (doc is not null)
        {
            if (doc.Journal == Journals.Unclassified) findings.Add("AVERTISMENT: neclasificat — " + doc.ClassifyReason);
            if (findings.Count == 0) findings.Add("OK: nu au fost găsite probleme.");
        }
        return new { document = info, journal = doc?.Journal, findings };
    }

    // ------------------------------------------------------------------ protocol

    /// <summary>Tratează un mesaj JSON-RPC; întoarce răspunsul (null pentru notificări).</summary>
    public async Task<string?> HandleAsync(string line)
    {
        JsonObject? req;
        try { req = JsonNode.Parse(line) as JsonObject; }
        catch (JsonException) { return Error(null, -32700, "Mesaj JSON invalid."); }
        if (req is null) return Error(null, -32600, "Cerere invalidă.");
        var id = req["id"]?.DeepClone();
        var method = req["method"]?.GetValue<string>();
        if (id is null) return null;   // notificare (ex. notifications/initialized)
        try
        {
            switch (method)
            {
                case "initialize":
                    return Result(id, new JsonObject
                    {
                        ["protocolVersion"] = ProtocolVersion,
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                        ["serverInfo"] = new JsonObject { ["name"] = "contabilitate-enterprise", ["version"] = "1.0" },
                        ["instructions"] = "Server doar-citire pentru datele Contabilitate Enterprise. Nu poate modifica nimic.",
                    });
                case "ping":
                    return Result(id, new JsonObject());
                case "tools/list":
                    return Result(id, new JsonObject
                    {
                        ["tools"] = new JsonArray(Tools().Select(t => (JsonNode)new JsonObject
                        {
                            ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema.DeepClone(),
                            ["annotations"] = new JsonObject { ["readOnlyHint"] = true, ["destructiveHint"] = false },
                        }).ToArray()),
                    });
                case "tools/call":
                    var name = req["params"]?["name"]?.GetValue<string>();
                    var args = req["params"]?["arguments"] as JsonObject ?? [];
                    var tool = Tools().FirstOrDefault(t => t.Name == name);
                    if (tool is null) return Error(id, -32602, $"Instrumentul „{name}” nu există.");
                    try
                    {
                        var r = await tool.Run(args);
                        return Result(id, ToolText(JsonSerializer.Serialize(r, Json), false));
                    }
                    catch (Exception ex) when (ex is DomainException or UnauthorizedAccessException)
                    {
                        return Result(id, ToolText(ex is ValidationException v ? string.Join("; ", v.Errors) : ex.Message, true));
                    }
                default:
                    return Error(id, -32601, $"Metoda „{method}” nu este suportată.");
            }
        }
        catch (Exception ex) { return Error(id, -32603, ex.Message); }
    }

    private static JsonObject ToolText(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError,
    };

    private static string Result(JsonNode id, JsonNode result) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString(Json);

    private static string Error(JsonNode? id, int code, string message) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString(Json);

    /// <summary>Bucla stdio: un mesaj JSON pe linie la intrare, un răspuns pe linie la ieșire.</summary>
    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested && await input.ReadLineAsync(ct) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (await HandleAsync(line) is { } response)
            {
                await output.WriteLineAsync(response);
                await output.FlushAsync(ct);
            }
        }
    }
}
