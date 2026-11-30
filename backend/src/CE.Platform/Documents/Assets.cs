namespace CE.Platform.Documents;

public sealed class AssetLine
{
    public Guid? AssetId { get; set; }
    public Guid? AssetAccountId { get; set; }
    public Guid? DepreciationAccountId { get; set; }
    public Guid? ExpenseAccountId { get; set; }
    public Guid? SourceAccountId { get; set; }
    public Guid? SourceSc1 { get; set; }
    public decimal Amount { get; set; }
    public AssetLine Clone() => (AssetLine)MemberwiseClone();
}

/// <summary>Punere în funcțiune / calculul amortizării / ieșire (aceleași rânduri, câmpurile folosite depind de tip).</summary>
public sealed class AssetDocument
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.Depreciation };
    public List<AssetLine> Lines { get; set; } = [];
    public decimal Total => Lines.Sum(l => l.Amount);
}
