using CE.Application;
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
        public int RowVersion { get; set; }

        public DocumentHeader ToHeader() => new()
        {
            Id = Id, CompanyId = CompanyId, DocType = DocType, Number = Number, DocDate = DocDate,
            Status = Status == "posted" ? DocumentStatus.Posted : DocumentStatus.Draft, IsMarkedDeleted = IsMarkedDeleted,
            Comment = Comment, Total = Total, ReversesDocumentId = ReversesDocumentId, RowVersion = RowVersion,
        };
    }

    internal const string HeaderColumns =
        "id, company_id, doc_type, number, doc_date, status, is_marked_deleted, comment, total, reverses_document_id, row_version";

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
                    await c.ExecuteAsync("""
                        insert into doc.document (id, company_id, doc_type, number, doc_date, comment, total, reverses_document_id, created_by)
                        values (@id, @companyId, @t, @number, @date, @comment, @total, @rev, @uid)
                        """, new { id, companyId, t = DocumentTypes.ManualOperation, number, date = h.DocDate, comment = Clean(h.Comment),
                                   total, rev = h.ReversesDocumentId, uid = user.Id }, tx);
                    await Audit.WriteAsync(c, tx, user.Id, companyId, "create", "document", id.ToString(), null,
                        new { type = DocumentTypes.ManualOperation, number, date = h.DocDate.ToString("yyyy-MM-dd"), total }, session.ClientInfo);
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
        var rows = await c.QueryAsync<(Guid Id, string DocType, string Number, DateOnly DocDate, string Status, bool IsMarkedDeleted, decimal Total, string? Comment)>("""
            select id, doc_type, number, doc_date, status, is_marked_deleted, total, comment from doc.document
             where company_id=@companyId and doc_date between @from and @to and (@docType::text is null or doc_type=@docType)
             order by doc_date, created_at, number
            """, new { companyId, from, to, docType });
        return rows.Select(r => new DocumentListItem(r.Id, r.DocType, DocumentTypes.NameOf(r.DocType), r.Number, r.DocDate,
            r.Status == "posted", r.IsMarkedDeleted, r.Total, r.Comment)).ToList();
    }
}
