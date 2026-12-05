namespace CE.Platform.Documents;

public sealed class StockLine
{
    public Guid? ItemId { get; set; }
    public Guid? AccountId { get; set; }
    public Guid? RevenueAccountId { get; set; }
    public Guid? CostAccountId { get; set; }
    public decimal Quantity { get; set; }
    public decimal QuantityBook { get; set; }
    public decimal Price { get; set; }
    public decimal Amount { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    /// <summary>Livrare / procurare scutită de TVA (nu se confundă cu cota 0%).</summary>
    public bool VatExempt { get; set; }

    public StockLine Clone() => (StockLine)MemberwiseClone();
}

/// <summary>Document de stoc: recepție, factură, transfer, casare, inventariere (câmpurile folosite depind de tip).</summary>
public sealed class StockDocument
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.GoodsReceipt };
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
    /// <summary>Seria și numărul facturii fiscale (factură: cea emisă; recepție: se folosește PartnerDocNo).</summary>
    public string? FiscalInvoiceNo { get; set; }
    public List<StockLine> Lines { get; set; } = [];

    /// <summary>
    /// Defalcarea pe cote (bază și TVA): cota standard, cotele reduse, 0 % și scutirile — aceeași pentru formular, tipar și declarația TVA.
    /// </summary>
    public IReadOnlyList<VatBreakdown> VatByRate() => Lines.Where(l => l.Amount != 0 || l.VatAmount != 0)
        .GroupBy(l => (l.VatExempt, Rate: l.VatExempt ? 0m : l.VatRate))
        .Select(g => new VatBreakdown(g.Key.Rate, g.Key.VatExempt, g.Sum(l => l.Amount), g.Sum(l => l.VatAmount)))
        .OrderByDescending(v => v.Rate).ThenBy(v => v.Exempt).ToList();

    public decimal NetTotal => Lines.Sum(l => l.Amount);
    public decimal VatTotal => Lines.Sum(l => l.VatAmount);
    public decimal Total => NetTotal + VatTotal;

    /// <summary>
    /// Recalculează suma și TVA pe rânduri (aceeași regulă pe client și pe server):
    /// suma = cantitate × preț; dacă prețurile includ TVA, TVA = suma × cota / (100 + cota) și se scade din sumă.
    /// </summary>
    public void Recalculate()
    {
        foreach (var l in Lines)
        {
            var gross = decimal.Round(l.Quantity * l.Price, 2, MidpointRounding.AwayFromZero);
            if (Header.DocType is DocumentTypes.StockTransfer or DocumentTypes.StockWriteOff) { l.Amount = 0; l.VatAmount = 0; continue; }
            if (Header.DocType == DocumentTypes.InventoryCount)
            {
                l.Amount = decimal.Round((l.Quantity - l.QuantityBook) * l.Price, 2, MidpointRounding.AwayFromZero);
                l.VatAmount = 0;
                continue;
            }
            if (l.VatExempt) l.VatRate = 0;
            if (PricesIncludeVat)
            {
                l.VatAmount = decimal.Round(gross * l.VatRate / (100 + l.VatRate), 2, MidpointRounding.AwayFromZero);
                l.Amount = gross - l.VatAmount;
            }
            else
            {
                l.Amount = gross;
                l.VatAmount = decimal.Round(gross * l.VatRate / 100, 2, MidpointRounding.AwayFromZero);
            }
        }
    }
}

/// <summary>Baza impozabilă și TVA pentru o cotă (sau pentru livrările scutite).</summary>
public sealed record VatBreakdown(decimal Rate, bool Exempt, decimal Base, decimal Vat)
{
    public string Label => Exempt ? "Scutit de TVA" : $"{Rate:0.##}%";
}
