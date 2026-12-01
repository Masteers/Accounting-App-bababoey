using System.Globalization;
using CE.Application;
using CE.Infrastructure.BankCash;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Accounting;

/// <summary>Construiește înregistrările contabile ale unui tip de document (analog modulului „Обработка проведения” din 1C).</summary>
internal interface IPostingHandler
{
    string DocType { get; }
    Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader doc);
}

/// <summary>Verificări după scrierea înregistrărilor (ex. soldul casei să nu devină negativ).</summary>
internal interface IPostingCheck
{
    Task CheckAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader doc);
}

internal sealed class ManualOperationPosting(string docType) : IPostingHandler
{
    public string DocType => docType;

    public async Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader doc) =>
        await ManualOperationService.LoadLinesAsync(c, tx, doc.Id);
}

/// <summary>
/// Motorul de postare. Totul într-o singură tranzacție: blocarea documentului → verificarea perioadei →
/// construirea și validarea înregistrărilor → scrierea lor → actualizarea rulajelor → audit → status „contabilizat”.
/// Orice eroare anulează tot. O înregistrare are un singur Dt și un singur Ct cu aceeași sumă, deci echilibrul Dt = Ct e structural.
/// </summary>
internal static class PostingEngine
{
    private static readonly Dictionary<string, IPostingHandler> Handlers =
        new IPostingHandler[]
        {
            new ManualOperationPosting(DocumentTypes.ManualOperation), new ManualOperationPosting(DocumentTypes.Import1C),
            new BankStatementPosting(), new CashOrderPosting(DocumentTypes.CashReceipt), new CashOrderPosting(DocumentTypes.CashPayment),
            new Stock.StockPosting(DocumentTypes.GoodsReceipt), new Stock.StockPosting(DocumentTypes.SalesInvoice),
            new Stock.StockPosting(DocumentTypes.StockTransfer), new Stock.StockPosting(DocumentTypes.StockWriteOff),
            new Stock.StockPosting(DocumentTypes.InventoryCount),
            new Assets.AssetPosting(DocumentTypes.AssetCommissioning), new Assets.AssetPosting(DocumentTypes.Depreciation),
            new Assets.AssetPosting(DocumentTypes.AssetDisposal),
            new Payroll.PayrollPosting(DocumentTypes.Payroll), new Payroll.PayrollPosting(DocumentTypes.PayrollPayment),
            new Closing.ClosingPosting(DocumentTypes.PeriodClosing), new Closing.ClosingPosting(DocumentTypes.FxRevaluation),
            new Closing.ClosingPosting(DocumentTypes.ResultTransfer),
        }.ToDictionary(h => h.DocType);

    private sealed class Header
    {
        public Guid Id { get; set; }
        public Guid CompanyId { get; set; }
        public string DocType { get; set; } = "";
        public string Number { get; set; } = "";
        public DateOnly DocDate { get; set; }
        public string Status { get; set; } = "";
        public bool IsMarkedDeleted { get; set; }

        public DocumentHeader ToHeader() => new()
        {
            Id = Id, CompanyId = CompanyId, DocType = DocType, Number = Number, DocDate = DocDate,
            Status = Status == "posted" ? DocumentStatus.Posted : DocumentStatus.Draft, IsMarkedDeleted = IsMarkedDeleted,
        };
    }

    private static Task EnablePostingAsync(NpgsqlConnection c, NpgsqlTransaction tx) =>
        c.ExecuteAsync("select set_config('ce.posting', 'on', true)", transaction: tx);

    private static async Task<Header> LockAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, Guid documentId) =>
        await c.QuerySingleOrDefaultAsync<Header>("""
            select id, company_id, doc_type, number, doc_date, status, is_marked_deleted
              from doc.document where id=@documentId and company_id=@companyId for update
            """, new { documentId, companyId }, tx) ?? throw new NotFoundException("Documentul");

    private static string Describe(Header h) =>
        $"{DocumentTypes.NameOf(h.DocType)} nr. {h.Number} din {h.DocDate:dd.MM.yyyy}";

    private static async Task EnsureOpenAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, DateOnly date)
    {
        if (await c.ExecuteScalarAsync<bool>("select core.is_period_closed(@companyId, @date)", new { companyId, date }, tx))
            throw new DomainException($"Perioada {date:MM.yyyy} este închisă. Documentul nu poate fi contabilizat sau anulat; folosiți un document de corecție (storno) într-o perioadă deschisă.");
    }

    public static async Task PostAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppSession session, Guid companyId, Guid documentId)
    {
        session.Demand(Permissions.PostDocuments);
        var user = session.RequireUser();
        await EnablePostingAsync(c, tx);
        var h = await LockAsync(c, tx, companyId, documentId);
        if (h.IsMarkedDeleted) throw new DomainException($"{Describe(h)} este marcat pentru ștergere și nu poate fi contabilizat.");
        await EnsureOpenAsync(c, tx, companyId, h.DocDate);
        if (h.Status == "posted") await RemoveEntriesAsync(c, tx, h);   // recontabilizare

        if (!Handlers.TryGetValue(h.DocType, out var handler))
            throw new DomainException($"Tipul de document {h.DocType} nu are reguli de contabilizare.");
        var lines = await handler.BuildEntriesAsync(c, tx, h.ToHeader());
        if (lines.Count == 0) throw new ValidationException([$"{Describe(h)} nu generează nicio înregistrare contabilă."]);
        await ValidateAsync(c, tx, companyId, lines);

        var lineNo = 0;
        foreach (var l in lines)
        {
            await c.ExecuteAsync("""
                insert into acc.entry (company_id, document_id, line_no, entry_date, debit_account_id, credit_account_id,
                       dt_sc1, dt_sc2, dt_sc3, ct_sc1, ct_sc2, ct_sc3, amount, currency_code, currency_amount, quantity, content)
                values (@companyId, @documentId, @lineNo, @date, @dt, @ct, @d1, @d2, @d3, @c1, @c2, @c3,
                        @Amount, @CurrencyCode, @CurrencyAmount, @Quantity, @Content)
                """, new
            {
                companyId, documentId, lineNo = ++lineNo, date = h.DocDate, dt = l.DebitAccountId, ct = l.CreditAccountId,
                d1 = l.DebitSubconto[0], d2 = l.DebitSubconto[1], d3 = l.DebitSubconto[2],
                c1 = l.CreditSubconto[0], c2 = l.CreditSubconto[1], c3 = l.CreditSubconto[2],
                l.Amount, l.CurrencyCode, l.CurrencyAmount, l.Quantity, l.Content,
            }, tx);
        }
        await c.ExecuteAsync("select acc.apply_document_turnover(@documentId, 1)", new { documentId }, tx);
        if (handler is IPostingCheck check) await check.CheckAsync(c, tx, h.ToHeader());
        // suma documentului: cea calculată de document (factura = valoarea cu TVA, nu și costul descărcat);
        // doar documentele fără sumă proprie (închideri, calcule) primesc suma înregistrărilor
        var total = lines.Sum(l => l.Amount);
        await c.ExecuteAsync("""
            update doc.document set status='posted', total = case when total = 0 then @total else total end, posted_at=now(), posted_by=@uid
             where id=@documentId
            """, new { documentId, total, uid = user.Id }, tx);
        await Audit.WriteAsync(c, tx, user.Id, companyId, "post", "document", documentId.ToString(), null,
            new { document = Describe(h), entries = lines.Count, total }, session.ClientInfo);
    }

    public static async Task UnpostAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppSession session, Guid companyId, Guid documentId)
    {
        session.Demand(Permissions.PostDocuments);
        await EnablePostingAsync(c, tx);
        var h = await LockAsync(c, tx, companyId, documentId);
        if (h.Status != "posted") throw new DomainException($"{Describe(h)} nu este contabilizat.");
        await EnsureOpenAsync(c, tx, companyId, h.DocDate);
        var removed = await RemoveEntriesAsync(c, tx, h);
        await c.ExecuteAsync("update doc.document set status='draft', posted_at=null, posted_by=null, updated_at=now(), updated_by=@uid where id=@documentId",
            new { documentId, uid = session.User!.Id }, tx);
        await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "unpost", "document", documentId.ToString(),
            new { document = Describe(h), entries = removed }, null, session.ClientInfo);
    }

    /// <summary>Scade rulajele și șterge înregistrările; întoarce înregistrările eliminate (pentru audit).</summary>
    private static async Task<IReadOnlyList<object>> RemoveEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, Header h)
    {
        var removed = (await c.QueryAsync("""
            select e.line_no, d.code as dt, k.code as ct, e.amount, e.quantity, e.currency_code, e.currency_amount, e.content
              from acc.entry e left join acc.account d on d.id = e.debit_account_id left join acc.account k on k.id = e.credit_account_id
             where e.document_id=@Id order by e.line_no
            """, new { h.Id }, tx)).Cast<object>().ToList();
        await c.ExecuteAsync("select acc.apply_document_turnover(@Id, -1)", new { h.Id }, tx);
        await c.ExecuteAsync("delete from acc.entry where document_id=@Id", new { h.Id }, tx);
        return removed;
    }

    private sealed class AccInfo
    {
        public Guid Id { get; set; }
        public Guid CompanyId { get; set; }
        public string Code { get; set; } = "";
        public bool IsGroup { get; set; }
        public bool IsActive { get; set; }
        public bool IsCurrency { get; set; }
        public bool IsQuantity { get; set; }
        public bool IsOffBalance { get; set; }
        public string?[] Kinds { get; } = new string?[3];
    }

    /// <summary>Regulile de validare ale înregistrărilor (DATABASE_SCHEMA §3, „Format notă”).</summary>
    internal static async Task ValidateAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, IReadOnlyList<EntryLine> lines)
    {
        var accountIds = lines.SelectMany(l => new[] { l.DebitAccountId, l.CreditAccountId }).OfType<Guid>().Distinct().ToArray();
        var accounts = (await c.QueryAsync<AccInfo>("""
            select id, company_id, code, is_group, is_active, is_currency, is_quantity, is_off_balance from acc.account where id = any(@accountIds)
            """, new { accountIds }, tx)).ToDictionary(a => a.Id);
        foreach (var s in await c.QueryAsync<(Guid AccountId, short Position, string Kind)>(
                     "select account_id, position, kind_code from acc.account_subconto where account_id = any(@accountIds)", new { accountIds }, tx))
            accounts[s.AccountId].Kinds[s.Position - 1] = s.Kind;

        var valueIds = lines.SelectMany(l => l.DebitSubconto.Concat(l.CreditSubconto)).OfType<Guid>().Distinct().ToArray();
        var values = (await c.QueryAsync<(Guid Id, Guid CompanyId, string Kind, string Name, bool IsMarkedDeleted)>(
                "select id, company_id, kind_code, name, is_marked_deleted from ref.analytic where id = any(@valueIds)", new { valueIds }, tx))
            .ToDictionary(v => v.Id);
        var currencies = (await c.QueryAsync<string>("select code from core.currency", transaction: tx)).ToHashSet();

        var errors = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var p = $"Rândul {i + 1}: ";
            AccInfo? dt = null, ct = null;
            if (l.DebitAccountId is { } d && !accounts.TryGetValue(d, out dt) || dt is not null && dt.CompanyId != companyId)
            { errors.Add(p + "contul debitor nu există în planul de conturi al firmei."); continue; }
            if (l.CreditAccountId is { } k && !accounts.TryGetValue(k, out ct) || ct is not null && ct.CompanyId != companyId)
            { errors.Add(p + "contul creditor nu există în planul de conturi al firmei."); continue; }

            if (dt is null && ct is null) { errors.Add(p + "indicați contul debitor și/sau creditor."); continue; }
            if (dt is null && !ct!.IsOffBalance) errors.Add(p + $"lipsește contul debitor (doar conturile extrabilanțiere se înregistrează cu o singură parte; {ct.Code} nu este).");
            if (ct is null && !dt!.IsOffBalance) errors.Add(p + $"lipsește contul creditor (doar conturile extrabilanțiere se înregistrează cu o singură parte; {dt.Code} nu este).");
            if (dt is not null && ct is not null && dt.IsOffBalance != ct.IsOffBalance)
                errors.Add(p + "un cont extrabilanțier nu poate corespunde cu un cont de bilanț.");

            foreach (var (acc, side, sc) in new[] { (dt, "debitor", l.DebitSubconto), (ct, "creditor", l.CreditSubconto) })
            {
                if (acc is null) { if (sc.Any(x => x is not null)) errors.Add(p + $"subconto {side} fără cont."); continue; }
                if (acc.IsGroup) errors.Add(p + $"contul {acc.Code} este cont-grup; alegeți un subcont.");
                if (!acc.IsActive) errors.Add(p + $"contul {acc.Code} este inactiv.");
                for (var j = 0; j < 3; j++)
                {
                    if (sc[j] is not { } v) continue;
                    if (acc.Kinds[j] is null) { errors.Add(p + $"contul {acc.Code} nu are subconto {j + 1}."); continue; }
                    if (!values.TryGetValue(v, out var val) || val.CompanyId != companyId)
                        errors.Add(p + $"valoarea subconto {j + 1} a contului {acc.Code} nu există.");
                    else if (val.Kind != acc.Kinds[j])
                        errors.Add(p + $"subconto {j + 1} al contului {acc.Code} trebuie să fie de tipul „{acc.Kinds[j]}”, nu „{val.Kind}”.");
                    else if (val.IsMarkedDeleted)
                        errors.Add(p + $"„{val.Name}” este marcat pentru ștergere.");
                }
            }

            if (!Money.IsValidAmount(l.Amount)) errors.Add(p + "suma trebuie să aibă cel mult 2 zecimale.");
            if (!Money.IsValidAmount(l.CurrencyAmount)) errors.Add(p + "suma în valută trebuie să aibă cel mult 2 zecimale.");
            if (!Money.IsValidQuantity(l.Quantity)) errors.Add(p + "cantitatea trebuie să aibă cel mult 4 zecimale.");
            if (l.Amount == 0 && l.Quantity == 0 && l.CurrencyAmount == 0) errors.Add(p + "suma, cantitatea și suma în valută sunt zero.");

            var currencyAcc = dt?.IsCurrency == true || ct?.IsCurrency == true;
            if (currencyAcc && string.IsNullOrEmpty(l.CurrencyCode)) errors.Add(p + "pentru conturile valutare indicați valuta.");
            if (!string.IsNullOrEmpty(l.CurrencyCode) && !currencies.Contains(l.CurrencyCode)) errors.Add(p + $"valuta {l.CurrencyCode} nu există.");
            if (!currencyAcc && (!string.IsNullOrEmpty(l.CurrencyCode) || l.CurrencyAmount != 0))
                errors.Add(p + "valuta se indică doar pentru conturile cu evidență valutară.");
            if (l.Quantity != 0 && dt?.IsQuantity != true && ct?.IsQuantity != true)
                errors.Add(p + "cantitatea se indică doar pentru conturile cu evidență cantitativă.");
        }
        if (errors.Count > 0) throw new ValidationException(errors);
    }

    public static string FormatAmount(decimal v) => v.ToString("N2", CultureInfo.GetCultureInfo("ro-RO"));
}

public sealed class PostingService(Database db, AppSession session) : IPostingService
{
    public async Task PostAsync(Guid companyId, Guid documentId, CancellationToken ct = default) =>
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await PostingEngine.PostAsync(c, tx, session, companyId, documentId);
        }, ct);

    public async Task UnpostAsync(Guid companyId, Guid documentId, CancellationToken ct = default) =>
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await PostingEngine.UnpostAsync(c, tx, session, companyId, documentId);
        }, ct);

    public async Task SetMarkedDeletedAsync(Guid companyId, Guid documentId, bool marked, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var status = await c.ExecuteScalarAsync<string?>("select status from doc.document where id=@documentId and company_id=@companyId for update",
                new { documentId, companyId }, tx) ?? throw new NotFoundException("Documentul");
            if (marked && status == "posted") await PostingEngine.UnpostAsync(c, tx, session, companyId, documentId);  // ca în 1C
            await c.ExecuteAsync("update doc.document set is_marked_deleted=@marked, updated_at=now(), updated_by=@uid, row_version=row_version+1 where id=@documentId",
                new { documentId, marked, uid = session.User!.Id }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, marked ? "mark_delete" : "unmark_delete", "document", documentId.ToString(),
                null, null, session.ClientInfo);
        }, ct);
    }

    public async Task<int> RecalculateTurnoverAsync(Guid companyId, CancellationToken ct = default)
    {
        session.Demand(Permissions.RecalculateTotals);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await c.ExecuteAsync("lock table acc.turnover in share row exclusive mode", transaction: tx);
            await c.ExecuteAsync(ExpectedTurnoverSql, new { companyId }, tx);
            var diff = await c.ExecuteScalarAsync<int>("""
                select count(*) from expected_turnover x
                  full join (select * from acc.turnover where company_id=@companyId) t
                    using (company_id, account_id, period, sc1, sc2, sc3, currency_code)
                 where x.dt is distinct from t.dt or x.ct is distinct from t.ct or x.qty_dt is distinct from t.qty_dt
                    or x.qty_ct is distinct from t.qty_ct or x.cur_dt is distinct from t.cur_dt or x.cur_ct is distinct from t.cur_ct
                """, new { companyId }, tx);
            if (diff > 0)
            {
                await c.ExecuteAsync("""
                    delete from acc.turnover where company_id=@companyId;
                    insert into acc.turnover (company_id, account_id, period, sc1, sc2, sc3, currency_code, dt, ct, qty_dt, qty_ct, cur_dt, cur_ct)
                    select company_id, account_id, period, sc1, sc2, sc3, currency_code, dt, ct, qty_dt, qty_ct, cur_dt, cur_ct from expected_turnover;
                    """, new { companyId }, tx);
            }
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "recalculate_turnover", "turnover", null, null, new { differences = diff }, session.ClientInfo);
            return diff;
        }, ct: ct);
    }

    /// <summary>Rulajele așteptate, calculate direct din înregistrări (aceeași regulă ca acc.apply_document_turnover).</summary>
    internal const string ExpectedTurnoverSql = """
        create temp table expected_turnover on commit drop as
        select company_id, account_id, period, sc1, sc2, sc3, cur as currency_code,
               sum(dt)::numeric(18,2) dt, sum(ct)::numeric(18,2) ct, sum(qty_dt)::numeric(18,4) qty_dt, sum(qty_ct)::numeric(18,4) qty_ct,
               sum(cur_dt)::numeric(18,2) cur_dt, sum(cur_ct)::numeric(18,2) cur_ct
          from (select e.company_id, e.period, e.debit_account_id account_id,
                       coalesce(e.dt_sc1, '00000000-0000-0000-0000-000000000000') sc1, coalesce(e.dt_sc2, '00000000-0000-0000-0000-000000000000') sc2,
                       coalesce(e.dt_sc3, '00000000-0000-0000-0000-000000000000') sc3,
                       case when a.is_currency then coalesce(e.currency_code, '') else '' end cur,
                       e.amount dt, 0::numeric ct, case when a.is_quantity then e.quantity else 0 end qty_dt, 0::numeric qty_ct,
                       case when a.is_currency then e.currency_amount else 0 end cur_dt, 0::numeric cur_ct
                  from acc.entry e join acc.account a on a.id = e.debit_account_id where e.company_id = @companyId
                union all
                select e.company_id, e.period, e.credit_account_id,
                       coalesce(e.ct_sc1, '00000000-0000-0000-0000-000000000000'), coalesce(e.ct_sc2, '00000000-0000-0000-0000-000000000000'),
                       coalesce(e.ct_sc3, '00000000-0000-0000-0000-000000000000'),
                       case when a.is_currency then coalesce(e.currency_code, '') else '' end,
                       0, e.amount, 0, case when a.is_quantity then e.quantity else 0 end,
                       0, case when a.is_currency then e.currency_amount else 0 end
                  from acc.entry e join acc.account a on a.id = e.credit_account_id where e.company_id = @companyId) x
         group by company_id, account_id, period, sc1, sc2, sc3, cur
        having sum(dt) <> 0 or sum(ct) <> 0 or sum(qty_dt) <> 0 or sum(qty_ct) <> 0 or sum(cur_dt) <> 0 or sum(cur_ct) <> 0
        """;
}
