namespace CE.Application;

/// <summary>Rând al registrului livrărilor / procurărilor: bazele impozabile și TVA pe cote.</summary>
public sealed record VatRegisterRow(int No, DateOnly Date, Guid DocumentId, string DocNumber, string? InvoiceNo, DateOnly? InvoiceDate,
    string Partner, string? PartnerFiscalCode, string? PartnerVatCode,
    decimal Base20, decimal Vat20, decimal Base8, decimal Vat8, decimal BaseOther, decimal VatOther, decimal Base0, decimal BaseExempt)
{
    public decimal TotalBase => Base20 + Base8 + BaseOther + Base0 + BaseExempt;
    public decimal TotalVat => Vat20 + Vat8 + VatOther;
}

public sealed record VatSummary(DateOnly From, DateOnly To,
    decimal SalesBase20, decimal SalesVat20, decimal SalesBase8, decimal SalesVat8, decimal SalesBaseOther, decimal SalesVatOther,
    decimal SalesBase0, decimal SalesBaseExempt, decimal PurchasesBase, decimal PurchasesVat, bool IsVatPayer,
    decimal AccountCredit, decimal AccountDebit, IReadOnlyList<string> Notes)
{
    public decimal SalesVat => SalesVat20 + SalesVat8 + SalesVatOther;
    public decimal DeductibleVat => IsVatPayer ? PurchasesVat : 0;
    /// <summary>Pozitiv = TVA de plată la buget; negativ = TVA spre deducere în perioadele următoare / de restituit.</summary>
    public decimal VatPayable => SalesVat - DeductibleVat;
    /// <summary>TVA calculată/dedusă din alte documente (operații manuale, import 1C) — diferența dintre contul TVA și registre.</summary>
    public decimal OtherCredit => AccountCredit - SalesVat;
    public decimal OtherDebit => AccountDebit - DeductibleVat;
}

public interface IVatReports
{
    Task<IReadOnlyList<VatRegisterRow>> SalesRegisterAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<IReadOnlyList<VatRegisterRow>> PurchaseRegisterAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default);
    Task<VatSummary> SummaryAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
