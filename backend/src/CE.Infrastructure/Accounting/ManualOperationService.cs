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

/// <summary>Document „Operație manuală” (1C: Операция) — înregistrări introduse direct de contabil.</summary>
public sealed class ManualOperationService(Database db, AppSession session) : IManualOperationService
{
    private sealed class LineRow
    {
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
        public string? CurrencyCode { get; set; }
        public decimal CurrencyAmount { get; set; }
        public decimal Quantity { get; set; }
        public string? Content { get; set; }
    }

    internal static async Task<List<EntryLine>> LoadLinesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid documentId) =>
        (await c.QueryAsync<LineRow>("select * from doc.manual_operation_line where document_id=@documentId order by line_no", new { documentId }, tx))
        .Select(r => new EntryLine
        {
            DebitAccountId = r.DebitAccountId, CreditAccountId = r.CreditAccountId,
            DebitSubconto = [r.DtSc1, r.DtSc2, r.DtSc3], CreditSubconto = [r.CtSc1, r.CtSc2, r.CtSc3],
            Amount = r.Amount, CurrencyCode = r.CurrencyCode?.Trim(), CurrencyAmount = r.CurrencyAmount, Quantity = r.Quantity, Content = r.Content,
        }).ToList();

    internal sealed class HeaderRow
    {
        public Guid Id { get; set; }
        public Guid CompanyId { get; set; }
        public string DocType { get; set; } = "";
        public string Number { get; set; } = "";
        public DateOnly DocDate { get; set; }
        public string Status { get; set; } = "";
        public bool IsMarkedDeleted { get; set; }
        public string? Comment { get; set; }
        public decimal Total { get; set; }
        public Guid? ReversesDocumentId { get; set; }
        public Guid? CopiedFromId { get; set; }
        public string? SourceType { get; set; }
        public int RowVersion { get; set; }
        public string? AuthorName { get; set; }
        public DateTime? CreatedAt { get; set; }

        public DocumentHeader ToHeader() => new()
        {
            Id = Id, CompanyId = CompanyId, DocType = DocType, Number = Number, DocDate = DocDate,
            Status = Status == "posted" ? DocumentStatus.Posted : DocumentStatus.Draft, IsMarkedDeleted = IsMarkedDeleted,
            Comment = Comment, Total = Total, ReversesDocumentId = ReversesDocumentId, RowVersion = RowVersion,
            AuthorName = AuthorName, CreatedAt = CreatedAt, CopiedFromId = CopiedFromId, SourceType = SourceType,
        };
    }

    internal const string HeaderColumns =
        "id, company_id, doc_type, number, doc_date, status, is_marked_deleted, comment, total, reverses_document_id, copied_from_id, source_type, row_version, created_at, " +
        "(select u.full_name from core.app_user u where u.id = doc.document.created_by) as author_name";

    public async Task<ManualOperation> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadAsync(c, null, companyId, id);
    }

    private static async Task<ManualOperation> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var h = await c.QuerySingleOrDefaultAsync<HeaderRow>(
                    $"select {HeaderColumns} from doc.document where id=@id and company_id=@companyId and doc_type = any(@t)",
                    new { id, companyId, t = new[] { DocumentTypes.ManualOperation, DocumentTypes.Import1C } }, tx) ?? throw new NotFoundException("Operația");
        return new ManualOperation { Header = h.ToHeader(), Lines = await LoadLinesAsync(c, tx, id) };
    }

    public Task<ManualOperation> SaveAsync(ManualOperation op, CancellationToken ct = default) => SaveCoreAsync(op, post: false, ct);

    public Task<ManualOperation> SaveAndPostAsync(ManualOperation op, CancellationToken ct = default)
    {
        session.Demand(Permissions.PostDocuments);
        return SaveCoreAsync(op, post: true, ct);
    }

    private async Task<ManualOperation> SaveCoreAsync(ManualOperation op, bool post, CancellationToken ct)
    {
        session.Demand(Permissions.EditDocuments);
        var user = session.RequireUser();
        var h = op.Header;
        var companyId = h.CompanyId;
        var errors = new List<string>();
        if (h.DocDate == default) errors.Add("Data documentului este obligatorie.");
        if (h.DocDate.Year is < 1990 or > 2999) errors.Add("Data documentului nu este validă.");
        for (var i = 0; i < op.Lines.Count; i++)
        {
            var l = op.Lines[i];
            if (!Money.IsValidAmount(l.Amount) || !Money.IsValidAmount(l.CurrencyAmount)) errors.Add($"Rândul {i + 1}: sumele au cel mult 2 zecimale.");
            if (!Money.IsValidQuantity(l.Quantity)) errors.Add($"Rândul {i + 1}: cantitatea are cel mult 4 zecimale.");
        }
        if (errors.Count > 0) throw new ValidationException(errors);
        var number = (h.Number ?? "").Trim();
        var total = op.Lines.Sum(l => l.Amount);

        try
        {
            return await db.InTransactionAsync(async (c, tx) =>
            {
                await Access.EnsureCompanyAsync(session, c, tx, companyId);
                if (number.Length == 0)
                {
                    var n = await c.ExecuteScalarAsync<long>("select core.next_number(@companyId, @t, '', @y)",
                        new { companyId, t = DocumentTypes.ManualOperation, y = h.DocDate.Year }, tx);
                    number = n.ToString().PadLeft(6, '0');
                }
                Guid id;
                if (h.IsNew)
                {
                    id = Ids.New();
                    // tipul 1C de origine se păstrează doar pentru copia unui document 1C (aceeași categorie: achiziție rămâne achiziție)
                    var sourceType = await DocumentStore.CopySourceTypeAsync(c, tx, companyId, h);
                    await c.ExecuteAsync("""
                        insert into doc.document (id, company_id, doc_type, number, doc_date, comment, total, reverses_document_id, copied_from_id, source_type, created_by)
                        values (@id, @companyId, @t, @number, @date, @comment, @total, @rev, @copy, @sourceType, @uid)
                        """, new { id, companyId, t = DocumentTypes.ManualOperation, number, date = h.DocDate, comment = Clean(h.Comment),
                                   total, rev = h.ReversesDocumentId, copy = h.CopiedFromId, sourceType, uid = user.Id }, tx);
                    await Audit.WriteAsync(c, tx, user.Id, companyId, h.CopiedFromId is null ? "create" : "copy", "document", id.ToString(), null,
                        new { type = DocumentTypes.ManualOperation, number, date = h.DocDate.ToString("yyyy-MM-dd"), total, copied_from = h.CopiedFromId, source_type = sourceType },
                        session.ClientInfo);
                }
                else
                {
                    id = h.Id;
                    var cur = await c.QuerySingleOrDefaultAsync<HeaderRow>($"select {HeaderColumns} from doc.document where id=@id and company_id=@companyId for update",
                        new { id, companyId }, tx) ?? throw new NotFoundException("Operația");
                    if (cur.RowVersion != h.RowVersion) throw new ConcurrencyException("Documentul");
                    if (cur.Status == "posted")
                    {
                        // modificarea unui document contabilizat: doar anulare → modificare → recontabilizare, în perioadă deschisă
                        if (!post) throw new DomainException("Documentul este contabilizat. Anulați contabilizarea sau folosiți „Salvează și contabilizează”.");
                        await PostingEngine.UnpostAsync(c, tx, session, companyId, id);
                    }
                    await c.ExecuteAsync("""
                        update doc.document set number=@number, doc_date=@date, comment=@comment, total=@total,
                               updated_at=now(), updated_by=@uid, row_version=row_version+1
                         where id=@id
                        """, new { id, number, date = h.DocDate, comment = Clean(h.Comment), total, uid = user.Id }, tx);
                    await c.ExecuteAsync("delete from doc.manual_operation_line where document_id=@id", new { id }, tx);
                    await Audit.WriteAsync(c, tx, user.Id, companyId, "update", "document", id.ToString(),
                        new { cur.Number, date = cur.DocDate.ToString("yyyy-MM-dd"), cur.Total },
                        new { number, date = h.DocDate.ToString("yyyy-MM-dd"), total, lines = op.Lines.Count }, session.ClientInfo);
                }
                var lineNo = 0;
                foreach (var l in op.Lines)
                    await c.ExecuteAsync("""
                        insert into doc.manual_operation_line (document_id, line_no, debit_account_id, credit_account_id,
                               dt_sc1, dt_sc2, dt_sc3, ct_sc1, ct_sc2, ct_sc3, amount, currency_code, currency_amount, quantity, content)
                        values (@id, @lineNo, @dt, @ct, @d1, @d2, @d3, @c1, @c2, @c3, @Amount, @cur, @CurrencyAmount, @Quantity, @content)
                        """, new
                    {
                        id, lineNo = ++lineNo, dt = l.DebitAccountId, ct = l.CreditAccountId,
                        d1 = l.DebitSubconto[0], d2 = l.DebitSubconto[1], d3 = l.DebitSubconto[2],
                        c1 = l.CreditSubconto[0], c2 = l.CreditSubconto[1], c3 = l.CreditSubconto[2],
                        l.Amount, cur = string.IsNullOrWhiteSpace(l.CurrencyCode) ? null : l.CurrencyCode.Trim().ToUpperInvariant(),
                        l.CurrencyAmount, l.Quantity, content = Clean(l.Content),
                    }, tx);

                if (post) await PostingEngine.PostAsync(c, tx, session, companyId, id);
                return await LoadAsync(c, tx, companyId, id);
            }, ct: ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation && e.ConstraintName?.Contains("document") == true)
        {
            throw new ValidationException([$"Numărul {number} este deja folosit în anul {h.DocDate.Year}."]);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.CheckViolation && e.MessageText.StartsWith("Perioada"))
        {
            throw new DomainException(e.MessageText);
        }
    }

    public async Task<ManualOperation> CreateReversalAsync(Guid companyId, Guid documentId, DateOnly date, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var src = await LoadAsync(c, null, companyId, documentId);
        if (src.Header.Status != DocumentStatus.Posted) throw new DomainException("Se poate storna doar un document contabilizat.");
        return new ManualOperation
        {
            Header = new DocumentHeader
            {
                CompanyId = companyId, DocType = DocumentTypes.ManualOperation, DocDate = date, ReversesDocumentId = documentId,
                Comment = $"Storno: {DocumentTypes.NameOf(src.Header.DocType)} nr. {src.Header.Number} din {src.Header.DocDate:dd.MM.yyyy}",
            },
            Lines = src.Lines.Select(l =>
            {
                var n = l.Clone();
                n.Amount = -l.Amount; n.Quantity = -l.Quantity; n.CurrencyAmount = -l.CurrencyAmount;
                return n;
            }).ToList(),
        };
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed class DocumentJournal(Database db, AppSession session) : IDocumentJournal
{
    public async Task<string> TypeOfAsync(Guid companyId, Guid documentId, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await c.ExecuteScalarAsync<string?>("select doc_type from doc.document where id=@documentId and company_id=@companyId", new { documentId, companyId })
               ?? throw new NotFoundException("Documentul");
    }

    public async Task<IReadOnlyList<DocumentListItem>> ListAsync(Guid companyId, DateOnly from, DateOnly to, string? docType, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        // Coloanele jurnalelor: partener, gestiune, valută, contul de bani (bancă / casă), tipul operației, încasare / plată, autor.
        // Totul se citește din tabelele documentelor (o singură interogare, fără copii ale documentelor).
        // rândurile Dt/Ct ale documentelor 1C și ale copiilor lor: înregistrările, dacă documentul e contabilizat; altfel rândurile operației
        const string L = """
            (select debit_account_id, credit_account_id, amount, dt_sc1, dt_sc2, dt_sc3, ct_sc1, ct_sc2, ct_sc3, line_no
               from acc.entry where document_id = d.id and d.status = 'posted'
             union all
             select debit_account_id, credit_account_id, amount, dt_sc1, dt_sc2, dt_sc3, ct_sc1, ct_sc2, ct_sc3, line_no
               from doc.manual_operation_line where document_id = d.id and d.status <> 'posted')
            """;
        var rows = await c.QueryAsync<JournalRow>($"""
            select d.id, d.doc_type, d.number, d.doc_date, d.status, d.is_marked_deleted, d.total, d.comment, d.copied_from_id,
                   coalesce(p.name, cp.name, co.person, bl.partner, pb.name, po.beneficiary_name, ie.partner) as partner,
                   coalesce(w.name, ie.warehouse) as warehouse, d.source_type,
                   coalesce(ie.cash, false) as sig_cash, coalesce(ie.bank, false) as sig_bank, coalesce(ie.sale, false) as sig_sale,
                   coalesce(ie.purchase, false) as sig_purchase, coalesce(ie.stock, false) as sig_stock,
                   coalesce(ie.cash_in, 0) as imp_cash_in, coalesce(ie.cash_out, 0) as imp_cash_out,
                   coalesce(ie.bank_in, 0) as imp_bank_in, coalesce(ie.bank_out, 0) as imp_bank_out,
                   ie.bank_item as imp_bank_item, ie.cash_account as imp_cash_account, ie.bank_account as imp_bank_account,
                   coalesce(bs.currency_code, co.currency_code, cmp.functional_currency) as currency,
                   case when bs.document_id is not null then coalesce(bi.name, ba.code || ' ' || ba.name_ro)
                        when co.document_id is not null then ca.code || ' ' || ca.name_ro
                        when po.document_id is not null then pbi.name end as money_account,
                   case when bs.document_id is not null then
                            case when bl.n_in > 0 and bl.n_out = 0 then 'Încasare' when bl.n_out > 0 and bl.n_in = 0 then 'Plată' else 'Încasări și plăți' end
                            || coalesce(' — ' || bl.corr, '')
                        when co.document_id is not null then
                            case when d.doc_type = 'cash_receipt' then 'Încasare' else 'Plată' end || coalesce(' — ' || cc.code || ' ' || cc.name_ro, '')
                        when po.document_id is not null then 'Ordin de plată (de tipărit)' end as operation,
                   case when bs.document_id is not null then bl.amount_in when d.doc_type = 'cash_receipt' then co.amount else 0 end as inflow,
                   case when bs.document_id is not null then bl.amount_out when d.doc_type = 'cash_payment' then co.amount else 0 end as outflow,
                   u.full_name as author
              from doc.document d
              join core.company cmp on cmp.id = d.company_id
              left join core.app_user u on u.id = d.created_by
              left join doc.stock_doc s on s.document_id = d.id
              left join ref.analytic p on p.id = s.counterparty_id
              left join ref.analytic w on w.id = s.warehouse_id
              left join doc.cash_order co on co.document_id = d.id
              left join ref.analytic cp on cp.id = co.sc1 and cp.kind_code = 'counterparty'
              left join acc.account ca on ca.id = co.cash_account_id
              left join acc.account cc on cc.id = co.corr_account_id
              left join doc.bank_statement bs on bs.document_id = d.id
              left join acc.account ba on ba.id = bs.bank_account_id
              left join ref.analytic bi on bi.id = bs.bank_item_id
              left join doc.payment_order po on po.document_id = d.id
              left join ref.analytic pb on pb.id = po.beneficiary_id
              left join ref.analytic pbi on pbi.id = po.payer_bank_item_id
              left join lateral (
                    select count(*) filter (where l.direction = 1) as n_in, count(*) filter (where l.direction = -1) as n_out,
                           coalesce(sum(l.amount) filter (where l.direction = 1), 0) as amount_in,
                           coalesce(sum(l.amount) filter (where l.direction = -1), 0) as amount_out,
                           case when count(distinct l.corr_account_id) = 1 then min(a.code || ' ' || a.name_ro) end as corr,
                           case when count(distinct x.id) = 1 then min(x.name)
                                when count(distinct x.id) > 1 then min(x.name) || ' (+' || (count(distinct x.id) - 1) || ')' end as partner
                      from doc.bank_statement_line l
                      left join acc.account a on a.id = l.corr_account_id
                      left join ref.analytic x on x.id = l.sc1 and x.kind_code = 'counterparty'
                     where l.document_id = d.id and bs.document_id is not null) bl on true
              -- documentele importate din 1C: semnătura înregistrărilor (pentru clasificare) și coloanele jurnalelor
              left join lateral (
                    select bool_or(da.code like '241%' or ca.code like '241%') as cash,
                           bool_or(da.code ~ '^24[23]' or ca.code ~ '^24[23]') as bank,
                           bool_or((da.code like '22%' and ca.code like '61%') or (da.code like '61%' and ca.code like '22%')) as sale,
                           bool_or(da.code ~ '^52[12]' or ca.code ~ '^52[12]') as purchase,
                           bool_or(da.code like '21%' or ca.code like '21%') as stock,
                           coalesce(sum(e.amount) filter (where da.code like '241%'), 0) as cash_in,
                           coalesce(sum(e.amount) filter (where ca.code like '241%'), 0) as cash_out,
                           coalesce(sum(e.amount) filter (where da.code ~ '^24[23]'), 0) as bank_in,
                           coalesce(sum(e.amount) filter (where ca.code ~ '^24[23]'), 0) as bank_out,
                           min(case when da.code like '241%' then da.code || ' ' || da.name_ro when ca.code like '241%' then ca.code || ' ' || ca.name_ro end) as cash_account,
                           min(case when da.code ~ '^24[23]' then da.code || ' ' || da.name_ro when ca.code ~ '^24[23]' then ca.code || ' ' || ca.name_ro end) as bank_account,
                           (select a.name from {L} e2 join ref.analytic a on a.id in (e2.dt_sc1, e2.dt_sc2, e2.dt_sc3, e2.ct_sc1, e2.ct_sc2, e2.ct_sc3)
                             where a.kind_code = 'bank_account' order by e2.line_no limit 1) as bank_item,
                           (select a.name from {L} e2 join ref.analytic a on a.id in (e2.dt_sc1, e2.dt_sc2, e2.dt_sc3, e2.ct_sc1, e2.ct_sc2, e2.ct_sc3)
                             where a.kind_code = 'counterparty' order by e2.line_no limit 1) as partner,
                           (select a.name from {L} e2 join ref.analytic a on a.id in (e2.dt_sc1, e2.dt_sc2, e2.dt_sc3, e2.ct_sc1, e2.ct_sc2, e2.ct_sc3)
                             where a.kind_code = 'accountable' order by e2.line_no limit 1) as warehouse
                      from {L} e
                      join acc.account da on da.id = e.debit_account_id
                      join acc.account ca on ca.id = e.credit_account_id
                     where d.doc_type = 'import_1c' or d.source_type is not null) ie on true
             where d.company_id=@companyId and d.doc_date between @from and @to and (@docType::text is null or d.doc_type=@docType)
             order by d.doc_date, d.created_at, d.number
            """, new { companyId, from, to, docType });
        return rows.Select(r =>
        {
            var (journal, reason) = JournalClassifier.Classify(r.DocType, r.SourceType,
                new EntrySignature(r.SigCash, r.SigBank, r.SigSale, r.SigPurchase, r.SigStock, false, false, 0));
            var (series, numberOnly) = JournalClassifier.SplitNumber(r.Number);
            // coloanele de bani ale documentelor 1C (și ale copiilor lor) se iau din rândurile Dt/Ct
            var imported = r.DocType == DocumentTypes.Import1C;
            var oneC = imported || r.SourceType is not null;
            // la documentele importate, coloanele de bani se iau din înregistrări, după jurnalul în care au ajuns
            var (moneyAccount, inflow, outflow, operation) = !oneC ? (r.MoneyAccount, r.Inflow, r.Outflow, r.Operation)
                : journal == Journals.Cash ? (r.ImpCashAccount, r.ImpCashIn, r.ImpCashOut, Op(r.ImpCashIn, r.ImpCashOut))
                : journal == Journals.Bank ? (r.ImpBankItem ?? r.ImpBankAccount, r.ImpBankIn, r.ImpBankOut, Op(r.ImpBankIn, r.ImpBankOut))
                : (null, 0m, 0m, null);
            var typeName = imported && r.SourceType is { } st ? $"{OneCDocNames.Ro(st)} (1C)"
                : r.SourceType is { } st2 ? $"{OneCDocNames.Ro(st2)} (copie, operație)"
                : DocumentTypes.NameOf(r.DocType);
            return new DocumentListItem(r.Id, r.DocType, typeName, r.Number, r.DocDate,
                r.Status == "posted", r.IsMarkedDeleted, r.Total, r.Comment, r.Partner, r.Warehouse,
                r.Currency, moneyAccount, operation, inflow, outflow, r.Author, journal, reason, r.SourceType, series, numberOnly, r.CopiedFromId);
        }).ToList();

        static string? Op(decimal i, decimal o) => i > 0 && o > 0 ? "Încasări și plăți" : i > 0 ? "Încasare" : o > 0 ? "Plată" : null;
    }

    private sealed class JournalRow
    {
        public Guid Id { get; set; }
        public string DocType { get; set; } = "";
        public string Number { get; set; } = "";
        public DateOnly DocDate { get; set; }
        public string Status { get; set; } = "";
        public bool IsMarkedDeleted { get; set; }
        public decimal Total { get; set; }
        public string? Comment { get; set; }
        public string? Partner { get; set; }
        public string? Warehouse { get; set; }
        public string? Currency { get; set; }
        public string? MoneyAccount { get; set; }
        public string? Operation { get; set; }
        public decimal Inflow { get; set; }
        public decimal Outflow { get; set; }
        public string? Author { get; set; }
        public string? SourceType { get; set; }
        public Guid? CopiedFromId { get; set; }
        public bool SigCash { get; set; }
        public bool SigBank { get; set; }
        public bool SigSale { get; set; }
        public bool SigPurchase { get; set; }
        public bool SigStock { get; set; }
        public decimal ImpCashIn { get; set; }
        public decimal ImpCashOut { get; set; }
        public decimal ImpBankIn { get; set; }
        public decimal ImpBankOut { get; set; }
        public string? ImpBankItem { get; set; }
        public string? ImpCashAccount { get; set; }
        public string? ImpBankAccount { get; set; }
    }
}
