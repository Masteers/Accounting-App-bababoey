using System.Security.Cryptography;
using System.Text.Json;
using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.BankCash;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Infrastructure.Stock;
using CE.Platform.Common;
using CE.Platform.Documents;
using CE.Platform.PdfImport;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.PdfImport;

/// <summary>
/// Документы → Импорт из PDF. PDF-urile se procesează local (strat de text sau OCR-ul Windows); nimic nu se trimite la servicii externe.
/// Fișierul original se păstrează nemodificat în baza de date; fiecare operație se scrie în audit.log. Documentele se creează ca ciorne
/// necontabilizate; contabilizarea („Провести”) este o operație separată, cu dreptul de contabilizare.
/// Drepturi: încărcarea, recunoașterea, crearea și ștergerea cer dreptul de editare a documentelor; vizualizarea fișierului — același drept
/// (PDF-urile pot conține date confidențiale); contabilizarea — dreptul de contabilizare.
/// </summary>
public sealed class PdfImportService(Database db, AppSession session, IOcrEngine? ocr) : IPdfImportService
{
    public const int MaxFileSize = 30 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public string OcrDescription => ocr?.Description ?? "OCR indisponibil: documentele scanate nu pot fi citite (doar PDF-urile cu text).";

    // ------------------------------------------------------------------ citire

    private sealed class Row
    {
        public Guid Id { get; set; }
        public string FileName { get; set; } = "";
        public DateTime ImportedAt { get; set; }
        public string? ImportedBy { get; set; }
        public string Status { get; set; } = "";
        public string? DocKind { get; set; }
        public string? DocNumber { get; set; }
        public DateTime? DocDate { get; set; }
        public string? PartnerName { get; set; }
        public string? PartnerFiscalCode { get; set; }
        public decimal? Amount { get; set; }
        public decimal? VatAmount { get; set; }
        public string? CurrencyCode { get; set; }
        public string? TextSource { get; set; }
        public int Errors { get; set; }
        public int Warnings { get; set; }
        public int Documents { get; set; }
        public int PostedDocuments { get; set; }
        public string? Recognition { get; set; }
        public string? Checks { get; set; }
        public string? Error { get; set; }
        public int? PageCount { get; set; }
        public string FileSha256 { get; set; } = "";
        public string? Category { get; set; }

        public PdfImportListItem ToItem() => new(Id, FileName, new DateTimeOffset(DateTime.SpecifyKind(ImportedAt, DateTimeKind.Utc)).ToLocalTime(), ImportedBy, Status,
            DocKind, DocNumber, DocDate is null ? null : DateOnly.FromDateTime(DocDate.Value), PartnerName, PartnerFiscalCode, Amount, VatAmount,
            CurrencyCode?.Trim(), TextSource, Errors, Warnings, Documents, PostedDocuments, Category);
    }

    private const string SelectRow = """
        select i.id, i.file_name, i.imported_at, u.full_name as imported_by, i.status, i.doc_kind, i.doc_number, i.doc_date, i.partner_name,
               i.partner_fiscal_code, i.amount, i.vat_amount, i.currency_code, i.text_source, i.error, i.page_count, i.file_sha256, i.category,
               (select count(*) from jsonb_array_elements(i.checks) e where e->>'Severity' = 'error')::int as errors,
               (select count(*) from jsonb_array_elements(i.checks) e where e->>'Severity' = 'warning')::int as warnings,
               (select count(*) from imp.pdf_import_document l join doc.document d on d.id = l.document_id
                 where l.import_id = i.id and not d.is_marked_deleted)::int as documents,
               (select count(*) from imp.pdf_import_document l join doc.document d on d.id = l.document_id
                 where l.import_id = i.id and not d.is_marked_deleted and d.status = 'posted')::int as posted_documents
        """;

    private static async Task<Row> LoadRowAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id, bool withJson = true) =>
        await c.QuerySingleOrDefaultAsync<Row>(SelectRow + (withJson ? ", i.recognition::text as recognition, i.checks::text as checks" : "") + """
             from imp.pdf_import i left join core.app_user u on u.id = i.imported_by
             where i.company_id=@companyId and i.id=@id
            """, new { companyId, id }, tx) ?? throw new NotFoundException("Documentul importat");

    private static async Task<PdfImportDetail> DetailAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var r = await LoadRowAsync(c, tx, companyId, id);
        var docs = (await c.QueryAsync<(Guid Id, string Type, string Number, DateTime Date, decimal Total, string Status, bool Deleted)>("""
            select d.id, d.doc_type, d.number, d.doc_date, d.total, d.status, d.is_marked_deleted
              from imp.pdf_import_document l join doc.document d on d.id = l.document_id
             where l.import_id=@id order by d.doc_date, d.number
            """, new { id }, tx)).Select(d => new PdfLinkedDocument(d.Id, d.Type, d.Number, DateOnly.FromDateTime(d.Date), d.Total, d.Status == "posted", d.Deleted)).ToList();
        return new PdfImportDetail(r.ToItem(),
            r.Recognition is null ? null : JsonSerializer.Deserialize<RecognitionResult>(r.Recognition, Json),
            r.Checks is null ? [] : JsonSerializer.Deserialize<List<ImportCheck>>(r.Checks, Json) ?? [],
            r.Error, docs, r.PageCount ?? 0);
    }

    private async Task<NpgsqlConnection> OpenAsync(Guid companyId, CancellationToken ct)
    {
        session.Demand(Permissions.EditDocuments);
        var c = await db.OpenAsync(ct);
        try { await Access.EnsureCompanyAsync(session, c, null, companyId); }
        catch { await c.DisposeAsync(); throw; }
        return c;
    }

    public Task<IReadOnlyList<PdfImportListItem>> ListAsync(Guid companyId, CancellationToken ct = default) => ListCoreAsync(companyId, null, false, ct);

    public Task<IReadOnlyList<PdfImportListItem>> ListAsync(Guid companyId, string? category, CancellationToken ct = default) => ListCoreAsync(companyId, category, true, ct);

    private async Task<IReadOnlyList<PdfImportListItem>> ListCoreAsync(Guid companyId, string? category, bool filter, CancellationToken ct)
    {
        await using var c = await OpenAsync(companyId, ct);
        var rows = await c.QueryAsync<Row>(SelectRow + """
             from imp.pdf_import i left join core.app_user u on u.id = i.imported_by
             where i.company_id=@companyId and (not @filter or i.category is not distinct from @category)
             order by i.imported_at desc, i.file_name
            """, new { companyId, category, filter });
        return rows.Select(r => r.ToItem()).ToList();
    }

    public async Task<PdfImportDetail> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(companyId, ct);
        return await DetailAsync(c, null, companyId, id);
    }

    public async Task<byte[]> GetFileAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var data = await c.ExecuteScalarAsync<byte[]?>("select file_data from imp.pdf_import where company_id=@companyId and id=@id", new { companyId, id }, tx)
                ?? throw new NotFoundException("Documentul importat");
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "open_file", "pdf_import", id.ToString(), null, null, session.ClientInfo);
            return data;
        }, ct: ct);
    }

    public async Task<Guid?> FindByDocumentAsync(Guid companyId, Guid documentId, CancellationToken ct = default)
    {
        await using var c = await OpenAsync(companyId, ct);
        return await c.ExecuteScalarAsync<Guid?>("""
            select l.import_id from imp.pdf_import_document l join imp.pdf_import i on i.id = l.import_id
             where l.document_id=@documentId and i.company_id=@companyId
            """, new { companyId, documentId });
    }

    public async Task<PdfPageImage> RenderPageAsync(Guid companyId, Guid id, int page, double scale, CancellationToken ct = default)
    {
        byte[] data;
        await using (var c = await OpenAsync(companyId, ct))
            data = await c.ExecuteScalarAsync<byte[]?>("select file_data from imp.pdf_import where company_id=@companyId and id=@id", new { companyId, id })
                ?? throw new NotFoundException("Documentul importat");
        return await Task.Run(() => PdfContent.Render(data, page, Math.Clamp(scale, 0.25, 4)), ct);
    }

    // ------------------------------------------------------------------ încărcare

    public Task<Guid> UploadAsync(Guid companyId, string fileName, byte[] data, CancellationToken ct = default) => UploadAsync(companyId, fileName, data, null, ct);

    public async Task<Guid> UploadAsync(Guid companyId, string fileName, byte[] data, string? category, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        if (!PdfImportCategories.IsValid(category)) throw new ValidationException([$"Categoria de import „{category}” nu există."]);
        var name = Path.GetFileName(fileName ?? "").Trim();
        if (name.Length == 0) name = "document.pdf";
        if (name.Length > 250) name = name[..250];
        if (data.Length == 0) throw new ValidationException(["Fișierul este gol."]);
        if (data.Length > MaxFileSize) throw new ValidationException([$"Fișierul depășește {MaxFileSize / 1024 / 1024} MB."]);
        if (!PdfContent.IsPdf(data)) throw new ValidationException([$"„{name}” nu este un fișier PDF."]);
        var sha = Convert.ToHexStringLower(SHA256.HashData(data));
        int? pages = null;
        try { pages = PdfContent.PageCount(data); } catch { /* PDF deteriorat: eroarea apare la recunoaștere */ }
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var existing = await c.QuerySingleOrDefaultAsync<(Guid Id, string FileName, DateTime At)?>(
                "select id, file_name, imported_at from imp.pdf_import where company_id=@companyId and file_sha256=@sha", new { companyId, sha }, tx);
            if (existing is { } e)
                throw new ValidationException([$"Același fișier (conținut identic) a fost deja încărcat: „{e.FileName}”, {e.At.ToLocalTime():dd.MM.yyyy HH:mm}."]);
            var id = Ids.New();
            await c.ExecuteAsync("""
                insert into imp.pdf_import (id, company_id, file_name, file_sha256, file_size, file_data, page_count, status, imported_by, category)
                values (@id, @companyId, @name, @sha, @size, @data, @pages, 'loaded', @uid, @category)
                """, new { id, companyId, name, sha, size = data.Length, data, pages, uid = session.User!.Id, category }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "upload", "pdf_import", id.ToString(), null,
                new { file = name, sha256 = sha, size = data.Length, pages, category }, session.ClientInfo);
            return id;
        }, ct: ct);
    }

    // ------------------------------------------------------------------ recunoaștere și verificare

    private static Task<int> LiveDocumentsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id) =>
        c.ExecuteScalarAsync<int>("""
            select count(*)::int from imp.pdf_import_document l join doc.document d on d.id = l.document_id
             where l.import_id=@id and not d.is_marked_deleted
            """, new { id }, tx);

    public async Task<PdfImportDetail> RecognizeAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        byte[] data;
        CompanyFacts facts;
        await using (var c = await OpenAsync(companyId, ct))
        {
            data = await c.ExecuteScalarAsync<byte[]?>("select file_data from imp.pdf_import where company_id=@companyId and id=@id", new { companyId, id })
                ?? throw new NotFoundException("Documentul importat");
            facts = await CompanyFacts.LoadAsync(c, null, companyId);
        }
        RecognitionResult? result = null;
        string? error = null;
        try
        {
            var text = await PdfContent.ReadAsync(data, ocr, ct);
            result = PdfRecognizer.Recognize(text, facts.Identity);
            if (text.Source == "text" && ocr is { IsAvailable: true } && (result.Kind == PdfDocKinds.Unknown || result.Fields.Count(f => f.Value is not null) < 4))
            {
                // stratul de text al unei scanări poate fi un OCR vechi, deteriorat: se încearcă OCR-ul local și se păstrează rezultatul mai bun
                var ocrText = await PdfContent.ReadAsync(data, ocr, ct, forceOcr: true);
                var second = PdfRecognizer.Recognize(ocrText, facts.Identity);
                if ((result.Kind == PdfDocKinds.Unknown && second.Kind != PdfDocKinds.Unknown)
                    || second.Fields.Count(f => f.Value is not null) > result.Fields.Count(f => f.Value is not null) + 2)
                {
                    text = ocrText;
                    result = second;
                    result.Warnings.Add("Stratul de text al PDF-ului era deteriorat: documentul a fost citit din nou prin OCR.");
                }
            }
            if (!text.Words.Any())
                error = ocr is { IsAvailable: true } ? "Documentul nu conține text, iar OCR nu a recunoscut nimic." : "Documentul este scanat (fără text), iar OCR nu este disponibil pe acest calculator.";
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { error = "Fișierul PDF nu a putut fi citit: " + e.Message; }

        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var cur = await c.QuerySingleOrDefaultAsync<(string Status, string? DocKind, string? DocNumber)>(
                "select status, doc_kind, doc_number from imp.pdf_import where company_id=@companyId and id=@id for update", new { companyId, id }, tx);
            if (cur.Status is null) throw new NotFoundException("Documentul importat");
            if (await LiveDocumentsAsync(c, tx, id) > 0)
                throw new DomainException("Din acest PDF au fost deja create documente contabile. Pentru o nouă recunoaștere marcați-le întâi pentru ștergere.");
            if (error is not null && (result is null || result.Kind == PdfDocKinds.Unknown))
            {
                await c.ExecuteAsync("""
                    update imp.pdf_import set status='error', error=@error, doc_kind=@kind, recognition=@rec::jsonb, checks='[]'::jsonb,
                           text_source=@src, updated_at=now(), updated_by=@uid, row_version=row_version+1 where id=@id
                    """, new { id, error, kind = result?.Kind, rec = result is null ? null : JsonSerializer.Serialize(result, Json), src = result?.TextSource, uid = session.User!.Id }, tx);
                await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "recognize", "pdf_import", id.ToString(), new { cur.Status }, new { status = "error", error }, session.ClientInfo);
                return await DetailAsync(c, tx, companyId, id);
            }
            await SaveRecognitionAsync(c, tx, id, result!, PdfImportStatus.Recognized);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "recognize", "pdf_import", id.ToString(),
                new { cur.Status, cur.DocKind, cur.DocNumber },
                new { result!.Kind, result.Format, result.TextSource, result.DocNumber, date = result.DocDate?.ToString("yyyy-MM-dd"), result.Total,
                      lines = result.Lines.Count, transactions = result.Transactions.Count }, session.ClientInfo);
            await VerifyCoreAsync(c, tx, companyId, id, result);
            return await DetailAsync(c, tx, companyId, id);
        }, ct: ct);
    }

    private Task SaveRecognitionAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, RecognitionResult r, string status)
    {
        var partner = PdfImportVerifier.PartnerOf(r);
        string? partnerName = partner?.Name, partnerCode = partner?.FiscalCode;
        if (r.Kind == PdfDocKinds.BankStatement) { partnerName = r.Supplier.Name ?? r.Holder.BankName; partnerCode = r.Supplier.FiscalCode; }
        var amount = r.Kind == PdfDocKinds.BankStatement ? r.Transactions.Sum(t => t.Amount) : r.Total;
        var date = r.Kind == PdfDocKinds.BankStatement ? r.PeriodTo ?? r.DocDate : r.DocDate;
        return c.ExecuteAsync("""
            update imp.pdf_import set status=@status, error=null, doc_kind=@Kind, text_source=@TextSource, doc_number=@DocNumber, doc_date=@date,
                   partner_name=@partnerName, partner_fiscal_code=@partnerCode, amount=@amount, vat_amount=@VatTotal, currency_code=@cur,
                   recognition=@rec::jsonb, page_count=coalesce(@Pages, page_count), updated_at=now(), updated_by=@uid, row_version=row_version+1
             where id=@id
            """, new
        {
            id, status, r.Kind, r.TextSource, DocNumber = r.DocNumber is { Length: > 100 } n ? n[..100] : r.DocNumber, date, partnerName, partnerCode, amount,
            r.VatTotal, cur = r.Currency.Length == 3 ? r.Currency : null, rec = JsonSerializer.Serialize(r, Json), Pages = r.Pages == 0 ? (int?)null : r.Pages,
            uid = session.User!.Id,
        }, tx);
    }

    private async Task<List<ImportCheck>> VerifyCoreAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, Guid id, RecognitionResult r)
    {
        var facts = await CompanyFacts.LoadAsync(c, tx, companyId);
        var sha = await c.ExecuteScalarAsync<string>("select file_sha256 from imp.pdf_import where id=@id", new { id }, tx);
        var checks = await PdfImportVerifier.VerifyAsync(c, tx, id, facts, r, sha!);
        // categoria aleasă la încărcare: un document de alt tip nu se creează (de ex. o factură încărcată la „Банк”)
        var category = await c.ExecuteScalarAsync<string?>("select category from imp.pdf_import where id=@id", new { id }, tx);
        if (category is not null && r.Kind is not (PdfDocKinds.Unknown or PdfDocKinds.Foreign) && !PdfImportCategories.Accepts(category, r.Kind))
        {
            var right = PdfImportCategories.For(r.Kind);
            checks.Insert(0, new ImportCheck("Categorie", CheckSeverity.Error,
                $"Documentul este „{PdfDocKinds.NameOf(r.Kind)}”, dar a fost încărcat în „{PdfImportCategories.NameOf(category)}”. " +
                "Nu se creează un document în categoria greșită" + (right is null ? "." : $"; încărcați-l în „{PdfImportCategories.NameOf(right)}”.")));
        }
        var bad = checks.Any(x => x.Severity is CheckSeverity.Error or CheckSeverity.Warning);
        var status = bad ? PdfImportStatus.NeedsReview : PdfImportStatus.Verified;
        // verificarea actualizează încrederea câmpurilor (ex. totalul confirmat de suma rândurilor)
        await c.ExecuteAsync("""
            update imp.pdf_import set status=@status, checks=@checks::jsonb, recognition=@rec::jsonb, updated_at=now(), updated_by=@uid where id=@id
            """, new { id, status, checks = JsonSerializer.Serialize(checks, Json), rec = JsonSerializer.Serialize(r, Json), uid = session.User!.Id }, tx);
        await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "verify", "pdf_import", id.ToString(), null,
            new { status, errors = checks.Count(x => x.Severity == CheckSeverity.Error), warnings = checks.Count(x => x.Severity == CheckSeverity.Warning) }, session.ClientInfo);
        return checks;
    }

    public async Task<PdfImportDetail> VerifyAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var row = await LoadRowAsync(c, tx, companyId, id);
            if (row.Recognition is null || row.Status == PdfImportStatus.Loaded) throw new DomainException("Documentul nu a fost încă recunoscut. Apăsați „Распознать”.");
            if (row.Status is PdfImportStatus.Created or PdfImportStatus.Posted && row.Documents > 0)
                throw new DomainException("Documentul contabil a fost deja creat; verificarea se face în documentul creat.");
            var r = JsonSerializer.Deserialize<RecognitionResult>(row.Recognition, Json)!;
            await VerifyCoreAsync(c, tx, companyId, id, r);
            return await DetailAsync(c, tx, companyId, id);
        }, ct: ct);
    }

    // ------------------------------------------------------------------ documente

    private async Task<(RecognitionResult R, Row Row)> ReadyAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, Guid id)
    {
        var row = await LoadRowAsync(c, tx, companyId, id);
        if (row.Recognition is null) throw new DomainException("Documentul nu a fost încă recunoscut.");
        return (JsonSerializer.Deserialize<RecognitionResult>(row.Recognition, Json)!, row);
    }

    public async Task<PdfDraft> BuildDraftAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var (r, row) = await ReadyAsync(c, tx, companyId, id);
            var b = new PdfDocumentBuilder(c, tx, session, await CompanyFacts.LoadAsync(c, tx, companyId));
            var draft = await b.BuildAsync(r, row.FileName);
            if (b.Created.Count > 0)
                await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "prepare_draft", "pdf_import", id.ToString(), null, new { created = b.Created }, session.ClientInfo);
            return draft with { Unresolved = [.. b.Unresolved, .. b.Notes.Select(n => "ⓘ " + n)] };
        }, ct: ct);
    }

    public async Task<PdfCreationPreview> PreviewAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        await using var c = await db.OpenAsync(ct);
        // totul se calculează într-o tranzacție care se anulează: partenerii / articolele noi doar se propun, nu se creează
        await using var tx = await c.BeginTransactionAsync(ct);
        try
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var (r, row) = await ReadyAsync(c, tx, companyId, id);
            var target = PdfImportCategories.TargetOf(row.Category ?? PdfImportCategories.For(r.Kind));
            if (row.Documents > 0)
                return new PdfCreationPreview(row.Category, r.Kind, target, [], [], [], [], ["Documentele contabile au fost deja create din acest PDF."], [], r.Total, r.VatTotal, []);
            var checks = await VerifyCoreAsync(c, tx, companyId, id, r);
            var b = new PdfDocumentBuilder(c, tx, session, await CompanyFacts.LoadAsync(c, tx, companyId));
            var draft = await b.BuildAsync(r, row.FileName);

            var names = new Dictionary<Guid, string>();
            async Task<string?> Name(Guid? x)
            {
                if (x is not { } g) return null;
                if (names.TryGetValue(g, out var n)) return n;
                n = await c.ExecuteScalarAsync<string?>("select name from ref.analytic where id=@g", new { g }, tx)
                    ?? await c.ExecuteScalarAsync<string?>("select code from acc.account where id=@g", new { g }, tx) ?? "";
                return names[g] = n;
            }
            async Task<string?> Acc(Guid? x) =>
                x is { } g ? await c.ExecuteScalarAsync<string?>("select code from acc.account where id=@g", new { g }, tx) : null;
            async Task<string?> Fiscal(Guid? x) =>
                x is { } g ? await c.ExecuteScalarAsync<string?>("select fiscal_code from ref.counterparty where id=@g", new { g }, tx) : null;
            static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));

            var docs = new List<PdfPreviewDocument>();
            foreach (var s in draft.Stock)
            {
                var lines = new List<PdfPreviewLine>();
                var i = 0;
                foreach (var l in s.Lines)
                {
                    var src = r.Lines.Count == s.Lines.Count ? r.Lines[i] : null;
                    i++;
                    var accounts = s.Header.DocType == DocumentTypes.SalesInvoice
                        ? Join(await Acc(l.AccountId) is { } a ? "stoc " + a : null, await Acc(l.RevenueAccountId) is { } rv ? "venit " + rv : null, await Acc(l.CostAccountId) is { } cs ? "cost " + cs : null)
                        : await Acc(l.AccountId) ?? "";
                    lines.Add(new PdfPreviewLine(await Name(l.ItemId) ?? src?.Name ?? "", src?.Unit, l.Quantity, l.Price, l.Amount, l.VatRate, l.VatAmount, l.Amount + l.VatAmount, accounts));
                }
                var settle = await Acc(s.SettlementAccountId);
                var vatAcc = await Acc(s.VatAccountId);
                docs.Add(new PdfPreviewDocument(s.Header.DocType, DocumentTypes.NameOf(s.Header.DocType), Journals.NameOf(JournalClassifier.OfNativeType(s.Header.DocType)),
                    s.Header.Number is { Length: > 0 } nr ? nr : "(automat)", s.Header.DocDate, await Name(s.CounterpartyId), await Fiscal(s.CounterpartyId), await Name(s.WarehouseId),
                    Join(settle is null ? null : "decontări " + settle, vatAcc is null ? null : "TVA " + vatAcc, s.PartnerDocNo is null ? null : "factura furnizorului " + s.PartnerDocNo,
                         s.FiscalInvoiceNo is null ? null : "factura fiscală " + s.FiscalInvoiceNo),
                    s.NetTotal, s.VatTotal, s.Total, lines));
            }
            foreach (var st in draft.Bank)
            {
                var lines = new List<PdfPreviewLine>();
                foreach (var l in st.Lines)
                {
                    var analytics = new List<string>();
                    foreach (var sc in l.Subconto) if (await Name(sc) is { Length: > 0 } n) analytics.Add(n);
                    lines.Add(new PdfPreviewLine(Join(l.PaymentNo is null ? null : "nr. " + l.PaymentNo, string.Join(" / ", analytics), l.Content), null, null, null, l.Amount, null, 0, l.Amount,
                        await Acc(l.CorrAccountId) ?? "", l.Direction > 0 ? "Поступление на расчетный счет" : "Списание с расчетного счета"));
                }
                docs.Add(new PdfPreviewDocument(st.Header.DocType, DocumentTypes.NameOf(st.Header.DocType), Journals.NameOf(Journals.Bank),
                    st.Header.Number is { Length: > 0 } nr ? nr : "(automat)", st.Header.DocDate, null, null, null,
                    Join(await Acc(st.BankAccountId) is { } ba ? "cont bancar " + ba : null, $"încasări {st.Receipts:0.00}", $"plăți {st.Payments:0.00}"),
                    st.Receipts + st.Payments, 0, st.Receipts + st.Payments, lines));
            }
            if (draft.PaymentOrder is { } po)
                docs.Add(new PdfPreviewDocument(po.Header.DocType, DocumentTypes.NameOf(po.Header.DocType), Journals.NameOf(Journals.Bank), po.Header.Number, po.Header.DocDate,
                    po.BeneficiaryName ?? await Name(po.BeneficiaryId), po.BeneficiaryFiscalCode, null,
                    "ordinul de plată nu are înregistrări contabile (plata se înregistrează din extras)",
                    po.Amount, po.VatAmount, po.Amount, [new PdfPreviewLine(po.Purpose, null, null, null, po.Amount, null, po.VatAmount, po.Amount, "", "Списание с расчетного счета")]));

            // comparația cu sumele din PDF
            var diffs = new List<string>();
            if (r.Kind is PdfDocKinds.PurchaseInvoice or PdfDocKinds.SalesInvoice && r.Total is { } pdfTotal && draft.Stock.Count == 1)
            {
                var d = draft.Stock[0];
                if (Math.Abs(d.Total - pdfTotal) > 0.009m) diffs.Add($"Totalul documentului ({d.Total:0.00}) diferă de totalul din PDF ({pdfTotal:0.00}).");
                if (r.VatTotal is { } pv && Math.Abs(d.VatTotal - pv) > 0.009m)
                    diffs.Add(d.VatTotal == 0 && pv != 0
                        ? $"TVA din PDF ({pv:0.00}) intră în costul bunurilor: firma nu este plătitoare de TVA (TVA nu se deduce)."
                        : $"TVA din document ({d.VatTotal:0.00}) diferă de TVA din PDF ({pv:0.00}).");
            }
            if (r.Kind == PdfDocKinds.BankStatement)
            {
                decimal pdfIn = r.Transactions.Where(t => t.Direction > 0).Sum(t => t.Amount), pdfOut = r.Transactions.Where(t => t.Direction < 0).Sum(t => t.Amount);
                decimal docIn = draft.Bank.Sum(s => s.Receipts), docOut = draft.Bank.Sum(s => s.Payments);
                if (docIn != pdfIn || docOut != pdfOut)
                    diffs.Add($"Extrasul din PDF: încasări {pdfIn:0.00}, plăți {pdfOut:0.00}; se înregistrează: încasări {docIn:0.00}, plăți {docOut:0.00} (diferența — tranzacții deja înregistrate, vezi notele).");
            }

            return new PdfCreationPreview(row.Category, r.Kind, target, docs, [.. b.Created], [.. b.Unresolved], [.. b.Notes],
                checks.Where(x => x.Severity == CheckSeverity.Error).Select(x => x.Message).ToList(),
                checks.Where(x => x.Severity == CheckSeverity.Warning).Select(x => x.Message).ToList(),
                r.Kind == PdfDocKinds.BankStatement ? r.Transactions.Sum(t => t.Amount) : r.Total, r.VatTotal, diffs);
        }
        finally
        {
            await tx.RollbackAsync(CancellationToken.None);
        }
    }

    private static string ExternalRef(Guid importId, DateOnly? day = null) => day is null ? $"PDF:{importId}" : $"PDF:{importId}:{day:yyyy-MM-dd}";

    private static async Task LinkAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, Guid importId, Guid documentId, DateOnly date, string extRef)
    {
        // un document marcat pentru ștergere, creat anterior din același import, eliberează referința
        await c.ExecuteAsync("update doc.document set external_ref=null where company_id=@companyId and external_ref=@extRef and is_marked_deleted and id<>@documentId",
            new { companyId, extRef, documentId }, tx);
        await c.ExecuteAsync("update doc.document set external_ref=@extRef where id=@documentId and company_id=@companyId", new { companyId, extRef, documentId }, tx);
        await c.ExecuteAsync("insert into imp.pdf_import_document (import_id, document_id, doc_date) values (@importId, @documentId, @date) on conflict do nothing",
            new { importId, documentId, date }, tx);
    }

    public async Task<PdfImportDetail> CreateDocumentsAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        var number = "";
        var year = DateTime.Today.Year;
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await c.ExecuteAsync("select 1 from imp.pdf_import where id=@id for update", new { id }, tx);
            var (r, row) = await ReadyAsync(c, tx, companyId, id);
            if (row.Documents > 0) throw new DomainException("Documentele contabile au fost deja create din acest PDF.");
            // verificarea se repetă la creare: între timp pot apărea duplicate sau perioada se poate închide
            var checks = await VerifyCoreAsync(c, tx, companyId, id, r);
            var errors = checks.Where(x => x.Severity == CheckSeverity.Error).Select(x => x.Message).ToList();
            if (errors.Count > 0) throw new ValidationException(["Documentul are erori care trebuie corectate înainte de creare:", .. errors]);
            var b = new PdfDocumentBuilder(c, tx, session, await CompanyFacts.LoadAsync(c, tx, companyId));
            var draft = await b.BuildAsync(r, row.FileName);
            if (b.Unresolved.Count > 0)
                throw new ValidationException(["Documentul nu poate fi creat automat. Deschideți documentul pregătit („Открыть документ”) și completați:", .. b.Unresolved]);
            var created = new List<object>();
            foreach (var s in draft.Stock)
            {
                number = s.Header.Number; year = s.Header.DocDate.Year;
                var saved = await StockService.SaveCoreAsync(c, tx, session, s, post: false);
                await LinkAsync(c, tx, companyId, id, saved.Header.Id, saved.Header.DocDate, ExternalRef(id));
                created.Add(new { saved.Header.Id, saved.Header.DocType, saved.Header.Number, saved.Total });
            }
            foreach (var s in draft.Bank)
            {
                number = s.Header.Number; year = s.Header.DocDate.Year;
                var saved = await BankCashService.SaveBankCoreAsync(c, tx, session, s, post: false);
                await LinkAsync(c, tx, companyId, id, saved.Header.Id, saved.Header.DocDate, ExternalRef(id, saved.Header.DocDate));
                created.Add(new { saved.Header.Id, saved.Header.DocType, saved.Header.Number, date = saved.Header.DocDate.ToString("yyyy-MM-dd"), lines = saved.Lines.Count });
            }
            if (draft.PaymentOrder is { } po)
            {
                number = po.Header.Number; year = po.Header.DocDate.Year;
                var saved = await BankCashService.SavePaymentOrderCoreAsync(c, tx, session, po);
                await LinkAsync(c, tx, companyId, id, saved.Header.Id, saved.Header.DocDate, ExternalRef(id));
                created.Add(new { saved.Header.Id, saved.Header.DocType, saved.Header.Number, saved.Amount });
            }
            if (created.Count == 0) throw new DomainException("Din acest document nu se creează documente contabile.");
            await c.ExecuteAsync("update imp.pdf_import set status='created', updated_at=now(), updated_by=@uid, row_version=row_version+1 where id=@id",
                new { id, uid = session.User!.Id }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "create_documents", "pdf_import", id.ToString(), null,
                new { documents = created, catalog = b.Created, notes = b.Notes }, session.ClientInfo);
            return await DetailAsync(c, tx, companyId, id);
        }, ct: ct), number, year);
    }

    private sealed class DocRef { public DateTime DocDate { get; set; } public string DocType { get; set; } = ""; }

    public async Task LinkDocumentAsync(Guid companyId, Guid id, Guid documentId, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await LoadRowAsync(c, tx, companyId, id, withJson: false);
            var d = await c.QuerySingleOrDefaultAsync<DocRef>(
                "select doc_date, doc_type from doc.document where id=@documentId and company_id=@companyId", new { companyId, documentId }, tx)
                ?? throw new NotFoundException("Documentul");
            var other = await c.ExecuteScalarAsync<Guid?>("select import_id from imp.pdf_import_document where document_id=@documentId", new { documentId }, tx);
            if (other is not null && other != id) throw new DomainException("Documentul este deja legat de alt PDF importat.");
            var date = DateOnly.FromDateTime(d.DocDate);
            await LinkAsync(c, tx, companyId, id, documentId, date, ExternalRef(id, d.DocType == DocumentTypes.BankStatement ? date : null));
            await c.ExecuteAsync("update imp.pdf_import set status='created', updated_at=now(), updated_by=@uid, row_version=row_version+1 where id=@id and status<>'posted'",
                new { id, uid = session.User!.Id }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "link_document", "pdf_import", id.ToString(), null, new { documentId }, session.ClientInfo);
        }, ct);
    }

    public async Task<PdfImportDetail> PostAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.PostDocuments);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await LoadRowAsync(c, tx, companyId, id, withJson: false);
            var docs = (await c.QueryAsync<(Guid Id, string Type, string Status)>("""
                select d.id, d.doc_type, d.status from imp.pdf_import_document l join doc.document d on d.id = l.document_id
                 where l.import_id=@id and not d.is_marked_deleted order by d.doc_date, d.created_at
                """, new { id }, tx)).ToList();
            if (docs.Count == 0) throw new DomainException("Din acest PDF nu au fost create documente. Apăsați întâi „Создать документ”.");
            var postable = docs.Where(d => d.Type != DocumentTypes.PaymentOrder).ToList();
            if (postable.Count == 0) throw new DomainException("Ordinul de plată nu se contabilizează (plata se înregistrează din extrasul bancar).");
            var posted = new List<Guid>();
            foreach (var d in postable.Where(d => d.Status != "posted"))
            {
                await PostingEngine.PostAsync(c, tx, session, companyId, d.Id);
                posted.Add(d.Id);
            }
            await c.ExecuteAsync("update imp.pdf_import set status='posted', updated_at=now(), updated_by=@uid, row_version=row_version+1 where id=@id",
                new { id, uid = session.User!.Id }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "post_documents", "pdf_import", id.ToString(), null, new { posted }, session.ClientInfo);
            return await DetailAsync(c, tx, companyId, id);
        }, ct: ct);
    }

    public async Task DeleteAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var row = await LoadRowAsync(c, tx, companyId, id, withJson: false);
            if (row.Documents > 0)
                throw new DomainException("Din acest PDF au fost create documente contabile. Marcați-le întâi pentru ștergere; PDF-ul original rămâne atașat lor până atunci.");
            await c.ExecuteAsync("delete from imp.pdf_import where id=@id", new { id }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "delete", "pdf_import", id.ToString(),
                new { row.FileName, row.FileSha256, row.Status, row.DocKind, row.DocNumber, row.Amount }, null, session.ClientInfo);
        }, ct);
    }
}
