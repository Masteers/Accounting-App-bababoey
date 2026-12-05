using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.BankCash;

/// <summary>Salvarea antetului comun al documentelor (doc.document): numerotare, blocare optimistă, recontabilizare.</summary>
internal static class DocumentStore
{
    public static async Task<Guid> SaveHeaderAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppSession session, DocumentHeader h, decimal total, bool post)
    {
        var user = session.RequireUser();
        if (h.DocDate == default || h.DocDate.Year is < 1990 or > 2999) throw new ValidationException(["Data documentului nu este validă."]);
        var number = (h.Number ?? "").Trim();
        if (number.Length == 0)
            number = (await c.ExecuteScalarAsync<long>("select core.next_number(@co, @t, '', @y)",
                new { co = h.CompanyId, t = h.DocType, y = h.DocDate.Year }, tx)).ToString().PadLeft(6, '0');
        h.Number = number;
        var comment = string.IsNullOrWhiteSpace(h.Comment) ? null : h.Comment.Trim();
        if (h.IsNew)
        {
            if (h.CopiedFromId is { } src)
            {
                // copia rămâne în aceeași categorie: o achiziție nu devine vânzare și invers
                var srcType = await c.ExecuteScalarAsync<string?>("select doc_type from doc.document where id=@src and company_id=@co",
                    new { src, co = h.CompanyId }, tx) ?? throw new NotFoundException("Documentul copiat");
                if (srcType != h.DocType) throw new DomainException("Copia trebuie să aibă același tip ca documentul original.");
            }
            h.Id = Ids.New();
            await c.ExecuteAsync("""
                insert into doc.document (id, company_id, doc_type, number, doc_date, comment, total, copied_from_id, created_by)
                values (@Id, @CompanyId, @DocType, @number, @DocDate, @comment, @total, @CopiedFromId, @uid)
                """, new { h.Id, h.CompanyId, h.DocType, number, h.DocDate, comment, total, h.CopiedFromId, uid = user.Id }, tx);
            await Audit.WriteAsync(c, tx, user.Id, h.CompanyId, h.CopiedFromId is null ? "create" : "copy", "document", h.Id.ToString(), null,
                new { type = h.DocType, number, date = h.DocDate.ToString("yyyy-MM-dd"), total, copied_from = h.CopiedFromId }, session.ClientInfo);
            return h.Id;
        }
        var cur = await c.QuerySingleOrDefaultAsync<(string Status, int RowVersion, string DocType)>(
            "select status, row_version, doc_type from doc.document where id=@Id and company_id=@CompanyId for update", h, tx);
        if (cur.DocType is null) throw new NotFoundException("Documentul");
        if (cur.DocType != h.DocType) throw new DomainException("Tipul documentului nu se poate schimba.");
        if (cur.RowVersion != h.RowVersion) throw new ConcurrencyException("Documentul");
        if (cur.Status == "posted")
        {
            if (!post) throw new DomainException("Documentul este contabilizat. Anulați contabilizarea sau salvați cu contabilizare.");
            await PostingEngine.UnpostAsync(c, tx, session, h.CompanyId, h.Id);
        }
        await c.ExecuteAsync("""
            update doc.document set number=@number, doc_date=@DocDate, comment=@comment, total=@total,
                   updated_at=now(), updated_by=@uid, row_version=row_version+1
             where id=@Id
            """, new { h.Id, number, h.DocDate, comment, total, uid = user.Id }, tx);
        await Audit.WriteAsync(c, tx, user.Id, h.CompanyId, "update", "document", h.Id.ToString(), null,
            new { number, date = h.DocDate.ToString("yyyy-MM-dd"), total }, session.ClientInfo);
        return h.Id;
    }

    /// <summary>
    /// Tipul 1C de origine pentru copia unei operații: se ia din documentul copiat (nu din ce trimite clientul), doar dacă acesta
    /// este un document importat din 1C sau o copie a unuia. Pentru orice altă operație: null.
    /// </summary>
    public static async Task<string?> CopySourceTypeAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, DocumentHeader h)
    {
        if (h.CopiedFromId is not { } src) return null;
        var o = await c.QuerySingleOrDefaultAsync<(string DocType, string? SourceType)>(
            "select doc_type, source_type from doc.document where id=@src and company_id=@companyId", new { src, companyId }, tx);
        if (o.DocType is null) throw new NotFoundException("Documentul copiat");
        if (o.DocType is not (DocumentTypes.Import1C or DocumentTypes.ManualOperation))
            throw new DomainException("Copia trebuie să aibă același tip ca documentul original.");
        return o.SourceType;
    }

    public static async Task<ManualOperationService.HeaderRow> LoadHeaderAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id, string docType) =>
        await c.QuerySingleOrDefaultAsync<ManualOperationService.HeaderRow>(
            $"select {ManualOperationService.HeaderColumns} from doc.document where id=@id and company_id=@companyId and doc_type=@docType",
            new { id, companyId, docType }, tx) ?? throw new NotFoundException("Documentul");

    public static async Task<T> RunAsync<T>(Func<Task<T>> work, string number, int year)
    {
        try { return await work(); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation && e.ConstraintName?.Contains("document") == true)
        { throw new ValidationException([$"Numărul {number} este deja folosit în anul {year}."]); }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.CheckViolation && e.MessageText.StartsWith("Perioada"))
        { throw new DomainException(e.MessageText); }
    }
}

public sealed class BankCashService(Database db, AppSession session) : IBankCashService
{
    private sealed class AccRow
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = "";
        public bool IsCurrency { get; set; }
        public bool IsGroup { get; set; }
        public Guid CompanyId { get; set; }
    }

    private static async Task<AccRow> AccountAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid companyId, Guid? id, string what)
    {
        if (id is null) throw new ValidationException([$"Indicați {what}."]);
        var a = await c.QuerySingleOrDefaultAsync<AccRow>("select id, code, is_currency, is_group, company_id from acc.account where id=@id", new { id }, tx);
        if (a is null || a.CompanyId != companyId) throw new ValidationException([$"{what} nu există în planul de conturi al firmei."]);
        return a;
    }

    private static decimal Mdl(decimal currencyAmount, decimal rate) => decimal.Round(currencyAmount * rate, 2, MidpointRounding.AwayFromZero);

    // ------------------------------------------------------------------ extras bancar

    private sealed class BankRow
    {
        public Guid BankAccountId { get; set; }
        public Guid? BankItemId { get; set; }
        public string? CurrencyCode { get; set; }
        public decimal? Rate { get; set; }
    }

    private sealed class BankLineRow
    {
        public short Direction { get; set; }
        public Guid? CorrAccountId { get; set; }
        public Guid? Sc1 { get; set; }
        public Guid? Sc2 { get; set; }
        public Guid? Sc3 { get; set; }
        public decimal Amount { get; set; }
        public decimal CurrencyAmount { get; set; }
        public string? PaymentNo { get; set; }
        public string? Content { get; set; }
    }

    internal static async Task<BankStatement> LoadBankAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var h = await DocumentStore.LoadHeaderAsync(c, tx, companyId, id, DocumentTypes.BankStatement);
        var b = await c.QuerySingleAsync<BankRow>("select bank_account_id, bank_item_id, currency_code, rate from doc.bank_statement where document_id=@id", new { id }, tx);
        var lines = await c.QueryAsync<BankLineRow>("select * from doc.bank_statement_line where document_id=@id order by line_no", new { id }, tx);
        return new BankStatement
        {
            Header = h.ToHeader(), BankAccountId = b.BankAccountId, BankItemId = b.BankItemId, CurrencyCode = b.CurrencyCode?.Trim(), Rate = b.Rate,
            Lines = lines.Select(l => new BankLine
            {
                Direction = l.Direction, CorrAccountId = l.CorrAccountId, Subconto = [l.Sc1, l.Sc2, l.Sc3], Amount = l.Amount,
                CurrencyAmount = l.CurrencyAmount, PaymentNo = l.PaymentNo, Content = l.Content,
            }).ToList(),
        };
    }

    public async Task<BankStatement> GetBankStatementAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadBankAsync(c, null, companyId, id);
    }

    public async Task<BankStatement> SaveBankStatementAsync(BankStatement doc, bool post, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        if (post) session.Demand(Permissions.PostDocuments);
        var h = doc.Header;
        h.DocType = DocumentTypes.BankStatement;
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, h.CompanyId);
            return await SaveBankCoreAsync(c, tx, session, doc, post);
        }, ct: ct), h.Number, h.DocDate.Year);
    }

    /// <summary>Validează și scrie extrasul în tranzacția dată (folosit și de importul din PDF). Drepturile se verifică de apelant.</summary>
    internal static async Task<BankStatement> SaveBankCoreAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppSession session, BankStatement doc, bool post)
    {
        var h = doc.Header;
        h.DocType = DocumentTypes.BankStatement;
        {
            var bank = await AccountAsync(c, tx, h.CompanyId, doc.BankAccountId, "contul bancar (contabil)");
            var errors = new List<string>();
            if (bank.IsGroup) errors.Add($"Contul {bank.Code} este cont-grup; alegeți un subcont.");
            if (bank.IsCurrency)
            {
                if (string.IsNullOrEmpty(doc.CurrencyCode) || doc.CurrencyCode == "MDL") errors.Add($"Contul {bank.Code} este valutar: indicați valuta extrasului.");
                if (doc.Rate is not > 0) errors.Add("Indicați cursul valutar (MDL pentru 1 unitate).");
            }
            else { doc.CurrencyCode = null; doc.Rate = null; }
            if (doc.Lines.Count == 0) errors.Add("Extrasul nu are niciun rând.");
            for (var i = 0; i < doc.Lines.Count; i++)
            {
                var l = doc.Lines[i];
                if (l.Direction is not (1 or -1)) errors.Add($"Rândul {i + 1}: alegeți încasare sau plată.");
                if (l.CorrAccountId is null) errors.Add($"Rândul {i + 1}: indicați contul corespondent.");
                if (bank.IsCurrency && errors.Count == 0) l.Amount = Mdl(l.CurrencyAmount, doc.Rate!.Value);
                if (!bank.IsCurrency) l.CurrencyAmount = 0;
                if ((bank.IsCurrency ? l.CurrencyAmount : l.Amount) <= 0) errors.Add($"Rândul {i + 1}: suma trebuie să fie pozitivă.");
                if (!Money.IsValidAmount(l.Amount) || !Money.IsValidAmount(l.CurrencyAmount)) errors.Add($"Rândul {i + 1}: cel mult 2 zecimale.");
            }
            if (errors.Count > 0) throw new ValidationException(errors);

            var id = await DocumentStore.SaveHeaderAsync(c, tx, session, h, doc.Lines.Sum(l => l.Amount), post);
            await c.ExecuteAsync("""
                delete from doc.bank_statement_line where document_id=@id;
                delete from doc.bank_statement where document_id=@id;
                insert into doc.bank_statement (document_id, bank_account_id, bank_item_id, currency_code, rate)
                values (@id, @BankAccountId, @BankItemId, @CurrencyCode, @Rate);
                """, new { id, doc.BankAccountId, doc.BankItemId, doc.CurrencyCode, doc.Rate }, tx);
            var n = 0;
            foreach (var l in doc.Lines)
                await c.ExecuteAsync("""
                    insert into doc.bank_statement_line (document_id, line_no, direction, corr_account_id, sc1, sc2, sc3, amount, currency_amount, payment_no, content)
                    values (@id, @n, @dir, @CorrAccountId, @s1, @s2, @s3, @Amount, @CurrencyAmount, @PaymentNo, @Content)
                    """, new { id, n = ++n, dir = (short)l.Direction, l.CorrAccountId, s1 = l.Subconto[0], s2 = l.Subconto[1], s3 = l.Subconto[2],
                               l.Amount, l.CurrencyAmount, PaymentNo = Clean(l.PaymentNo), Content = Clean(l.Content) }, tx);
            if (post) await PostingEngine.PostAsync(c, tx, session, h.CompanyId, id);
            return await LoadBankAsync(c, tx, h.CompanyId, id);
        }
    }

    // ------------------------------------------------------------------ dispoziții de casă

    private sealed class CashRow
    {
        public Guid CashAccountId { get; set; }
        public Guid? CorrAccountId { get; set; }
        public Guid? Sc1 { get; set; }
        public Guid? Sc2 { get; set; }
        public Guid? Sc3 { get; set; }
        public decimal Amount { get; set; }
        public string? CurrencyCode { get; set; }
        public decimal CurrencyAmount { get; set; }
        public decimal? Rate { get; set; }
        public string? Person { get; set; }
        public string? Basis { get; set; }
        public string? Attachment { get; set; }
        public decimal VatAmount { get; set; }
    }

    internal static async Task<CashOrder> LoadCashAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var type = await c.ExecuteScalarAsync<string?>("select doc_type from doc.document where id=@id and company_id=@companyId", new { id, companyId }, tx)
                   ?? throw new NotFoundException("Documentul");
        var h = await DocumentStore.LoadHeaderAsync(c, tx, companyId, id, type);
        var r = await c.QuerySingleAsync<CashRow>("select * from doc.cash_order where document_id=@id", new { id }, tx);
        return new CashOrder
        {
            Header = h.ToHeader(), CashAccountId = r.CashAccountId, CorrAccountId = r.CorrAccountId, Subconto = [r.Sc1, r.Sc2, r.Sc3],
            Amount = r.Amount, CurrencyCode = r.CurrencyCode?.Trim(), CurrencyAmount = r.CurrencyAmount, Rate = r.Rate,
            Person = r.Person, Basis = r.Basis, Attachment = r.Attachment, VatAmount = r.VatAmount,
        };
    }

    public async Task<CashOrder> GetCashOrderAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadCashAsync(c, null, companyId, id);
    }

    public async Task<CashOrder> SaveCashOrderAsync(CashOrder doc, bool post, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        if (post) session.Demand(Permissions.PostDocuments);
        var h = doc.Header;
        if (h.DocType is not (DocumentTypes.CashReceipt or DocumentTypes.CashPayment)) throw new DomainException("Tip de dispoziție necunoscut.");
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, h.CompanyId);
            var cash = await AccountAsync(c, tx, h.CompanyId, doc.CashAccountId, "contul casei");
            await AccountAsync(c, tx, h.CompanyId, doc.CorrAccountId, "contul corespondent");
            var errors = new List<string>();
            if (cash.IsGroup) errors.Add($"Contul {cash.Code} este cont-grup; alegeți un subcont.");
            if (cash.IsCurrency)
            {
                if (string.IsNullOrEmpty(doc.CurrencyCode) || doc.CurrencyCode == "MDL") errors.Add($"Contul {cash.Code} este valutar: indicați valuta.");
                if (doc.Rate is not > 0) errors.Add("Indicați cursul valutar.");
                if (errors.Count == 0) doc.Amount = Mdl(doc.CurrencyAmount, doc.Rate!.Value);
            }
            else { doc.CurrencyCode = null; doc.Rate = null; doc.CurrencyAmount = 0; }
            if (doc.Amount <= 0) errors.Add("Suma trebuie să fie pozitivă.");
            if (!Money.IsValidAmount(doc.Amount) || !Money.IsValidAmount(doc.VatAmount)) errors.Add("Sumele au cel mult 2 zecimale.");
            if (doc.VatAmount > doc.Amount) errors.Add("TVA nu poate depăși suma.");
            if (string.IsNullOrWhiteSpace(doc.Person)) errors.Add(doc.IsReceipt ? "Indicați de la cine se primesc banii." : "Indicați cui se eliberează banii.");
            if (errors.Count > 0) throw new ValidationException(errors);

            var id = await DocumentStore.SaveHeaderAsync(c, tx, session, h, doc.Amount, post);
            await c.ExecuteAsync("""
                delete from doc.cash_order where document_id=@id;
                insert into doc.cash_order (document_id, cash_account_id, corr_account_id, sc1, sc2, sc3, amount, currency_code, currency_amount, rate,
                                            person, basis, attachment, vat_amount)
                values (@id, @CashAccountId, @CorrAccountId, @s1, @s2, @s3, @Amount, @CurrencyCode, @CurrencyAmount, @Rate, @person, @basis, @attachment, @VatAmount)
                """, new { id, doc.CashAccountId, doc.CorrAccountId, s1 = doc.Subconto[0], s2 = doc.Subconto[1], s3 = doc.Subconto[2], doc.Amount,
                           doc.CurrencyCode, doc.CurrencyAmount, doc.Rate, person = Clean(doc.Person), basis = Clean(doc.Basis),
                           attachment = Clean(doc.Attachment), doc.VatAmount }, tx);
            if (post) await PostingEngine.PostAsync(c, tx, session, h.CompanyId, id);
            return await LoadCashAsync(c, tx, h.CompanyId, id);
        }, ct: ct), h.Number, h.DocDate.Year);
    }

    // ------------------------------------------------------------------ ordin de plată

    private sealed class PayRow
    {
        public Guid? PayerBankItemId { get; set; }
        public Guid? BeneficiaryId { get; set; }
        public string? BeneficiaryName { get; set; }
        public string? BeneficiaryFiscalCode { get; set; }
        public string? BeneficiaryIban { get; set; }
        public string? BeneficiaryBank { get; set; }
        public string? BeneficiaryBankCode { get; set; }
        public decimal Amount { get; set; }
        public decimal VatAmount { get; set; }
        public string Purpose { get; set; } = "";
        public bool Urgent { get; set; }
    }

    public async Task<PaymentOrder> GetPaymentOrderAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadPayAsync(c, null, companyId, id);
    }

    private static async Task<PaymentOrder> LoadPayAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var h = await DocumentStore.LoadHeaderAsync(c, tx, companyId, id, DocumentTypes.PaymentOrder);
        var r = await c.QuerySingleAsync<PayRow>("select * from doc.payment_order where document_id=@id", new { id }, tx);
        return new PaymentOrder
        {
            Header = h.ToHeader(), PayerBankItemId = r.PayerBankItemId, BeneficiaryId = r.BeneficiaryId, BeneficiaryName = r.BeneficiaryName,
            BeneficiaryFiscalCode = r.BeneficiaryFiscalCode, BeneficiaryIban = r.BeneficiaryIban, BeneficiaryBank = r.BeneficiaryBank,
            BeneficiaryBankCode = r.BeneficiaryBankCode, Amount = r.Amount, VatAmount = r.VatAmount, Purpose = r.Purpose, Urgent = r.Urgent,
        };
    }

    public async Task<PaymentOrder> SavePaymentOrderAsync(PaymentOrder doc, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        var h = doc.Header;
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, h.CompanyId);
            return await SavePaymentOrderCoreAsync(c, tx, session, doc);
        }, ct: ct), h.Number, h.DocDate.Year);
    }

    /// <summary>Validează și scrie ordinul de plată în tranzacția dată (folosit și de importul din PDF).</summary>
    internal static async Task<PaymentOrder> SavePaymentOrderCoreAsync(NpgsqlConnection c, NpgsqlTransaction tx, AppSession session, PaymentOrder doc)
    {
        var h = doc.Header;
        h.DocType = DocumentTypes.PaymentOrder;
        var errors = new List<string>();
        if (doc.Amount <= 0 || !Money.IsValidAmount(doc.Amount)) errors.Add("Suma trebuie să fie pozitivă, cu cel mult 2 zecimale.");
        if (doc.VatAmount < 0 || doc.VatAmount > doc.Amount) errors.Add("TVA trebuie să fie între 0 și suma plății.");
        if (string.IsNullOrWhiteSpace(doc.Purpose)) errors.Add("Destinația plății este obligatorie.");
        if (string.IsNullOrWhiteSpace(doc.BeneficiaryName)) errors.Add("Indicați beneficiarul.");
        if (doc.PayerBankItemId is null) errors.Add("Indicați contul bancar al plătitorului.");
        var iban = doc.BeneficiaryIban?.Replace(" ", "").ToUpperInvariant();
        if (string.IsNullOrEmpty(iban)) errors.Add("Indicați IBAN-ul beneficiarului.");
        else if (!System.Text.RegularExpressions.Regex.IsMatch(iban, "^[A-Z0-9]{5,34}$")) errors.Add("IBAN-ul beneficiarului nu este valid.");
        if (errors.Count > 0) throw new ValidationException(errors);
        doc.BeneficiaryIban = iban;
        {
            var id = await DocumentStore.SaveHeaderAsync(c, tx, session, h, doc.Amount, post: false);
            await c.ExecuteAsync("""
                delete from doc.payment_order where document_id=@id;
                insert into doc.payment_order (document_id, payer_bank_item_id, beneficiary_id, beneficiary_name, beneficiary_fiscal_code, beneficiary_iban,
                       beneficiary_bank, beneficiary_bank_code, amount, vat_amount, purpose, urgent)
                values (@id, @PayerBankItemId, @BeneficiaryId, @BeneficiaryName, @BeneficiaryFiscalCode, @BeneficiaryIban, @BeneficiaryBank,
                        @BeneficiaryBankCode, @Amount, @VatAmount, @Purpose, @Urgent)
                """, new { id, doc.PayerBankItemId, doc.BeneficiaryId, BeneficiaryName = Clean(doc.BeneficiaryName), BeneficiaryFiscalCode = Clean(doc.BeneficiaryFiscalCode),
                           doc.BeneficiaryIban, BeneficiaryBank = Clean(doc.BeneficiaryBank), BeneficiaryBankCode = Clean(doc.BeneficiaryBankCode),
                           doc.Amount, doc.VatAmount, Purpose = doc.Purpose.Trim(), doc.Urgent }, tx);
            return await LoadPayAsync(c, tx, h.CompanyId, id);
        }
    }

    public async Task<decimal> BalanceAtAsync(Guid companyId, Guid accountId, Guid? subconto1, DateOnly date, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await BalanceAtAsync(c, null, companyId, accountId, subconto1, date);
    }

    /// <summary>Sold net la începutul zilei: rulajele lunilor anterioare + înregistrările din luna curentă anterioare datei.</summary>
    internal static Task<decimal> BalanceAtAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid accountId, Guid? sc1, DateOnly date) =>
        c.ExecuteScalarAsync<decimal>("""
            select coalesce((select sum(dt - ct) from acc.turnover where company_id=@companyId and account_id=@accountId
                               and period < date_trunc('month', @date::date)::date and (@sc1::uuid is null or sc1=@sc1)), 0)
                 + coalesce((select sum(case when debit_account_id=@accountId and (@sc1::uuid is null or dt_sc1=@sc1) then amount else 0 end)
                                  - sum(case when credit_account_id=@accountId and (@sc1::uuid is null or ct_sc1=@sc1) then amount else 0 end)
                               from acc.entry where company_id=@companyId and entry_date >= date_trunc('month', @date::date)::date and entry_date < @date
                                and (debit_account_id=@accountId or credit_account_id=@accountId)), 0)
            """, new { companyId, accountId, sc1, date }, tx);

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

// ------------------------------------------------------------------ reguli de contabilizare

internal sealed class BankStatementPosting : IPostingHandler
{
    public string DocType => DocumentTypes.BankStatement;

    public async Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader doc)
    {
        var s = await BankCashService.LoadBankAsync(c, tx, doc.CompanyId, doc.Id);
        var bankSc = await BankSubcontoAsync(c, tx, s.BankAccountId!.Value, s.BankItemId);
        return s.Lines.Select(l =>
        {
            var e = new EntryLine
            {
                Amount = l.Amount, CurrencyCode = s.CurrencyCode, CurrencyAmount = s.CurrencyCode is null ? 0 : l.CurrencyAmount,
                Content = l.Content ?? (l.Direction > 0 ? "Încasare în cont" : "Plată din cont") + (l.PaymentNo is { } p ? $", OP nr. {p}" : ""),
            };
            if (l.Direction > 0)
            {
                e.DebitAccountId = s.BankAccountId; e.DebitSubconto = bankSc;
                e.CreditAccountId = l.CorrAccountId; e.CreditSubconto = (Guid?[])l.Subconto.Clone();
            }
            else
            {
                e.DebitAccountId = l.CorrAccountId; e.DebitSubconto = (Guid?[])l.Subconto.Clone();
                e.CreditAccountId = s.BankAccountId; e.CreditSubconto = bankSc;
            }
            return e;
        }).ToList();
    }

    /// <summary>Dacă contul bancar are subconto „bank_account” pe poziția 1, se completează cu contul bancar din antet.</summary>
    internal static async Task<Guid?[]> BankSubcontoAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid accountId, Guid? item)
    {
        var kind = await c.ExecuteScalarAsync<string?>("select kind_code from acc.account_subconto where account_id=@accountId and position=1", new { accountId }, tx);
        return kind == "bank_account" ? [item, null, null] : new Guid?[3];
    }
}

internal sealed class CashOrderPosting(string docType) : IPostingHandler, IPostingCheck
{
    public string DocType => docType;

    public async Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader doc)
    {
        var o = await BankCashService.LoadCashAsync(c, tx, doc.CompanyId, doc.Id);
        var e = new EntryLine
        {
            Amount = o.Amount, CurrencyCode = o.CurrencyCode, CurrencyAmount = o.CurrencyCode is null ? 0 : o.CurrencyAmount,
            Content = (o.IsReceipt ? "Încasat de la " : "Plătit către ") + o.Person + (o.Basis is { } b ? $" ({b})" : ""),
        };
        if (o.IsReceipt)
        {
            e.DebitAccountId = o.CashAccountId;
            e.CreditAccountId = o.CorrAccountId; e.CreditSubconto = (Guid?[])o.Subconto.Clone();
        }
        else
        {
            e.DebitAccountId = o.CorrAccountId; e.DebitSubconto = (Guid?[])o.Subconto.Clone();
            e.CreditAccountId = o.CashAccountId;
        }
        return [e];
    }

    /// <summary>Casa nu poate avea sold negativ la sfârșitul zilei plății (nu se plătesc bani care nu există).</summary>
    public async Task CheckAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader doc)
    {
        if (doc.DocType != DocumentTypes.CashPayment) return;
        var cash = await c.ExecuteScalarAsync<Guid>("select cash_account_id from doc.cash_order where document_id=@Id", doc, tx);
        var balance = await BankCashService.BalanceAtAsync(c, tx, doc.CompanyId, cash, null, doc.DocDate.AddDays(1));
        if (balance < 0)
            throw new DomainException($"Sold insuficient în casă: după această plată soldul la {doc.DocDate:dd.MM.yyyy} ar fi {balance:N2} lei. " +
                                      "Înregistrați mai întâi încasările din ziua respectivă.");
    }
}
