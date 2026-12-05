using System.Text.Json.Nodes;
using CE.Infrastructure.Mcp;

namespace CE.Tests;

/// <summary>Serverul MCP propriu: protocolul (initialize, tools/list, tools/call), instrumentele doar-citire, diagnosticul, erorile.</summary>
[Collection("pg")]
public class McpTests(PostgresFixture pg)
{
    private static async Task<JsonObject> Call(McpServer s, int id, string method, JsonObject? p = null)
    {
        var req = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (p is not null) req["params"] = p;
        return (JsonObject)JsonNode.Parse((await s.HandleAsync(req.ToJsonString()))!)!;
    }

    private static async Task<(string Text, bool IsError)> Tool(McpServer s, string name, JsonObject args)
    {
        var r = await Call(s, 9, "tools/call", new JsonObject { ["name"] = name, ["arguments"] = args });
        var result = r["result"]!;
        return (result["content"]![0]!["text"]!.GetValue<string>(), result["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Read_only_tools_list_documents_and_diagnose()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var bank = await b.NewAnalyticAsync("bank_account", "Cont test");
        var op = await b.PostAsync(new DateOnly(2026, 3, 2), Books.L(b.A("242.1"), b.A("000"), 500m, [bank.Id]));
        var s = new McpServer(t.Db, b.S);

        var init = await Call(s, 1, "initialize", new JsonObject { ["protocolVersion"] = McpServer.ProtocolVersion });
        Assert.Equal(McpServer.ProtocolVersion, init["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Null(await s.HandleAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));   // notificare: fără răspuns

        var tools = (JsonArray)(await Call(s, 2, "tools/list"))["result"]!["tools"]!;
        Assert.Equal(["list_companies", "list_documents", "get_document", "trial_balance", "diagnose_document", "tax_declarations"],
            tools.Select(x => x!["name"]!.GetValue<string>()).ToArray());
        Assert.All(tools, x => Assert.True(x!["annotations"]!["readOnlyHint"]!.GetValue<bool>()));

        var co = b.CompanyId.ToString();
        var (companies, e1) = await Tool(s, "list_companies", []);
        Assert.False(e1);
        Assert.Contains("Test Contabil SRL", companies);

        var (docs, e2) = await Tool(s, "list_documents", new JsonObject { ["company_id"] = co, ["from"] = "2026-03-01", ["to"] = "2026-03-31", ["journal"] = "operations" });
        Assert.False(e2);
        Assert.Contains(op.Header.Id.ToString(), docs);

        var (doc, e3) = await Tool(s, "get_document", new JsonObject { ["company_id"] = co, ["document_id"] = op.Header.Id.ToString() });
        Assert.False(e3);
        Assert.Contains("\"debit\":\"242.1\"", doc);
        Assert.Contains("Cont test", doc);

        var (diag, e4) = await Tool(s, "diagnose_document", new JsonObject { ["company_id"] = co, ["document_id"] = op.Header.Id.ToString() });
        Assert.False(e4);
        Assert.Contains("OK: nu au fost găsite probleme.", diag);

        var (tb, e5) = await Tool(s, "trial_balance", new JsonObject { ["company_id"] = co, ["from"] = "2026-03-01", ["to"] = "2026-03-31" });
        Assert.False(e5);
        Assert.Contains("242", tb);

        // erori: parametri lipsă, document inexistent, instrument / metodă necunoscută
        Assert.True((await Tool(s, "get_document", new JsonObject { ["company_id"] = co })).IsError);
        Assert.True((await Tool(s, "get_document", new JsonObject { ["company_id"] = co, ["document_id"] = Guid.NewGuid().ToString() })).IsError);
        Assert.Equal(-32602, (await Call(s, 3, "tools/call", new JsonObject { ["name"] = "delete_everything" }))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32601, (await Call(s, 4, "resources/write"))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32700, JsonNode.Parse((await s.HandleAsync("{nu e json"))!)!["error"]!["code"]!.GetValue<int>());

        // stdio: un mesaj pe linie
        var output = new StringWriter();
        await s.RunAsync(new StringReader("""{"jsonrpc":"2.0","id":7,"method":"ping"}""" + "\n"), output);
        Assert.Contains("\"id\":7", output.ToString());
    }
}
