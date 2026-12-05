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

namespace CE.Infrastructure.Stock;

/// <summary>Poziția articolului și a gestionarului în analitica unui cont de stoc (ex. 217.1: 1 = articol, 2 = gestionar).</summary>
internal readonly record struct StockLayout(int ItemPos, int WarehousePos)
{
    private static readonly string[] ItemKinds = ["item", "material", "universal"];

    public static StockLayout? Of(Account a)
    {
        var ip = Array.FindIndex(a.Subconto, k => k is not null && ItemKinds.Contains(k));
        if (ip < 0 || !a.IsQuantity) return null;
        return new StockLayout(ip + 1, Array.IndexOf(a.Subconto, "accountable") + 1);   // 0 = fără gestionar
    }

    /// <summary>Valorile subconto pentru un cont: articolul, gestionarul, partenerul, contractul pe pozițiile corespunzătoare.</summary>
    public static Guid?[] Fill(Account a, Guid? item = null, Guid? warehouse = null, Guid? counterparty = null, Guid? contract = null)
    {
        var r = new Guid?[3];
        for (var i = 0; i < 3; i++)
            r[i] = a.Subconto[i] switch
            {
                "item" or "material" or "universal" => item,
                "accountable" => warehouse,
                "counterparty" => counterparty,
                "contract" => contract,
                _ => null,
            };
        return r;
    }
}

internal static class StockQueries
{
    private static readonly Guid Z = Guid.Empty;

    /// <summary>Sold (cantitate, valoare) pe cont + articol (+ gestionar), inclusiv înregistrările din ziua dată.</summary>
    public static async Task<(decimal Q, decimal A)> BalanceAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Account acc,
        Guid item, Guid? wh, DateOnly date)
    {
        var l = StockLayout.Of(acc) ?? throw new DomainException($"Contul {acc.Code} nu are evidență cantitativă pe articole.");
        var month = new DateOnly(date.Year, date.Month, 1);
        var whT = l.WarehousePos > 0 && wh is not null ? $" and sc{l.WarehousePos} = @wh" : "";
        var whD = l.WarehousePos > 0 && wh is not null ? $" and dt_sc{l.WarehousePos} = @wh" : "";
        var whC = l.WarehousePos > 0 && wh is not null ? $" and ct_sc{l.WarehousePos} = @wh" : "";
        var r = await c.QuerySingleAsync<(decimal Q, decimal A)>($"""
            select coalesce((select sum(qty_dt - qty_ct) from acc.turnover where company_id=@co and account_id=@a and period < @month and sc{l.ItemPos} = @item{whT}), 0)
                 + coalesce((select sum(quantity) from acc.entry where company_id=@co and debit_account_id=@a and entry_date between @month and @date and dt_sc{l.ItemPos} = @item{whD}), 0)
                 - coalesce((select sum(quantity) from acc.entry where company_id=@co and credit_account_id=@a and entry_date between @month and @date and ct_sc{l.ItemPos} = @item{whC}), 0),
                   coalesce((select sum(dt - ct) from acc.turnover where company_id=@co and account_id=@a and period < @month and sc{l.ItemPos} = @item{whT}), 0)
                 + coalesce((select sum(amount) from acc.entry where company_id=@co and debit_account_id=@a and entry_date between @month and @date and dt_sc{l.ItemPos} = @item{whD}), 0)
                 - coalesce((select sum(amount) from acc.entry where company_id=@co and credit_account_id=@a and entry_date between @month and @date and ct_sc{l.ItemPos} = @item{whC}), 0)
            """, new { co = companyId, a = acc.Id, month, date, item, wh }, tx);
        return r;
    }
}

public sealed class StockService(Database db, AppSession session) : IStockService
{
    private sealed class HeadRow
    {
        public Guid? CounterpartyId { get; set; }
        public Guid? ContractId { get; set; }
        public Guid? WarehouseId { get; set; }
        public Guid? WarehouseToId { get; set; }
        public Guid? SettlementAccountId { get; set; }
        public Guid? VatAccountId { get; set; }
        public Guid? CorrAccountId { get; set; }
        public Guid? ShortageAccountId { get; set; }
        public string? PartnerDocNo { get; set; }
        public DateOnly? PartnerDocDate { get; set; }
        public bool PricesIncludeVat { get; set; }
        public string? FiscalInvoiceNo { get; set; }
    }

    internal static async Task<StockDocument> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var type = await c.ExecuteScalarAsync<string?>("select doc_type from doc.document where id=@id and company_id=@companyId", new { id, companyId }, tx)
                   ?? throw new NotFoundException("Documentul");
        var h = await DocumentStore.LoadHeaderAsync(c, tx, companyId, id, type);
        var r = await c.QuerySingleAsync<HeadRow>("""
            select counterparty_id, contract_id, warehouse_id, warehouse_to_id, settlement_account_id, vat_account_id, corr_account_id,
                   shortage_account_id, partner_doc_no, partner_doc_date, prices_include_vat, fiscal_invoice_no
              from doc.stock_doc where document_id=@id
            """, new { id }, tx);
        var lines = await c.QueryAsync<StockLine>("""
            select item_id, account_id, revenue_account_id, cost_account_id, quantity, quantity_book, price, amount, vat_rate, vat_amount, vat_exempt
              from doc.stock_doc_line where document_id=@id order by line_no
            """, new { id }, tx);
        return new StockDocument
        {
            Header = h.ToHeader(), CounterpartyId = r.CounterpartyId, ContractId = r.ContractId, WarehouseId = r.WarehouseId,
            WarehouseToId = r.WarehouseToId, SettlementAccountId = r.SettlementAccountId, VatAccountId = r.VatAccountId, CorrAccountId = r.CorrAccountId,
            ShortageAccountId = r.ShortageAccountId, PartnerDocNo = r.PartnerDocNo, PartnerDocDate = r.PartnerDocDate, PricesIncludeVat = r.PricesIncludeVat,
            FiscalInvoiceNo = r.FiscalInvoiceNo,
            Lines = lines.AsList(),
        };
    }

    public async Task<StockDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadAsync(c, null, companyId, id);
    }

    private static List<string> Validate(StockDocument d, Dictionary<Guid, Account> acc, Guid companyId)
    {
        var e = new List<string>();
        var t = d.Header.DocType;
        Account? A(Guid? id, string what, bool required = true)
        {
            if (id is null) { if (required) e.Add($"Indicați {what}."); return null; }
            if (!acc.TryGetValue(id.Value, out var a) || a.CompanyId != companyId) { e.Add($"{what}: contul nu există în planul firmei."); return null; }
            if (a.IsGroup) e.Add($"{what}: {a.Code} este cont-grup.");
            return a;
        }
        if (t is DocumentTypes.GoodsReceipt or DocumentTypes.SalesInvoice)
        {
            if (d.CounterpartyId is null) e.Add(t == DocumentTypes.GoodsReceipt ? "Indicați furnizorul." : "Indicați cumpărătorul.");
            A(d.SettlementAccountId, "contul de decontări");
            if (d.Lines.Any(l => l.VatAmount != 0)) A(d.VatAccountId, "contul TVA");
        }
        if (t == DocumentTypes.StockTransfer)
        {
            if (d.WarehouseToId is null) e.Add("Indicați gestiunea de destinație.");
            if (d.WarehouseToId is not null && d.WarehouseToId == d.WarehouseId) e.Add("Gestiunea de destinație coincide cu cea de origine.");
        }
        if (t == DocumentTypes.StockWriteOff) A(d.CorrAccountId, "contul de cheltuieli");
        if (t == DocumentTypes.InventoryCount) { A(d.CorrAccountId, "contul veniturilor din plusuri"); A(d.ShortageAccountId, "contul cheltuielilor din lipsuri"); }
        if (d.Lines.Count == 0) e.Add("Documentul nu are niciun rând.");
        for (var i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var p = $"Rândul {i + 1}: ";
            var stockAcc = A(l.AccountId, p + "contul", required: t != DocumentTypes.SalesInvoice);
            var layout = stockAcc is null ? null : StockLayout.Of(stockAcc);
            if (t != DocumentTypes.GoodsReceipt && t != DocumentTypes.SalesInvoice && stockAcc is not null && layout is null)
                e.Add(p + $"contul {stockAcc.Code} nu are evidență cantitativă pe articole.");
            if (layout is { WarehousePos: > 0 } && d.WarehouseId is null) e.Add(p + "indicați gestiunea (gestionarul).");
            if (l.ItemId is null && (layout is not null || t == DocumentTypes.SalesInvoice)) e.Add(p + "indicați articolul.");
            if (t == DocumentTypes.InventoryCount ? l.Quantity < 0 : l.Quantity <= 0) e.Add(p + "cantitatea trebuie să fie pozitivă.");
            if (l.Price < 0) e.Add(p + "prețul nu poate fi negativ.");
            if (!Money.IsValidQuantity(l.Quantity) || decimal.Round(l.Price, 6) != l.Price) e.Add(p + "cantitatea are max. 4 zecimale, prețul max. 6.");
            if (t == DocumentTypes.SalesInvoice)
            {
                A(l.RevenueAccountId, p + "contul de venituri");
                if (layout is not null) A(l.CostAccountId, p + "contul costului vânzărilor");
            }
        }
        return e;
    }

    public async Task<StockDocument> SaveAsync(StockDocument doc, bool post, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        if (post) session.Demand(Permissions.PostDocuments);
        var h = doc.Header;
        if (!DocumentTypes.StockTypes.Contains(h.DocType)) throw new DomainException("Tip de document de stoc necunoscut.");
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, h.CompanyId);
            return await SaveCoreAsync(c, tx, session, doc, post);
        }, ct: ct), h.Number, h.DocDate.Year);
    }

    /// <summary>Validează și scrie documentul în tranzacția dată (folosit și de importul din PDF). Drepturile se verifică de apelant.</summary>
    internal static async Task<StockDocument> SaveCoreAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppSession session, StockDocument doc, bool post)
    {
        var h = doc.Header;
        if (!DocumentTypes.StockTypes.Contains(h.DocType)) throw new DomainException("Tip de document de stoc necunoscut.");
        doc.Recalculate();
        {
            var accounts = (await ChartService.LoadAsync(c, tx, h.CompanyId)).ToDictionary(a => a.Id);
            var errors = Validate(doc, accounts, h.CompanyId);
            if (errors.Count > 0) throw new ValidationException(errors);
            var id = await DocumentStore.SaveHeaderAsync(c, tx, session, h, doc.Total, post);
            await c.ExecuteAsync("""
                delete from doc.stock_doc_line where document_id=@id;
                delete from doc.stock_doc where document_id=@id;
                insert into doc.stock_doc (document_id, counterparty_id, contract_id, warehouse_id, warehouse_to_id, settlement_account_id, vat_account_id,
                       corr_account_id, shortage_account_id, partner_doc_no, partner_doc_date, prices_include_vat, fiscal_invoice_no)
                values (@id, @CounterpartyId, @ContractId, @WarehouseId, @WarehouseToId, @SettlementAccountId, @VatAccountId, @CorrAccountId,
                        @ShortageAccountId, @no, @PartnerDocDate, @PricesIncludeVat, @fiscal);
                """, new { id, doc.CounterpartyId, doc.ContractId, doc.WarehouseId, doc.WarehouseToId, doc.SettlementAccountId, doc.VatAccountId,
                           doc.CorrAccountId, doc.ShortageAccountId, no = string.IsNullOrWhiteSpace(doc.PartnerDocNo) ? null : doc.PartnerDocNo.Trim(),
                           doc.PartnerDocDate, doc.PricesIncludeVat,
                           fiscal = string.IsNullOrWhiteSpace(doc.FiscalInvoiceNo) ? null : doc.FiscalInvoiceNo.Trim().ToUpperInvariant() }, tx);
            var n = 0;
            foreach (var l in doc.Lines)
                await c.ExecuteAsync("""
                    insert into doc.stock_doc_line (document_id, line_no, item_id, account_id, revenue_account_id, cost_account_id, quantity, quantity_book,
                           price, amount, vat_rate, vat_amount, vat_exempt)
                    values (@id, @n, @ItemId, @AccountId, @RevenueAccountId, @CostAccountId, @Quantity, @QuantityBook, @Price, @Amount, @VatRate, @VatAmount, @VatExempt)
                    """, new { id, n = ++n, l.ItemId, l.AccountId, l.RevenueAccountId, l.CostAccountId, l.Quantity, l.QuantityBook, l.Price, l.Amount, l.VatRate, l.VatAmount, l.VatExempt }, tx);
            if (post) await PostingEngine.PostAsync(c, tx, session, h.CompanyId, id);
            return await LoadAsync(c, tx, h.CompanyId, id);
        }
    }

    public async Task<(decimal Quantity, decimal Amount)> BalanceAsync(Guid companyId, Guid accountId, Guid itemId, Guid? warehouseId, DateOnly date, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var acc = (await ChartService.LoadAsync(c, null, companyId)).First(a => a.Id == accountId);
        return await StockQueries.BalanceAsync(c, null, companyId, acc, itemId, warehouseId, date);
    }

    public async Task<DateOnly?> SequenceBrokenFromAsync(Guid companyId, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        return await c.ExecuteScalarAsync<DateOnly?>("select broken_from from doc.stock_sequence where company_id=@companyId", new { companyId });
    }

    public async Task<int> RestoreSequenceAsync(Guid companyId, DateOnly? from = null, CancellationToken ct = default)
    {
        session.Demand(Permissions.PostDocuments);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await c.ExecuteAsync("select pg_advisory_xact_lock(hashtextextended('stockseq:' || @companyId::text, 0))", new { companyId }, tx);
            from ??= await c.ExecuteScalarAsync<DateOnly?>("select broken_from from doc.stock_sequence where company_id=@companyId", new { companyId }, tx);
            if (from is null) return 0;
            var docs = (await c.QueryAsync<Guid>("""
                select id from doc.document where company_id=@companyId and status='posted' and doc_type = any(@types) and doc_date >= @from
                 order by doc_date, created_at, number
                """, new { companyId, types = DocumentTypes.CostDependentTypes, from }, tx)).AsList();
            // întâi se anulează toate (de la cel mai nou), apoi se recontabilizează în ordine cronologică
            for (var i = docs.Count - 1; i >= 0; i--) await PostingEngine.UnpostAsync(c, tx, session, companyId, docs[i]);
            foreach (var d in docs) await PostingEngine.PostAsync(c, tx, session, companyId, d);
            await c.ExecuteAsync("delete from doc.stock_sequence where company_id=@companyId", new { companyId }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "restore_sequence", "document", null, null,
                new { from = from.Value.ToString("yyyy-MM-dd"), documents = docs.Count }, session.ClientInfo);
            return docs.Count;
        }, ct: ct);
    }

    // ------------------------------------------------------------------ rapoarte

    private async Task<(NpgsqlConnection C, List<Account> Accounts)> OpenReportAsync(Guid companyId)
    {
        session.Demand(Permissions.ViewReports);
        var c = await db.OpenAsync();
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (c, await ChartService.LoadAsync(c, null, companyId));
    }

    public async Task<IReadOnlyList<StockBalanceRow>> StockBalanceAsync(Guid companyId, Guid accountId, DateOnly date, Guid? warehouseId = null, CancellationToken ct = default)
    {
        var (c, accounts) = await OpenReportAsync(companyId);
        await using var _ = c;
        var root = accounts.First(a => a.Id == accountId);
        var set = accounts.Where(a => (a.Code == root.Code || a.Code.StartsWith(root.Code + ".")) && StockLayout.Of(a) is not null).ToDictionary(a => a.Id);
        var month = new DateOnly(date.Year, date.Month, 1);
        var rows = await c.QueryAsync<(Guid Acc, Guid Sc1, Guid Sc2, Guid Sc3, decimal Q, decimal A)>("""
            with t as (
              select account_id, sc1, sc2, sc3, qty_dt - qty_ct q, dt - ct a from acc.turnover
               where company_id=@co and account_id = any(@ids) and period < @month
              union all
              select debit_account_id, coalesce(dt_sc1, @z), coalesce(dt_sc2, @z), coalesce(dt_sc3, @z), quantity, amount from acc.entry
               where company_id=@co and debit_account_id = any(@ids) and entry_date between @month and @date
              union all
              select credit_account_id, coalesce(ct_sc1, @z), coalesce(ct_sc2, @z), coalesce(ct_sc3, @z), -quantity, -amount from acc.entry
               where company_id=@co and credit_account_id = any(@ids) and entry_date between @month and @date)
            select account_id, sc1, sc2, sc3, sum(q), sum(a) from t group by 1, 2, 3, 4 having sum(q) <> 0 or sum(a) <> 0
            """, new { co = companyId, ids = set.Keys.ToArray(), month, date, z = Guid.Empty });
        var list = rows.Select(r =>
        {
            var a = set[r.Acc];
            var l = StockLayout.Of(a)!.Value;
            var sc = new[] { r.Sc1, r.Sc2, r.Sc3 };
            return (a, Item: sc[l.ItemPos - 1], Wh: l.WarehousePos > 0 ? sc[l.WarehousePos - 1] : Guid.Empty, r.Q, r.A);
        }).Where(x => warehouseId is null || x.Wh == warehouseId).ToList();
        var ids = list.SelectMany(x => new[] { x.Item, x.Wh }).Where(g => g != Guid.Empty).Distinct().ToArray();
        var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where id = any(@ids)", new { ids })).ToDictionary(x => x.Id, x => x.Name);
        string N(Guid g) => g == Guid.Empty ? "(nedefinit)" : names.GetValueOrDefault(g, "?");
        return list.Select(x => new StockBalanceRow(x.a.Id, x.a.Code, x.Item == Guid.Empty ? null : x.Item, N(x.Item), x.Wh == Guid.Empty ? null : x.Wh, N(x.Wh), x.Q, x.A))
            .OrderBy(r => r.Account, StringComparer.Ordinal).ThenBy(r => r.Warehouse).ThenBy(r => r.Item).ToList();
    }

    public async Task<IReadOnlyList<ItemCardRow>> ItemCardAsync(Guid companyId, Guid accountId, Guid itemId, Guid? warehouseId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
        var (c, accounts) = await OpenReportAsync(companyId);
        await using var _ = c;
        var acc = accounts.First(a => a.Id == accountId);
        var l = StockLayout.Of(acc) ?? throw new ValidationException([$"Contul {acc.Code} nu are evidență cantitativă pe articole."]);
        var (q, a) = await StockQueries.BalanceAsync(c, null, companyId, acc, itemId, warehouseId, from.AddDays(-1));
        var rows = new List<ItemCardRow> { new(from, null, "Sold inițial", null, 0, 0, 0, 0, q, a, true) };
        var wh = l.WarehousePos > 0 && warehouseId is not null;
        var entries = await c.QueryAsync<(DateOnly Date, Guid Doc, string Type, string Number, Guid? Dt, Guid? Ct, Guid? D1, Guid? D2, Guid? D3, Guid? C1, Guid? C2, Guid? C3, decimal Qty, decimal Amount, string? Content)>("""
            select e.entry_date, e.document_id, d.doc_type, d.number, e.debit_account_id, e.credit_account_id, e.dt_sc1, e.dt_sc2, e.dt_sc3,
                   e.ct_sc1, e.ct_sc2, e.ct_sc3, e.quantity, e.amount, e.content
              from acc.entry e join doc.document d on d.id = e.document_id
             where e.company_id=@co and e.entry_date between @from and @to and (e.debit_account_id=@acc or e.credit_account_id=@acc)
             order by e.entry_date, d.created_at, e.line_no
            """, new { co = companyId, from, to, acc = accountId });
        decimal tiq = 0, tia = 0, toq = 0, toa = 0;
        foreach (var e in entries)
        {
            var dsc = new[] { e.D1, e.D2, e.D3 };
            var csc = new[] { e.C1, e.C2, e.C3 };
            var isIn = e.Dt == accountId && dsc[l.ItemPos - 1] == itemId && (!wh || dsc[l.WarehousePos - 1] == warehouseId);
            var isOut = e.Ct == accountId && csc[l.ItemPos - 1] == itemId && (!wh || csc[l.WarehousePos - 1] == warehouseId);
            if (isIn == isOut) continue;   // nicio legătură sau transfer intern în aceeași selecție
            if (isIn) { q += e.Qty; a += e.Amount; tiq += e.Qty; tia += e.Amount; }
            else { q -= e.Qty; a -= e.Amount; toq += e.Qty; toa += e.Amount; }
            rows.Add(new ItemCardRow(e.Date, e.Doc, $"{DocumentTypes.NameOf(e.Type)} nr. {e.Number}", e.Content,
                isIn ? e.Qty : 0, isIn ? e.Amount : 0, isOut ? e.Qty : 0, isOut ? e.Amount : 0, q, a, false));
        }
        rows.Add(new ItemCardRow(to, null, "Rulaje și sold final", null, tiq, tia, toq, toa, q, a, true));
        return rows;
    }

    public async Task<IReadOnlyList<SalesRow>> SalesRegisterAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (c, _) = await OpenReportAsync(companyId);
        await using var __ = c;
        return (await c.QueryAsync<SalesRow>("""
            select d.doc_date as date, d.id as documentid, d.number, coalesce(p.name, '') as customer,
                   coalesce(sum(l.amount), 0) as net, coalesce(sum(l.vat_amount), 0) as vat, coalesce(sum(l.amount + l.vat_amount), 0) as total,
                   d.status = 'posted' as posted
              from doc.document d join doc.stock_doc s on s.document_id = d.id
              left join ref.analytic p on p.id = s.counterparty_id
              left join doc.stock_doc_line l on l.document_id = d.id
             where d.company_id=@companyId and d.doc_type='sales_invoice' and d.doc_date between @from and @to and not d.is_marked_deleted
             group by d.id, d.doc_date, d.number, p.name, d.status
             order by d.doc_date, d.created_at
            """, new { companyId, from, to })).AsList();
    }
}
