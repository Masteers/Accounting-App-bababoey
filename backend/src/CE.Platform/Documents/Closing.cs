namespace CE.Platform.Documents;

/// <summary>Documentele de închidere: conturile 6/7 → 351 (+ rezultatul net în 333), reevaluarea valutară, transferul 333 → 332.</summary>
public sealed class ClosingDocument
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.PeriodClosing };
    public Guid? ResultAccountId { get; set; }
    public bool TransferNet { get; set; } = true;
    public Guid? FxGainAccountId { get; set; }
    public Guid? FxLossAccountId { get; set; }
}

public sealed class ReportLine
{
    public Guid Id { get; set; }
    public string Report { get; set; } = "BS";
    public int Sort { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Formula { get; set; } = "";
    public bool IsTotal { get; set; }
}
