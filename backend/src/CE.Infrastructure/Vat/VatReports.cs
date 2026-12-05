using CE.Application;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;

namespace CE.Infrastructure.Vat;

/// <summary>
/// Registrele TVA (livrări / procurări) din documentele contabilizate și calculul TVA pe perioadă.
/// Controlul se face față de rulajele contului TVA 534.4 (cel folosit în bazele 1C analizate: „НДС к уплате”, „Выделен НДС”).
/// </summary>
public sealed class VatReports(Database db, AppSession session) : IVatReports
{
    public const string VatAccountCode = "534.4";

    private sealed class Row
    {
        public DateOnly DocDate { get; set; }
        public Guid Id { get; set; }
        public string Number { get; set; } = "";
        public string? InvoiceNo { get; set; }
        public DateOnly? InvoiceDate { get; set; }
        public string? Partner { get; set; }
        public string? FiscalCode { get; set; }
        public string? VatCode { get; set; }
        public decimal B20 { get; set; }
        public decimal V20 { get; set; }
        public decimal B8 { get; set; }
        public decimal V8 { get; set; }
        public decimal Bo { get; set; }
        public decimal Vo { get; set; }
        public decimal B0 { get; set; }
        public decimal Bx { get; set; }
    }

    private async Task<IReadOnlyList<VatRegisterRow>> RegisterAsync(Guid companyId, string type, DateOnly from, DateOnly to)
    {
        session.Demand(Permissions.ViewReports);
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
        await using var c = await db.OpenAsync();
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var rows = await c.QueryAsync<Row>($"""
            select d.doc_date, d.id, d.number,
                   {(type == DocumentTypes.SalesInvoice ? "s.fiscal_invoice_no as invoice_no, d.doc_date as invoice_date" : "s.partner_doc_no as invoice_no, s.partner_doc_date as invoice_date")},
                   a.name as partner, p.fiscal_code, p.vat_code,
                   coalesce(sum(l.amount) filter (where not l.vat_exempt and l.vat_rate = 20), 0) as b20,
                   coalesce(sum(l.vat_amount) filter (where not l.vat_exempt and l.vat_rate = 20), 0) as v20,
                   coalesce(sum(l.amount) filter (where not l.vat_exempt and l.vat_rate = 8), 0) as b8,
                   coalesce(sum(l.vat_amount) filter (where not l.vat_exempt and l.vat_rate = 8), 0) as v8,
                   coalesce(sum(l.amount) filter (where not l.vat_exempt and l.vat_rate not in (0, 8, 20)), 0) as bo,
                   coalesce(sum(l.vat_amount) filter (where not l.vat_exempt and l.vat_rate not in (0, 8, 20)), 0) as vo,
                   coalesce(sum(l.amount) filter (where not l.vat_exempt and l.vat_rate = 0), 0) as b0,
                   coalesce(sum(l.amount) filter (where l.vat_exempt), 0) as bx
              from doc.document d
              join doc.stock_doc s on s.document_id = d.id
              join doc.stock_doc_line l on l.document_id = d.id
              left join ref.analytic a on a.id = s.counterparty_id
              left join ref.counterparty p on p.id = s.counterparty_id
             where d.company_id = @companyId and d.doc_type = @type and d.status = 'posted' and d.doc_date between @from and @to
             group by d.id, d.doc_date, d.number, s.fiscal_invoice_no, s.partner_doc_no, s.partner_doc_date, a.name, p.fiscal_code, p.vat_code, d.created_at
             order by d.doc_date, d.created_at
            """, new { companyId, type, from, to });
        var n = 0;
        return rows.Select(r => new VatRegisterRow(++n, r.DocDate, r.Id, r.Number, r.InvoiceNo, r.InvoiceDate, r.Partner ?? "", r.FiscalCode, r.VatCode,
            r.B20, r.V20, r.B8, r.V8, r.Bo, r.Vo, r.B0, r.Bx)).ToList();
    }

    public Task<IReadOnlyList<VatRegisterRow>> SalesRegisterAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        RegisterAsync(companyId, DocumentTypes.SalesInvoice, from, to);

    public Task<IReadOnlyList<VatRegisterRow>> PurchaseRegisterAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        RegisterAsync(companyId, DocumentTypes.GoodsReceipt, from, to);

    public async Task<VatSummary> SummaryAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var sales = await SalesRegisterAsync(companyId, from, to, ct);
        var purchases = await PurchaseRegisterAsync(companyId, from, to, ct);
        await using var c = await db.OpenAsync(ct);
        var payer = await c.ExecuteScalarAsync<bool>("select is_vat_payer from core.company where id=@companyId", new { companyId });
        var vatAcc = await c.ExecuteScalarAsync<Guid?>("select id from acc.account where company_id=@companyId and code=@code", new { companyId, code = VatAccountCode });
        var notes = new List<string>();
        decimal ct_ = 0, dt_ = 0;
        if (vatAcc is null) notes.Add($"Contul {VatAccountCode} nu există în planul de conturi; controlul contabil nu este posibil.");
        else
        {
            (dt_, ct_) = await c.QuerySingleAsync<(decimal, decimal)>("""
                select coalesce(sum(amount) filter (where debit_account_id = @a), 0), coalesce(sum(amount) filter (where credit_account_id = @a), 0)
                  from acc.entry where company_id=@companyId and entry_date between @from and @to and (debit_account_id = @a or credit_account_id = @a)
                """, new { companyId, a = vatAcc, from, to });
        }
        if (!payer) notes.Add("Firma nu este înregistrată ca plătitor de TVA: TVA de la furnizori nu se deduce (este inclusă în costul bunurilor).");
        var noInvoice = sales.Count(r => string.IsNullOrEmpty(r.InvoiceNo) && r.TotalVat != 0);
        if (noInvoice > 0) notes.Add($"{noInvoice} facturi de livrare cu TVA nu au seria și numărul facturii fiscale completate.");
        var noCode = purchases.Count(r => r.TotalVat != 0 && string.IsNullOrEmpty(r.PartnerVatCode));
        if (noCode > 0) notes.Add($"{noCode} procurări cu TVA au furnizori fără cod TVA în nomenclator (verificați dreptul de deducere).");
        var s = new VatSummary(from, to,
            sales.Sum(r => r.Base20), sales.Sum(r => r.Vat20), sales.Sum(r => r.Base8), sales.Sum(r => r.Vat8), sales.Sum(r => r.BaseOther), sales.Sum(r => r.VatOther),
            sales.Sum(r => r.Base0), sales.Sum(r => r.BaseExempt), purchases.Sum(r => r.TotalBase), purchases.Sum(r => r.TotalVat), payer, ct_, dt_, notes);
        if (vatAcc is not null && (s.OtherCredit != 0 || s.OtherDebit != 0))
            notes.Add($"Contul {VatAccountCode} are în perioadă și înregistrări din alte documente (operații manuale, import 1C, extrase): " +
                      $"Ct {s.OtherCredit:N2}, Dt {s.OtherDebit:N2}. Verificați-le înainte de completarea declarației.");
        return s;
    }
}
