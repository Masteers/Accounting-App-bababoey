using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;

namespace CE.Infrastructure.BankCash;

public sealed class BankCashReports(Database db, AppSession session) : IBankCashReports
{
    private sealed class Entry
    {
        public DateOnly EntryDate { get; set; }
        public Guid DocumentId { get; set; }
        public string DocType { get; set; } = "";
        public string Number { get; set; } = "";
        public string? Comment { get; set; }
        public Guid? DebitAccountId { get; set; }
        public Guid? CreditAccountId { get; set; }
        public Guid? DtSc1 { get; set; }
        public Guid? DtSc2 { get; set; }
        public Guid? DtSc3 { get; set; }
        public Guid? CtSc1 { get; set; }
        public Guid? CtSc2 { get; set; }
        public Guid? CtSc3 { get; set; }
        public decimal Amount { get; set; }
        public string? Content { get; set; }
        public string? Person { get; set; }
        public string? Basis { get; set; }
        public Guid?[] Dt => [DtSc1, DtSc2, DtSc3];
        public Guid?[] Ct => [CtSc1, CtSc2, CtSc3];
    }

    private async Task<(Npgsql.NpgsqlConnection C, List<Account> Accounts)> OpenAsync(Guid companyId)
    {
        session.Demand(Permissions.ViewReports);
        var c = await db.OpenAsync();
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (c, await ChartService.LoadAsync(c, null, companyId));
    }

    private static HashSet<Guid> Subtree(List<Account> accounts, Guid rootId)
    {
        var root = accounts.First(a => a.Id == rootId);
        return accounts.Where(a => a.Code == root.Code || a.Code.StartsWith(root.Code + ".", StringComparison.Ordinal)).Select(a => a.Id).ToHashSet();
    }

    private static async Task<List<Entry>> EntriesAsync(Npgsql.NpgsqlConnection c, Guid companyId, Guid[] accounts, DateOnly from, DateOnly to) =>
        (await c.QueryAsync<Entry>("""
            select e.entry_date, e.document_id, d.doc_type, d.number, d.comment, e.debit_account_id, e.credit_account_id,
                   e.dt_sc1, e.dt_sc2, e.dt_sc3, e.ct_sc1, e.ct_sc2, e.ct_sc3, e.amount, e.content, co.person, co.basis
              from acc.entry e join doc.document d on d.id = e.document_id
              left join doc.cash_order co on co.document_id = d.id
             where e.company_id = @companyId and e.entry_date between @from and @to
               and (e.debit_account_id = any(@accounts) or e.credit_account_id = any(@accounts))
             order by e.entry_date, d.created_at, d.number, e.line_no
            """, new { companyId, accounts, from, to })).AsList();

    public async Task<IReadOnlyList<CashBookRow>> CashBookAsync(Guid companyId, Guid cashAccountId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
        var (c, accounts) = await OpenAsync(companyId);
        await using var _ = c;
        var set = Subtree(accounts, cashAccountId);
        var byId = accounts.ToDictionary(a => a.Id);
        var balance = 0m;
        foreach (var id in set) balance += await BankCashService.BalanceAtAsync(c, null, companyId, id, null, from);
        var rows = new List<CashBookRow>();
        foreach (var day in (await EntriesAsync(c, companyId, set.ToArray(), from, to)).GroupBy(e => e.EntryDate))
        {
            rows.Add(new CashBookRow(day.Key, null, "", "Sold la începutul zilei", null, balance, 0, null, true));
            decimal inn = 0, outt = 0;
            foreach (var e in day)
            {
                var isIn = e.DebitAccountId is { } d && set.Contains(d);
                var isOut = e.CreditAccountId is { } k && set.Contains(k);
                if (isIn && isOut) continue;   // mișcare între subconturile casei
                var corr = isIn ? e.CreditAccountId : e.DebitAccountId;
                var amountIn = isIn ? e.Amount : 0;
                var amountOut = isOut ? e.Amount : 0;
                inn += amountIn; outt += amountOut;
                rows.Add(new CashBookRow(e.EntryDate, e.DocumentId, $"{ShortType(e.DocType)} {e.Number}", e.Person ?? e.Content,
                    corr is { } x ? byId[x].Code : null, amountIn, amountOut, e.Basis, false));
            }
            balance += inn - outt;
            rows.Add(new CashBookRow(day.Key, null, "", "Rulaj / sold la sfârșitul zilei", null, inn, outt, $"Sold: {balance:N2}", true));
        }
        if (rows.Count == 0) rows.Add(new CashBookRow(from, null, "", "Nu sunt operații de casă în perioadă; sold", null, balance, 0, null, true));
        return rows;
    }

    private static string ShortType(string t) => t switch
    {
        DocumentTypes.CashReceipt => "DI",
        DocumentTypes.CashPayment => "DP",
        DocumentTypes.BankStatement => "Extras",
        _ => DocumentTypes.NameOf(t),
    };

    public async Task<SubcontoBalance> SubcontoBalanceAsync(Guid companyId, Guid accountId, int position, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
        if (position is < 1 or > 3) throw new ValidationException(["Poziția subconto trebuie să fie 1, 2 sau 3."]);
        var (c, accounts) = await OpenAsync(companyId);
        await using var _ = c;
        var acc = accounts.First(a => a.Id == accountId);
        var kind = acc.Subconto[position - 1];
        var set = Subtree(accounts, accountId);
        var agg = await ReportService.AggregateAsync(c, companyId, from, to, set.ToArray());
        Guid Pick(ReportService.Key k) => position switch { 1 => k.Sc1, 2 => k.Sc2, _ => k.Sc3 };
        var ids = agg.Keys.Select(Pick).Where(g => g != Guid.Empty).Distinct().ToArray();
        var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where id = any(@ids)", new { ids }))
            .ToDictionary(x => x.Id, x => x.Name);
        var rows = agg.GroupBy(kv => Pick(kv.Key)).Select(g =>
        {
            // fiecare valoare subconto: soldurile se afișează după tipul contului (AP → desfășurat pe celelalte poziții)
            var (od, oc) = ReportService.Split(acc.Kind, g.Select(x => x.Value.Opening));
            var (cd, cc) = ReportService.Split(acc.Kind, g.Select(x => x.Value.Closing));
            var name = g.Key == Guid.Empty ? "(fără analitică)" : names.GetValueOrDefault(g.Key, "?");
            return new SubcontoBalanceRow(g.Key == Guid.Empty ? null : g.Key, name, od, oc, g.Sum(x => x.Value.Dt), g.Sum(x => x.Value.Ct), cd, cc);
        }).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var total = new SubcontoBalanceRow(null, "Total", rows.Sum(r => r.OpeningDt), rows.Sum(r => r.OpeningCt), rows.Sum(r => r.TurnoverDt),
            rows.Sum(r => r.TurnoverCt), rows.Sum(r => r.ClosingDt), rows.Sum(r => r.ClosingCt));
        return new SubcontoBalance(acc.Display, kind is null ? "(fără subconto pe această poziție)" : kind, rows, total);
    }

    /// <summary>Soldul unei linii după tipul contului: A → Dt (cu semn, ca în 1C), P → Ct (cu semn), AP → partea soldului.</summary>
    private static (decimal Dt, decimal Ct) Side(AccountKind kind, decimal net) => kind switch
    {
        AccountKind.A => (net, 0m),
        AccountKind.P => (0m, -net),
        _ => net >= 0 ? (net, 0m) : (0m, -net),
    };

    public async Task<AccountSheet> AccountSheetAsync(Guid companyId, Guid accountId, int depth, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
        var (c, accounts) = await OpenAsync(companyId);
        await using var _ = c;
        var acc = accounts.FirstOrDefault(a => a.Id == accountId) ?? throw new NotFoundException("Contul");
        var kinds = acc.Subconto.TakeWhile(k => k is not null).Select(k => k!).ToList();
        depth = Math.Clamp(depth, 0, kinds.Count);
        var set = Subtree(accounts, accountId);
        var agg = await ReportService.AggregateAsync(c, companyId, from, to, set.ToArray());
        var ids = agg.Keys.SelectMany(k => new[] { k.Sc1, k.Sc2, k.Sc3 }).Where(g => g != Guid.Empty).Distinct().ToArray();
        var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where id = any(@ids)", new { ids }))
            .ToDictionary(x => x.Id, x => x.Name);
        static Guid Pick(ReportService.Key k, int p) => p switch { 1 => k.Sc1, 2 => k.Sc2, _ => k.Sc3 };

        var rows = new List<AccountSheetRow>();
        AccountSheetRow Make(int level, Guid? value, Guid?[] path, string name, IEnumerable<ReportService.Agg> items)
        {
            var list = items.ToList();
            var (od, oc) = Side(acc.Kind, list.Sum(x => x.Opening));
            var (cd, cc) = Side(acc.Kind, list.Sum(x => x.Closing));
            return new AccountSheetRow(level, value, path, name, od, oc, list.Sum(x => x.Dt), list.Sum(x => x.Ct), cd, cc);
        }
        void Level(IEnumerable<KeyValuePair<ReportService.Key, ReportService.Agg>> items, int level, Guid?[] path)
        {
            if (level > depth) return;
            foreach (var g in items.GroupBy(kv => Pick(kv.Key, level))
                         .Select(g => (g, Name: g.Key == Guid.Empty ? "(fără analitică)" : names.GetValueOrDefault(g.Key, "?")))
                         .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                Guid? v = g.g.Key == Guid.Empty ? null : g.g.Key;
                var p = path.Append(v).ToArray();
                rows.Add(Make(level, v, p, g.Name, g.g.Select(kv => kv.Value)));
                Level(g.g, level + 1, p);
            }
        }
        Level(agg, 1, []);

        // „Итого развернутое”: soldul fiecărei valori de pe primul nivel (sau al contului, fără subconto) — pozitiv la Dt, negativ la Ct
        var firstLevel = depth == 0 ? agg.GroupBy(_ => 0).Select(g => g.Select(kv => kv.Value).ToList()).ToList()
                                    : agg.GroupBy(kv => Pick(kv.Key, 1)).Select(g => g.Select(kv => kv.Value).ToList()).ToList();
        decimal Pos(IEnumerable<decimal> n) => n.Where(x => x > 0).Sum();
        decimal Neg(IEnumerable<decimal> n) => -n.Where(x => x < 0).Sum();
        var openNets = firstLevel.Select(l => l.Sum(x => x.Opening)).ToList();
        var closeNets = firstLevel.Select(l => l.Sum(x => x.Closing)).ToList();
        var all = agg.Values.ToList();
        var expanded = new AccountSheetRow(0, null, [], "Total desfășurat (Итого развернутое)", Pos(openNets), Neg(openNets),
            all.Sum(x => x.Dt), all.Sum(x => x.Ct), Pos(closeNets), Neg(closeNets));
        var total = Make(0, null, [], "Total (Итого)", all);
        return new AccountSheet(acc.Display, kinds.Take(depth).ToList(), rows, expanded, total);
    }

    public async Task<ReconciliationAct> ReconciliationActAsync(Guid companyId, Guid counterpartyId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
        var (c, accounts) = await OpenAsync(companyId);
        await using var _ = c;
        var name = await c.ExecuteScalarAsync<string?>("select name from ref.analytic where id=@counterpartyId and company_id=@companyId and kind_code='counterparty'",
            new { counterpartyId, companyId }) ?? throw new NotFoundException("Partenerul");
        // conturile la care partenerul apare ca subconto și poziția lui
        var pos = accounts.Where(a => !a.IsOffBalance)
            .Select(a => (a.Id, P: Array.IndexOf(a.Subconto, "counterparty")))
            .Where(x => x.P >= 0).ToDictionary(x => x.Id, x => x.P);
        var byId = accounts.ToDictionary(a => a.Id);

        var fromMonth = new DateOnly(from.Year, from.Month, 1);
        var turn = await c.QueryAsync<(Guid Account, Guid Sc1, Guid Sc2, Guid Sc3, decimal Net)>("""
            select account_id, sc1, sc2, sc3, sum(dt - ct) from acc.turnover
             where company_id=@companyId and period < @fromMonth and @cp in (sc1, sc2, sc3) group by 1, 2, 3, 4
            """, new { companyId, fromMonth, cp = counterpartyId });
        var opening = turn.Where(t => pos.TryGetValue(t.Account, out var p) && new[] { t.Sc1, t.Sc2, t.Sc3 }[p] == counterpartyId).Sum(t => t.Net);

        var entries = await EntriesAsync(c, companyId, pos.Keys.ToArray(), fromMonth, to);
        bool DtMatch(Entry e) => e.DebitAccountId is { } d && pos.TryGetValue(d, out var p) && e.Dt[p] == counterpartyId;
        bool CtMatch(Entry e) => e.CreditAccountId is { } k && pos.TryGetValue(k, out var p) && e.Ct[p] == counterpartyId;
        var rows = new List<ActRow>();
        foreach (var e in entries)
        {
            var dt = DtMatch(e) ? e.Amount : 0;
            var ctAmt = CtMatch(e) ? e.Amount : 0;
            if (dt == 0 && ctAmt == 0) continue;
            if (e.EntryDate < from) { opening += dt - ctAmt; continue; }
            var accCode = dt != 0 ? byId[e.DebitAccountId!.Value].Code : byId[e.CreditAccountId!.Value].Code;
            rows.Add(new ActRow(e.EntryDate, $"{DocumentTypes.NameOf(e.DocType)} nr. {e.Number}", e.Content ?? e.Comment, accCode, dt, ctAmt));
        }
        var td = rows.Sum(r => r.Dt);
        var tc = rows.Sum(r => r.Ct);
        return new ReconciliationAct(name, from, to, opening, rows, td, tc, opening + td - tc);
    }
}
