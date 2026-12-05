using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;
using static CE.Tests.Books;

namespace CE.Tests;

[Collection("pg")]
public class AccountingTests(PostgresFixture pg)
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    /// <summary>Scenariu comun: sold inițial (prin 000), o vânzare și o încasare în ianuarie 2026.</summary>
    private static async Task<(Books B, AnalyticItem Client, AnalyticItem Bank, AnalyticItem Income)> ScenarioAsync(TestDb t)
    {
        var b = await CreateAsync(t);
        var client = await b.NewAnalyticAsync("counterparty", "Client A");
        var bank = await b.NewAnalyticAsync("bank_account", "Cont curent MDL");
        var assoc = await b.NewAnalyticAsync("shareholder", "Asociat 1");
        var inc = await b.NewAnalyticAsync("income", "Servicii");
        await b.PostAsync(D(2025, 12, 31),
            L(b.A("242.1"), b.A("000"), 10_000m, [bank.Id]),
            L(b.A("000"), b.A("311.1"), 10_000m, csc: [assoc.Id], qty: 100));
        await b.PostAsync(D(2026, 1, 10), L(b.A("221.1"), b.A("611.3"), 1_500m, [client.Id], [inc.Id], content: "Servicii ianuarie"));
        await b.PostAsync(D(2026, 1, 20), L(b.A("242.1"), b.A("221.1"), 1_000m, [bank.Id], [client.Id]));
        return (b, client, bank, inc);
    }

    [Fact]
    public async Task New_company_gets_RM_chart_from_template()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await CreateAsync(t);
        Assert.Equal(536, b.Accounts.Count);
        var a = b.Accounts["221.1"];
        Assert.Equal(AccountKind.A, a.Kind);
        Assert.True(a.Subconto.SequenceEqual(new string?[] { "counterparty", "contract", null }));
        Assert.Equal(b.A("221"), a.ParentId);
        Assert.True(b.Accounts["221"].IsGroup);
        Assert.True(b.Accounts["923"].IsOffBalance);
        Assert.True(b.Accounts["243.1"].IsCurrency);
        Assert.True(b.Accounts["211.1"].IsQuantity);
        Assert.Equal(0, await b.Chart.EnsureChartAsync(b.CompanyId));
        var codes = b.Accounts.Keys.ToList();
        Assert.True(codes.IndexOf("221") < codes.IndexOf("221.1") && codes.IndexOf("221.1") < codes.IndexOf("221.2"));
        Assert.True(codes.IndexOf("534.1") < codes.IndexOf("534.1.1") && codes.IndexOf("534.1.2") < codes.IndexOf("534.2"));
    }

    [Fact]
    public async Task Trial_balance_card_journal_and_analysis()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, client, _, _) = await ScenarioAsync(t);
        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 1, 1), D(2026, 1, 31), maxLevel: 1);
        var r = tb.Rows.ToDictionary(x => x.Code);
        Assert.False(r.ContainsKey("000"));                     // contul auxiliar se închide la zero
        Assert.Equal((10_000m, 0m, 1_000m, 0m, 11_000m, 0m), Tuple(r["242"]));
        Assert.Equal((0m, 10_000m, 0m, 0m, 0m, 10_000m), Tuple(r["311"]));
        Assert.Equal((0m, 0m, 1_500m, 1_000m, 500m, 0m), Tuple(r["221"]));
        Assert.Equal((0m, 0m, 0m, 1_500m, 0m, 1_500m), Tuple(r["611"]));
        Assert.Equal((10_000m, 10_000m, 2_500m, 2_500m, 11_500m, 11_500m), Tuple(tb.Total));

        var detailed = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 1, 1), D(2026, 1, 31), maxLevel: 3);
        Assert.Contains(detailed.Rows, x => x.Code == "221.1" && x.ClosingDt == 500m);
        Assert.Equal(tb.Total, detailed.Total);

        // perioadă care începe la mijlocul lunii: soldul de deschidere include înregistrarea din 10.01
        var mid = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 1, 15), D(2026, 1, 31), maxLevel: 1);
        Assert.Equal(1_500m, mid.Rows.Single(x => x.Code == "221").OpeningDt);

        var card = await b.Reports.AccountCardAsync(b.CompanyId, b.A("221"), D(2026, 1, 1), D(2026, 1, 31));
        Assert.Equal(2, card.Rows.Count);
        Assert.Equal(("611.3", 1_500m, 0m, 1_500m), (card.Rows[0].CorrAccount, card.Rows[0].Dt, card.Rows[0].Ct, card.Rows[0].BalanceDt));
        Assert.Equal(("242.1", 0m, 1_000m, 500m), (card.Rows[1].CorrAccount, card.Rows[1].Dt, card.Rows[1].Ct, card.Rows[1].BalanceDt));
        Assert.Equal("Client A", card.Rows[0].Subconto);
        Assert.Equal(500m, card.ClosingDt);
        var filtered = await b.Reports.AccountCardAsync(b.CompanyId, b.A("221.1"), D(2026, 1, 1), D(2026, 1, 31),
            new CE.Application.SubcontoFilter(1, Guid.NewGuid()));
        Assert.Empty(filtered.Rows);

        var journal = await b.Reports.EntryJournalAsync(b.CompanyId, D(2026, 1, 1), D(2026, 1, 31));
        Assert.Equal(2, journal.Count);
        Assert.Single(await b.Reports.EntryJournalAsync(b.CompanyId, D(2026, 1, 1), D(2026, 1, 31), debitAccountId: b.A("242")));

        var an = await b.Reports.AccountAnalysisAsync(b.CompanyId, b.A("242"), D(2026, 1, 1), D(2026, 1, 31));
        Assert.Equal(10_000m, an.OpeningDt);
        Assert.Equal("221.1", Assert.Single(an.Rows).CorrAccount);
        Assert.Equal(11_000m, an.ClosingDt);
        _ = client;
    }

    private static (decimal, decimal, decimal, decimal, decimal, decimal) Tuple(CE.Application.TrialBalanceRow r) =>
        (r.OpeningDt, r.OpeningCt, r.TurnoverDt, r.TurnoverCt, r.ClosingDt, r.ClosingCt);

    [Fact]
    public async Task Numbering_and_document_journal()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, _, _, _) = await ScenarioAsync(t);
        var docs = await new CE.Infrastructure.Accounting.DocumentJournal(t.Db, b.S).ListAsync(b.CompanyId, D(2025, 1, 1), D(2026, 12, 31), null);
        Assert.Equal(["000001", "000001", "000002"], docs.Select(d => d.Number));   // numerotarea reîncepe în 2026
        Assert.All(docs, d => Assert.True(d.IsPosted));
        Assert.Equal(1_500m, docs[1].Total);
    }

    [Fact]
    public async Task Validation_rejects_invalid_entries_and_rolls_back_everything()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await CreateAsync(t);
        var client = await b.NewAnalyticAsync("counterparty", "Client A");
        var employee = await b.NewAnalyticAsync("employee", "Angajat");
        var d = D(2026, 2, 1);

        async Task<string> Fails(params EntryLine[] lines) =>
            string.Join("\n", (await Assert.ThrowsAsync<ValidationException>(() => b.PostAsync(d, lines))).Errors);

        Assert.Contains("cont-grup", await Fails(L(b.A("221"), b.A("611.3"), 10)));
        Assert.Contains("trebuie să fie de tipul", await Fails(L(b.A("221.1"), b.A("611.3"), 10, [employee.Id])));
        Assert.Contains("nu are subconto 3", await Fails(L(b.A("221.1"), b.A("611.3"), 10, [client.Id, null, client.Id])));
        Assert.Contains("indicați valuta", await Fails(L(b.A("243.1"), b.A("241.1"), 10)));
        Assert.Contains("doar pentru conturile cu evidență valutară", await Fails(L(b.A("242.1"), b.A("241.1"), 10, cur: "EUR", curAmount: 1)));
        Assert.Contains("evidență cantitativă", await Fails(L(b.A("242.1"), b.A("241.1"), 10, qty: 2)));
        Assert.Contains("2 zecimale", await Fails(L(b.A("242.1"), b.A("241.1"), 10.005m)));
        Assert.Contains("zero", await Fails(L(b.A("242.1"), b.A("241.1"), 0)));
        Assert.Contains("lipsește contul creditor", await Fails(L(b.A("242.1"), null, 10)));
        Assert.Contains("extrabilanțier nu poate corespunde", await Fails(L(b.A("923"), b.A("241.1"), 10)));

        // nimic nu a rămas în bază după eșecuri (nici documente, nici înregistrări)
        await using var c = await t.Db.OpenAsync();
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("select count(*) from doc.document"));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("select count(*) from acc.entry"));

        // un document salvat ca ciornă rămâne ciornă dacă contabilizarea eșuează
        var draft = await b.Ops.SaveAsync(b.Op(d, L(b.A("242.1"), b.A("241.1"), 10), L(b.A("221"), b.A("611.3"), 5)));
        await Assert.ThrowsAsync<ValidationException>(() => b.Posting.PostAsync(b.CompanyId, draft.Header.Id));
        Assert.Equal(DocumentStatus.Draft, (await b.Ops.GetAsync(b.CompanyId, draft.Header.Id)).Header.Status);
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("select count(*) from acc.entry"));
        Assert.Equal(0, await c.ExecuteScalarAsync<int>("select count(*) from acc.turnover"));

        // extrabilanțier cu o singură parte: permis
        await b.PostAsync(d, L(null, b.A("923"), 300, csc: [client.Id]));
        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, d, d);
        Assert.Equal(300m, tb.Rows.Single(r => r.Code == "923").ClosingCt);
        Assert.Equal(0m, tb.Total.ClosingCt);   // extrabilanțierele nu intră în total
    }

    [Fact]
    public async Task Closed_period_blocks_posting_unposting_and_edits_storno_corrects()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, client, bank, _) = await ScenarioAsync(t);
        var jan = (await new CE.Infrastructure.Accounting.DocumentJournal(t.Db, b.S).ListAsync(b.CompanyId, D(2026, 1, 1), D(2026, 1, 31), null))[0];
        await b.Periods.CloseThroughAsync(b.CompanyId, D(2026, 1, 1));

        await Assert.ThrowsAsync<DomainException>(() => b.Posting.UnpostAsync(b.CompanyId, jan.Id));
        await Assert.ThrowsAsync<DomainException>(() => b.PostAsync(D(2026, 1, 31), L(b.A("242.1"), b.A("221.1"), 1, [bank.Id], [client.Id])));
        var op = await b.Ops.GetAsync(b.CompanyId, jan.Id);
        op.Lines[0].Amount = 1;
        await Assert.ThrowsAsync<DomainException>(() => b.Ops.SaveAndPostAsync(op));
        await Assert.ThrowsAsync<DomainException>(() => b.Posting.SetMarkedDeletedAsync(b.CompanyId, jan.Id, true));

        // corecția: storno în februarie (perioadă deschisă)
        var storno = await b.Ops.CreateReversalAsync(b.CompanyId, jan.Id, D(2026, 2, 5));
        Assert.Equal(-1_500m, storno.Lines[0].Amount);
        var saved = await b.Ops.SaveAndPostAsync(storno);
        Assert.Equal(jan.Id, saved.Header.ReversesDocumentId);
        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 2, 1), D(2026, 2, 28), maxLevel: 1);
        Assert.Equal(-1_000m, tb.Rows.Single(r => r.Code == "221").ClosingDt);   // 500 − 1 500: activ cu sold creditor → minus în Dt (ca în 1C)
        Assert.Equal(0m, tb.Rows.Single(r => r.Code == "611").ClosingCt);
        Assert.Equal(tb.Total.ClosingDt, tb.Total.ClosingCt);
    }

    [Fact]
    public async Task Database_guards_reject_direct_changes()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, _, _, _) = await ScenarioAsync(t);
        await using var c = await t.Db.OpenAsync();
        var doc = await c.ExecuteScalarAsync<Guid>("select id from doc.document where total = 1500");
        var acc = b.A("241.1");
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("update acc.entry set amount = 1"));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("delete from acc.entry"));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync(
            "insert into acc.entry (company_id, document_id, line_no, entry_date, debit_account_id, credit_account_id, amount) values (@co, @doc, 99, '2026-01-01', @acc, @acc, 1)",
            new { co = b.CompanyId, doc, acc }));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("update doc.document set total = 1 where id = @doc", new { doc }));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("delete from doc.document where id = @doc", new { doc }));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("delete from doc.manual_operation_line where document_id = @doc", new { doc }));
        await Assert.ThrowsAsync<PostgresException>(() => c.ExecuteAsync("update doc.document set status = 'draft' where id = @doc", new { doc }));
    }

    [Fact]
    public async Task Unpost_repost_mark_delete_and_turnover_stays_consistent()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, client, bank, inc) = await ScenarioAsync(t);
        // un document „în trecut” (după ce există date ulterioare) și modificarea unui document contabilizat
        var back = await b.PostAsync(D(2025, 11, 15), L(b.A("221.1"), b.A("611.3"), 200, [client.Id], [inc.Id]));
        var tbDec = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2025, 12, 1), D(2025, 12, 31), maxLevel: 1);
        Assert.Equal(200m, tbDec.Rows.Single(r => r.Code == "221").OpeningDt);

        back.Lines[0].Amount = 250;
        back = await b.Ops.SaveAndPostAsync(back);
        Assert.Equal(250m, back.Header.Total);
        await Assert.ThrowsAsync<DomainException>(() => b.Ops.SaveAsync(back));   // contabilizat → nu se salvează fără recontabilizare

        await b.Posting.UnpostAsync(b.CompanyId, back.Header.Id);
        await b.Posting.PostAsync(b.CompanyId, back.Header.Id);
        await b.Posting.PostAsync(b.CompanyId, back.Header.Id);   // recontabilizare idempotentă
        await b.Posting.SetMarkedDeletedAsync(b.CompanyId, back.Header.Id, true);
        Assert.Equal(DocumentStatus.Draft, (await b.Ops.GetAsync(b.CompanyId, back.Header.Id)).Header.Status);
        await Assert.ThrowsAsync<DomainException>(() => b.Posting.PostAsync(b.CompanyId, back.Header.Id));

        Assert.Equal(0, await b.Posting.RecalculateTurnoverAsync(b.CompanyId));   // rulajele incrementale = cele recalculate

        await using var c = await t.Db.OpenAsync();
        await c.ExecuteAsync("update acc.turnover set dt = dt + 1 where company_id = @co and dt > 0", new { co = b.CompanyId });
        Assert.True(await b.Posting.RecalculateTurnoverAsync(b.CompanyId) > 0);
        Assert.Equal(0, await b.Posting.RecalculateTurnoverAsync(b.CompanyId));
        _ = bank;
    }

    [Fact]
    public async Task Chart_editing_rules()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var (b, _, _, _) = await ScenarioAsync(t);
        // subcont nou sub un cont fără înregistrări: părintele devine grup
        var sub = await b.Chart.SaveAsync(new Account { CompanyId = b.CompanyId, Code = "241.1.1", NameRo = "Casa centrală", Kind = AccountKind.A });
        Assert.True((await b.Chart.GetAsync(b.CompanyId, b.A("241.1"))).IsGroup);
        Assert.Equal(b.A("241.1"), sub.ParentId);
        // sub un cont cu înregistrări: refuzat
        await Assert.ThrowsAsync<ValidationException>(() =>
            b.Chart.SaveAsync(new Account { CompanyId = b.CompanyId, Code = "242.1.1", NameRo = "X", Kind = AccountKind.A }));
        // cont cu înregistrări: denumirea se poate schimba, structura nu
        var a = await b.Chart.GetAsync(b.CompanyId, b.A("221.1"));
        a.NameRo = "Creanțe comerciale din țară";
        a = await b.Chart.SaveAsync(a);
        a.Kind = AccountKind.AP;
        await Assert.ThrowsAsync<ValidationException>(() => b.Chart.SaveAsync(a));
        await Assert.ThrowsAsync<ValidationException>(() =>
            b.Chart.SaveAsync(new Account { CompanyId = b.CompanyId, Code = "999.9", NameRo = "fără părinte" }));
    }

    [Fact]
    public async Task Roles_operator_saves_but_cannot_post_viewer_reads_reports()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var admin = await t.SessionAsync();
        var b = await CreateAsync(t, admin);
        var op = await t.SessionAsync(Permissions.Roles.Operator);
        await t.GrantAsync(admin, op, b.CompanyId);
        var ob = new Books { T = t, S = op, CompanyId = b.CompanyId, Accounts = b.Accounts };
        var draft = await ob.Ops.SaveAsync(ob.Op(D(2026, 3, 1), L(b.A("242.1"), b.A("241.1"), 10)));
        await Assert.ThrowsAsync<AccessDeniedException>(() => ob.Posting.PostAsync(b.CompanyId, draft.Header.Id));
        await Assert.ThrowsAsync<AccessDeniedException>(() => ob.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 3, 1), D(2026, 3, 31)));

        var viewer = await t.SessionAsync(Permissions.Roles.Viewer);
        await t.GrantAsync(admin, viewer, b.CompanyId);
        var vb = new Books { T = t, S = viewer, CompanyId = b.CompanyId, Accounts = b.Accounts };
        await vb.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 3, 1), D(2026, 3, 31));
        await Assert.ThrowsAsync<AccessDeniedException>(() => vb.Ops.SaveAsync(vb.Op(D(2026, 3, 1))));
    }

    [Fact]
    public async Task Concurrent_postings_keep_turnover_exact()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await CreateAsync(t);
        await Task.WhenAll(Enumerable.Range(1, 30).Select(i =>
            b.PostAsync(D(2026, 4, 1 + i % 28), L(b.A("242.1"), b.A("241.1"), i))));
        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, D(2026, 4, 1), D(2026, 4, 30), maxLevel: 1);
        Assert.Equal(465m, tb.Rows.Single(r => r.Code == "242").TurnoverDt);
        Assert.Equal(465m, tb.Total.TurnoverCt);
        Assert.Equal(0, await b.Posting.RecalculateTurnoverAsync(b.CompanyId));
    }
}
