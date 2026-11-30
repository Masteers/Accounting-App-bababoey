using CE.Application;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Accounting;

/// <summary>
/// Rapoartele contabile de bază. Soldul la data D = rulajele lunilor anterioare (acc.turnover)
/// + înregistrările din luna lui D, anterioare lui D (acc.entry). Rulajele perioadei se citesc din înregistrări.
/// </summary>
public sealed class ReportService(Database db, AppSession session) : IReportService
{
    private static readonly Guid Zero = Guid.Empty;

    internal readonly record struct Key(Guid Account, Guid Sc1, Guid Sc2, Guid Sc3);

    internal sealed class Agg
    {
        public decimal Opening;   // sold net (Dt − Ct) la începutul perioadei
        public decimal Dt, Ct;    // rulaje
        public decimal Closing => Opening + Dt - Ct;
    }

    private async Task<(NpgsqlConnection C, List<Account> Accounts)> OpenAsync(Guid companyId, CancellationToken ct)
    {
        session.Demand(Permissions.ViewReports);
        var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (c, await ChartService.LoadAsync(c, null, companyId));
    }

    private static void CheckRange(DateOnly from, DateOnly to)
    {
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
    }

    /// <summary>Solduri nete la începutul zilei `from` și rulaje în [from, to], pe cont + subconto.</summary>
    internal static async Task<Dictionary<Key, Agg>> AggregateAsync(NpgsqlConnection c, Guid companyId, DateOnly from, DateOnly to, Guid[]? accounts = null)
    {
        var fromMonth = new DateOnly(from.Year, from.Month, 1);
        var rows = await c.QueryAsync<(Guid Account, Guid Sc1, Guid Sc2, Guid Sc3, decimal Opening, decimal Dt, decimal Ct)>("""
            with t as (
                select account_id, sc1, sc2, sc3, dt - ct as opening, 0::numeric as dt, 0::numeric as ct
                  from acc.turnover where company_id = @companyId and period < @fromMonth
                union all
                select debit_account_id, coalesce(dt_sc1, @z), coalesce(dt_sc2, @z), coalesce(dt_sc3, @z),
                       case when entry_date < @from then amount else 0 end, case when entry_date >= @from then amount else 0 end, 0
                  from acc.entry where company_id = @companyId and entry_date between @fromMonth and @to and debit_account_id is not null
                union all
                select credit_account_id, coalesce(ct_sc1, @z), coalesce(ct_sc2, @z), coalesce(ct_sc3, @z),
                       case when entry_date < @from then -amount else 0 end, 0, case when entry_date >= @from then amount else 0 end
                  from acc.entry where company_id = @companyId and entry_date between @fromMonth and @to and credit_account_id is not null
            )
            select account_id, sc1, sc2, sc3, sum(opening), sum(dt), sum(ct) from t
             where (@accounts::uuid[] is null or account_id = any(@accounts))
             group by account_id, sc1, sc2, sc3
            having sum(opening) <> 0 or sum(dt) <> 0 or sum(ct) <> 0
            """, new { companyId, fromMonth, from, to, z = Zero, accounts });
        return rows.ToDictionary(r => new Key(r.Account, r.Sc1, r.Sc2, r.Sc3), r => new Agg { Opening = r.Opening, Dt = r.Dt, Ct = r.Ct });
    }

    /// <summary>Afișarea soldului după tipul contului: A → Dt (cu semn), P → Ct (cu semn), AP → desfășurat pe analitică.</summary>
    internal static (decimal Dt, decimal Ct) Split(AccountKind kind, IEnumerable<decimal> nets)
    {
        var list = nets.ToList();
        return kind switch
        {
            AccountKind.A => (list.Sum(), 0m),
            AccountKind.P => (0m, -list.Sum()),
            _ => (list.Where(n => n > 0).Sum(), -list.Where(n => n < 0).Sum()),
        };
    }

    public async Task<TrialBalance> TrialBalanceAsync(Guid companyId, DateOnly from, DateOnly to, int maxLevel = 3, bool includeOffBalance = true, CancellationToken ct = default)
    {
        CheckRange(from, to);
        var (c, accounts) = await OpenAsync(companyId, ct);
        await using var _ = c;
        var agg = await AggregateAsync(c, companyId, from, to);
        var byId = accounts.ToDictionary(a => a.Id);
        var rows = new Dictionary<Guid, decimal[]>();   // od, oc, td, tc, cd, cc

        foreach (var g in agg.GroupBy(kv => kv.Key.Account))
        {
            var acc = byId[g.Key];
            var (od, oc) = Split(acc.Kind, g.Select(x => x.Value.Opening));
            var (cd, cc) = Split(acc.Kind, g.Select(x => x.Value.Closing));
            var v = new[] { od, oc, g.Sum(x => x.Value.Dt), g.Sum(x => x.Value.Ct), cd, cc };
            for (var a = acc; a is not null; a = a.ParentId is { } p ? byId[p] : null)
            {
                if (!rows.TryGetValue(a.Id, out var r)) rows[a.Id] = r = new decimal[6];
                for (var i = 0; i < 6; i++) r[i] += v[i];
            }
        }

        var result = accounts
            .Where(a => rows.ContainsKey(a.Id) && a.Level <= maxLevel && (includeOffBalance || !a.IsOffBalance))
            .Select(a => { var r = rows[a.Id]; return new TrialBalanceRow(a.Id, a.Code, a.NameRo, a.Level, a.IsGroup, r[0], r[1], r[2], r[3], r[4], r[5]); })
            .ToList();
        var top = result.Where(r => r.Level == 1 && !byId[r.AccountId].IsOffBalance).ToList();
        var total = new TrialBalanceRow(Guid.Empty, "", "Total", 0, true,
            top.Sum(r => r.OpeningDt), top.Sum(r => r.OpeningCt), top.Sum(r => r.TurnoverDt), top.Sum(r => r.TurnoverCt),
            top.Sum(r => r.ClosingDt), top.Sum(r => r.ClosingCt));
        return new TrialBalance(from, to, result, total);
    }

    private static HashSet<Guid> Subtree(List<Account> accounts, Guid rootId)
    {
        var root = accounts.First(a => a.Id == rootId);
        return accounts.Where(a => a.Code == root.Code || a.Code.StartsWith(root.Code + ".", StringComparison.Ordinal)).Select(a => a.Id).ToHashSet();
    }

    private sealed class EntryRow
    {
        public DateOnly EntryDate { get; set; }
        public Guid DocumentId { get; set; }
        public string DocType { get; set; } = "";
        public string Number { get; set; } = "";
        public int LineNo { get; set; }
        public Guid? DebitAccountId { get; set; }
        public Guid? CreditAccountId { get; set; }
        public Guid? DtSc1 { get; set; }
        public Guid? DtSc2 { get; set; }
        public Guid? DtSc3 { get; set; }
        public Guid? CtSc1 { get; set; }
        public Guid? CtSc2 { get; set; }
        public Guid? CtSc3 { get; set; }
        public decimal Amount { get; set; }
        public decimal Quantity { get; set; }
        public string? CurrencyCode { get; set; }
        public decimal CurrencyAmount { get; set; }
        public string? Content { get; set; }

        public Guid?[] Dt => [DtSc1, DtSc2, DtSc3];
        public Guid?[] Ct => [CtSc1, CtSc2, CtSc3];
        public string DocumentText => $"{DocumentTypes.NameOf(DocType)} nr. {Number}";
    }

    private static async Task<List<EntryRow>> EntriesAsync(NpgsqlConnection c, Guid companyId, DateOnly from, DateOnly to, Guid[]? dtSet, Guid[]? ctSet, bool either)
    {
        var rows = await c.QueryAsync<EntryRow>("""
            select e.entry_date, e.document_id, d.doc_type, d.number, e.line_no, e.debit_account_id, e.credit_account_id,
                   e.dt_sc1, e.dt_sc2, e.dt_sc3, e.ct_sc1, e.ct_sc2, e.ct_sc3, e.amount, e.quantity, e.currency_code, e.currency_amount, e.content
              from acc.entry e join doc.document d on d.id = e.document_id
             where e.company_id = @companyId and e.entry_date between @from and @to
               and (case when @either
                         then (e.debit_account_id = any(@dtSet) or e.credit_account_id = any(@ctSet))
                         else ((@dtSet::uuid[] is null or e.debit_account_id = any(@dtSet)) and (@ctSet::uuid[] is null or e.credit_account_id = any(@ctSet)))
                    end)
             order by e.entry_date, d.created_at, d.number, e.line_no
            """, new { companyId, from, to, dtSet, ctSet, either });
        return rows.AsList();
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(NpgsqlConnection c, IEnumerable<Guid?> ids)
    {
        var arr = ids.OfType<Guid>().Distinct().ToArray();
        if (arr.Length == 0) return [];
        return (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where id = any(@arr)", new { arr }))
            .ToDictionary(x => x.Id, x => x.Name);
    }

    private static string? Join(Dictionary<Guid, string> names, Guid?[] sc)
    {
        var parts = sc.OfType<Guid>().Select(id => names.GetValueOrDefault(id, "?")).ToList();
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    public async Task<AccountCard> AccountCardAsync(Guid companyId, Guid accountId, DateOnly from, DateOnly to, SubcontoFilter? filter = null, CancellationToken ct = default)
    {
        CheckRange(from, to);
        var (c, accounts) = await OpenAsync(companyId, ct);
        await using var _ = c;
        var byId = accounts.ToDictionary(a => a.Id);
        if (!byId.TryGetValue(accountId, out var acc)) throw new NotFoundException("Contul");
        var set = Subtree(accounts, accountId);
        var setArr = set.ToArray();

        bool Match(Guid?[] sc) => filter is null || sc[filter.Position - 1] == filter.Value;
        var agg = await AggregateAsync(c, companyId, from, to, setArr);
        var openingNets = agg.Where(kv => filter is null || (filter.Position switch { 1 => kv.Key.Sc1, 2 => kv.Key.Sc2, _ => kv.Key.Sc3 }) == filter.Value)
            .Select(kv => kv.Value.Opening).ToList();

        var entries = await EntriesAsync(c, companyId, from, to, setArr, setArr, either: true);
        var names = await NamesAsync(c, entries.SelectMany(e => e.Dt.Concat(e.Ct)));

        // pentru AP desfășurat pe analitică ținem soldurile pe cheie; pentru afișare folosim Split
        var nets = agg.Where(kv => filter is null || (filter.Position switch { 1 => kv.Key.Sc1, 2 => kv.Key.Sc2, _ => kv.Key.Sc3 }) == filter.Value)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Opening);
        var (od, oc) = Split(acc.Kind, openingNets);
        var rows = new List<AccountCardRow>();
        decimal td = 0, tc = 0;
        foreach (var e in entries)
        {
            var isDt = e.DebitAccountId is { } d && set.Contains(d) && Match(e.Dt);
            var isCt = e.CreditAccountId is { } k && set.Contains(k) && Match(e.Ct);
            if (!isDt && !isCt) continue;
            decimal dt = 0, ctAmt = 0;
            if (isDt)
            {
                dt = e.Amount;
                var key = new Key(e.DebitAccountId!.Value, e.DtSc1 ?? Zero, e.DtSc2 ?? Zero, e.DtSc3 ?? Zero);
                nets[key] = nets.GetValueOrDefault(key) + e.Amount;
            }
            if (isCt)
            {
                ctAmt = e.Amount;
                var key = new Key(e.CreditAccountId!.Value, e.CtSc1 ?? Zero, e.CtSc2 ?? Zero, e.CtSc3 ?? Zero);
                nets[key] = nets.GetValueOrDefault(key) - e.Amount;
            }
            td += dt; tc += ctAmt;
            var corr = isDt && !isCt ? e.CreditAccountId : isCt && !isDt ? e.DebitAccountId : null;
            var corrText = corr is { } ci ? byId[ci].Code : isDt && isCt ? $"{byId[e.DebitAccountId!.Value].Code} / {byId[e.CreditAccountId!.Value].Code}" : "—";
            var (bd, bc) = Split(acc.Kind, nets.Values);
            rows.Add(new AccountCardRow(e.EntryDate, e.DocumentId, $"{e.DocumentText} din {e.EntryDate:dd.MM.yyyy}", e.Content, corrText,
                Join(names, isDt ? e.Dt : e.Ct), dt, ctAmt, bd, bc));
        }
        var (cd, cc) = Split(acc.Kind, nets.Values);
        return new AccountCard(acc.Display, from, to, od, oc, rows, td, tc, cd, cc);
    }

    public async Task<IReadOnlyList<JournalRow>> EntryJournalAsync(Guid companyId, DateOnly from, DateOnly to, Guid? debitAccountId = null, Guid? creditAccountId = null, CancellationToken ct = default)
    {
        CheckRange(from, to);
        var (c, accounts) = await OpenAsync(companyId, ct);
        await using var _ = c;
        var byId = accounts.ToDictionary(a => a.Id);
        var dtSet = debitAccountId is { } d ? Subtree(accounts, d).ToArray() : null;
        var ctSet = creditAccountId is { } k ? Subtree(accounts, k).ToArray() : null;
        var entries = await EntriesAsync(c, companyId, from, to, dtSet, ctSet, either: false);
        var names = await NamesAsync(c, entries.SelectMany(e => e.Dt.Concat(e.Ct)));
        return entries.Select(e => new JournalRow(e.EntryDate, e.DocumentId, e.DocumentText, e.LineNo,
            e.DebitAccountId is { } x ? byId[x].Code : null, Join(names, e.Dt),
            e.CreditAccountId is { } y ? byId[y].Code : null, Join(names, e.Ct),
            e.Amount, e.Quantity, e.CurrencyCode?.Trim(), e.CurrencyAmount, e.Content)).ToList();
    }

    public async Task<AccountAnalysis> AccountAnalysisAsync(Guid companyId, Guid accountId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        CheckRange(from, to);
        var (c, accounts) = await OpenAsync(companyId, ct);
        await using var _ = c;
        var byId = accounts.ToDictionary(a => a.Id);
        if (!byId.TryGetValue(accountId, out var acc)) throw new NotFoundException("Contul");
        var set = Subtree(accounts, accountId);
        var setArr = set.ToArray();
        var agg = await AggregateAsync(c, companyId, from, to, setArr);
        var (od, oc) = Split(acc.Kind, agg.Values.Select(v => v.Opening));
        var (cd, cc) = Split(acc.Kind, agg.Values.Select(v => v.Closing));
        var entries = await EntriesAsync(c, companyId, from, to, setArr, setArr, either: true);

        var map = new Dictionary<string, (string Name, decimal Dt, decimal Ct)>();
        void Add(Guid? corr, decimal dt, decimal ctAmt)
        {
            var code = corr is { } id ? byId[id].Code : "—";
            var name = corr is { } id2 ? byId[id2].NameRo : "(fără cont corespondent — extrabilanțier)";
            var cur = map.GetValueOrDefault(code, (name, 0m, 0m));
            map[code] = (name, cur.Item2 + dt, cur.Item3 + ctAmt);
        }
        foreach (var e in entries)
        {
            if (e.DebitAccountId is { } d && set.Contains(d)) Add(e.CreditAccountId, e.Amount, 0);
            if (e.CreditAccountId is { } k && set.Contains(k)) Add(e.DebitAccountId, 0, e.Amount);
        }
        var rows = map.OrderBy(kv => Account.SortKey(kv.Key), StringComparer.Ordinal)
            .Select(kv => new AccountAnalysisRow(kv.Key, kv.Value.Name, kv.Value.Dt, kv.Value.Ct)).ToList();
        return new AccountAnalysis(acc.Display, from, to, od, oc, rows, rows.Sum(r => r.Dt), rows.Sum(r => r.Ct), cd, cc);
    }
}
