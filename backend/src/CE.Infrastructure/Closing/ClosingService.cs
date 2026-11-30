using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.BankCash;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Closing;

internal static class ClosingCalc
{
    private static readonly Guid Z = Guid.Empty;

    private static Guid?[] Sc(Guid s1, Guid s2, Guid s3) => [s1 == Z ? null : s1, s2 == Z ? null : s2, s3 == Z ? null : s3];

    /// <summary>Înregistrările documentului de închidere, calculate din soldurile la data documentului (fără documentul însuși).</summary>
    public static async Task<List<EntryLine>> BuildAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, ClosingDocument d, Guid? self)
    {
        var accounts = await ChartService.LoadAsync(c, tx, companyId);
        var byId = accounts.ToDictionary(a => a.Id);
        var byCode = accounts.ToDictionary(a => a.Code);
        Account Need(string code) => byCode.TryGetValue(code, out var a) ? a : throw new DomainException($"Contul {code} lipsește din planul de conturi.");
        var date = d.Header.DocDate;
        var month = new DateOnly(date.Year, date.Month, 1);
        // soldurile pe cont + subconto (+ valută) la sfârșitul zilei, fără documentul curent
        var rows = (await c.QueryAsync<(Guid Acc, Guid S1, Guid S2, Guid S3, string Cur, decimal Net, decimal CurNet)>("""
            with t as (
              select account_id, sc1, sc2, sc3, currency_code cur, dt - ct net, cur_dt - cur_ct curnet from acc.turnover
               where company_id=@co and period < @month
              union all
              select debit_account_id, coalesce(dt_sc1, @z), coalesce(dt_sc2, @z), coalesce(dt_sc3, @z), coalesce(currency_code, ''), amount, currency_amount
                from acc.entry where company_id=@co and entry_date between @month and @date and debit_account_id is not null and document_id <> @self
              union all
              select credit_account_id, coalesce(ct_sc1, @z), coalesce(ct_sc2, @z), coalesce(ct_sc3, @z), coalesce(currency_code, ''), -amount, -currency_amount
                from acc.entry where company_id=@co and entry_date between @month and @date and credit_account_id is not null and document_id <> @self)
            select t.account_id, sc1, sc2, sc3, case when a.is_currency then cur else '' end, sum(net), sum(case when a.is_currency then curnet else 0 end)
              from t join acc.account a on a.id = t.account_id
             group by 1, 2, 3, 4, 5 having sum(net) <> 0 or sum(case when a.is_currency then curnet else 0 end) <> 0
            """, new { co = companyId, month, date, z = Z, self = self ?? Z }, tx)).AsList();
        var result = new List<EntryLine>();
        EntryLine E(Account dt, Guid?[] dsc, Account ct, Guid?[] csc, decimal amount, string content) => new()
        {
            DebitAccountId = dt.Id, DebitSubconto = dsc, CreditAccountId = ct.Id, CreditSubconto = csc, Amount = amount, Content = content,
        };

        switch (d.Header.DocType)
        {
            case DocumentTypes.PeriodClosing:
            {
                var res = d.ResultAccountId is { } r ? byId[r] : Need("351");
                decimal resultNet = rows.Where(x => x.Acc == res.Id).Sum(x => x.Net);
                foreach (var x in rows.Where(x => byId[x.Acc].Code[0] is '6' or '7' && !byId[x.Acc].IsOffBalance).OrderBy(x => byId[x.Acc].Code, StringComparer.Ordinal))
                {
                    var a = byId[x.Acc];
                    var sc = Sc(x.S1, x.S2, x.S3);
                    if (x.Net < 0) result.Add(E(a, sc, res, new Guid?[3], -x.Net, $"Închiderea contului {a.Code}"));
                    else result.Add(E(res, new Guid?[3], a, sc, x.Net, $"Închiderea contului {a.Code}"));
                    resultNet += x.Net;
                }
                if (d.TransferNet && resultNet != 0)
                {
                    if (resultNet < 0) result.Add(E(res, new Guid?[3], Need("333.1"), new Guid?[3], -resultNet, "Profitul net al perioadei"));
                    else result.Add(E(Need("333.2"), new Guid?[3], res, new Guid?[3], resultNet, "Pierderea netă a perioadei"));
                }
                break;
            }
            case DocumentTypes.ResultTransfer:
            {
                var profit = Need("333.1"); var loss = Need("333.2");
                var p = rows.Where(x => x.Acc == profit.Id).Sum(x => x.Net);
                var l = rows.Where(x => x.Acc == loss.Id).Sum(x => x.Net);
                if (p < 0) result.Add(E(profit, new Guid?[3], Need("332.1"), new Guid?[3], -p, "Transferul profitului net în profitul nerepartizat al anilor precedenți"));
                if (l > 0) result.Add(E(Need("332.2"), new Guid?[3], loss, new Guid?[3], l, "Transferul pierderii nete în pierderea neacoperită a anilor precedenți"));
                break;
            }
            case DocumentTypes.FxRevaluation:
            {
                var gain = d.FxGainAccountId is { } g ? byId[g] : Need("622.1");
                var lossAcc = d.FxLossAccountId is { } lo ? byId[lo] : Need("722.1");
                var currencyRows = rows.Where(x => x.Cur.Length > 0 && x.Cur.Trim() != "MDL").ToList();
                var rates = new Dictionary<string, decimal>();
                var missing = new List<string>();
                foreach (var cur in currencyRows.Select(x => x.Cur.Trim()).Distinct())
                {
                    var rate = await c.QuerySingleOrDefaultAsync<(decimal Rate, int Mult)?>("""
                        select rate, multiplier from core.currency_rate where currency_code=@cur and rate_date <= @date order by rate_date desc limit 1
                        """, new { cur, date }, tx);
                    if (rate is { } rr) rates[cur] = rr.Rate / rr.Mult; else missing.Add(cur);
                }
                if (missing.Count > 0)
                    throw new DomainException($"Lipsește cursul valutar la {date:dd.MM.yyyy} pentru: {string.Join(", ", missing)}. Descărcați cursul BNM (Nomenclatoare → Valute).");
                foreach (var x in currencyRows)
                {
                    var a = byId[x.Acc];
                    var cur = x.Cur.Trim();
                    var target = decimal.Round(x.CurNet * rates[cur], 2, MidpointRounding.AwayFromZero);
                    var diff = target - x.Net;
                    if (diff == 0) continue;
                    var sc = Sc(x.S1, x.S2, x.S3);
                    var line = diff > 0
                        ? E(a, sc, gain, new Guid?[3], diff, $"Diferență de curs favorabilă {cur} {rates[cur]:0.####}")
                        : E(lossAcc, new Guid?[3], a, sc, -diff, $"Diferență de curs nefavorabilă {cur} {rates[cur]:0.####}");
                    line.CurrencyCode = cur;
                    result.Add(line);
                }
                break;
            }
        }
        if (result.Count == 0)
            throw new DomainException(d.Header.DocType switch
            {
                DocumentTypes.PeriodClosing => "Conturile de venituri și cheltuieli nu au sold la această dată; nu este nimic de închis.",
                DocumentTypes.ResultTransfer => "Conturile 333.1 / 333.2 nu au sold la această dată.",
                _ => "Nu există solduri valutare de reevaluat (sau sunt deja la cursul zilei).",
            });
        return result;
    }
}

public sealed class ClosingService(Database db, AppSession session) : IClosingService
{
    private sealed class Row
    {
        public Guid? ResultAccountId { get; set; }
        public bool TransferNet { get; set; }
        public Guid? FxGainAccountId { get; set; }
        public Guid? FxLossAccountId { get; set; }
    }

    internal static async Task<ClosingDocument> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var type = await c.ExecuteScalarAsync<string?>("select doc_type from doc.document where id=@id and company_id=@companyId", new { id, companyId }, tx)
                   ?? throw new NotFoundException("Documentul");
        var h = await DocumentStore.LoadHeaderAsync(c, tx, companyId, id, type);
        var r = await c.QuerySingleAsync<Row>("select result_account_id, transfer_net, fx_gain_account_id, fx_loss_account_id from doc.closing_header where document_id=@id", new { id }, tx);
        return new ClosingDocument
        {
            Header = h.ToHeader(), ResultAccountId = r.ResultAccountId, TransferNet = r.TransferNet, FxGainAccountId = r.FxGainAccountId, FxLossAccountId = r.FxLossAccountId,
        };
    }

    public async Task<ClosingDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadAsync(c, null, companyId, id);
    }

    public async Task<ClosingDocument> SaveAsync(ClosingDocument doc, bool post, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        if (post) session.Demand(Permissions.PostDocuments);
        var h = doc.Header;
        if (!DocumentTypes.ClosingTypes.Contains(h.DocType)) throw new DomainException("Tip de document necunoscut.");
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, h.CompanyId);
            var id = await DocumentStore.SaveHeaderAsync(c, tx, session, h, 0, post);
            var kind = h.DocType switch { DocumentTypes.FxRevaluation => "fx_revaluation", DocumentTypes.ResultTransfer => "result_transfer", _ => "income_expense" };
            await c.ExecuteAsync("""
                delete from doc.closing_header where document_id=@id;
                insert into doc.closing_header (document_id, kind, result_account_id, transfer_net, fx_gain_account_id, fx_loss_account_id)
                values (@id, @kind, @ResultAccountId, @TransferNet, @FxGainAccountId, @FxLossAccountId);
                """, new { id, kind, doc.ResultAccountId, doc.TransferNet, doc.FxGainAccountId, doc.FxLossAccountId }, tx);
            if (post) await PostingEngine.PostAsync(c, tx, session, h.CompanyId, id);
            return await LoadAsync(c, tx, h.CompanyId, id);
        }, ct: ct), h.Number, h.DocDate.Year);
    }

    public async Task<IReadOnlyList<JournalRow>> PreviewAsync(ClosingDocument doc, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, doc.Header.CompanyId);
        var lines = await ClosingCalc.BuildAsync(c, null, doc.Header.CompanyId, doc, doc.Header.IsNew ? null : doc.Header.Id);
        var codes = (await ChartService.LoadAsync(c, null, doc.Header.CompanyId)).ToDictionary(a => a.Id, a => a.Code);
        var ids = lines.SelectMany(l => l.DebitSubconto.Concat(l.CreditSubconto)).OfType<Guid>().Distinct().ToArray();
        var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where id = any(@ids)", new { ids })).ToDictionary(x => x.Id, x => x.Name);
        string? N(Guid?[] s) => s.OfType<Guid>().Select(g => names.GetValueOrDefault(g, "?")).DefaultIfEmpty().Aggregate((a, b) => a + "; " + b);
        var n = 0;
        return lines.Select(l => new JournalRow(doc.Header.DocDate, doc.Header.Id, DocumentTypes.NameOf(doc.Header.DocType), ++n,
            codes.GetValueOrDefault(l.DebitAccountId ?? Guid.Empty), N(l.DebitSubconto), codes.GetValueOrDefault(l.CreditAccountId ?? Guid.Empty), N(l.CreditSubconto),
            l.Amount, 0, l.CurrencyCode, 0, l.Content)).ToList();
    }
}

internal sealed class ClosingPosting(string docType) : IPostingHandler
{
    public string DocType => docType;

    public async Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader h)
    {
        var d = await ClosingService.LoadAsync(c, tx, h.CompanyId, h.Id);
        return await ClosingCalc.BuildAsync(c, tx, h.CompanyId, d, h.Id);
    }
}
