namespace CE.Platform.Documents;

/// <summary>Rând de extras bancar: încasare (+1) sau plată (−1) pe un cont corespondent cu analitica lui.</summary>
public sealed class BankLine
{
    public int Direction { get; set; } = 1;
    public Guid? CorrAccountId { get; set; }
    public Guid?[] Subconto { get; set; } = new Guid?[3];
    public decimal Amount { get; set; }
    public decimal CurrencyAmount { get; set; }
    public string? PaymentNo { get; set; }
    public string? Content { get; set; }

    public BankLine Clone()
    {
        var l = (BankLine)MemberwiseClone();
        l.Subconto = (Guid?[])Subconto.Clone();
        return l;
    }
}

public sealed class BankStatement
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.BankStatement };
    public Guid? BankAccountId { get; set; }      // contul contabil 242.x / 243.x
    public Guid? BankItemId { get; set; }         // contul bancar al firmei (subconto)
    public string? CurrencyCode { get; set; }
    public decimal? Rate { get; set; }
    public List<BankLine> Lines { get; set; } = [];

    public decimal Receipts => Lines.Where(l => l.Direction > 0).Sum(l => l.Amount);
    public decimal Payments => Lines.Where(l => l.Direction < 0).Sum(l => l.Amount);
}

/// <summary>Dispoziție de încasare / de plată (un singur cont corespondent).</summary>
public sealed class CashOrder
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.CashReceipt };
    public bool IsReceipt => Header.DocType == DocumentTypes.CashReceipt;
    public Guid? CashAccountId { get; set; }
    public Guid? CorrAccountId { get; set; }
    public Guid?[] Subconto { get; set; } = new Guid?[3];
    public decimal Amount { get; set; }
    public string? CurrencyCode { get; set; }
    public decimal CurrencyAmount { get; set; }
    public decimal? Rate { get; set; }
    public string? Person { get; set; }
    public string? Basis { get; set; }
    public string? Attachment { get; set; }
    public decimal VatAmount { get; set; }
}

public sealed class PaymentOrder
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.PaymentOrder };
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
