namespace CE.Platform.Documents;

public enum DocumentStatus { Draft, Posted }

public static class DocumentTypes
{
    public const string ManualOperation = "manual_operation";
    public const string Import1C = "import_1c";
    public const string BankStatement = "bank_statement";
    public const string CashReceipt = "cash_receipt";
    public const string CashPayment = "cash_payment";
    public const string PaymentOrder = "payment_order";
    public const string GoodsReceipt = "goods_receipt";
    public const string SalesInvoice = "sales_invoice";
    public const string StockTransfer = "stock_transfer";
    public const string StockWriteOff = "stock_writeoff";
    public const string InventoryCount = "inventory_count";

    public const string AssetCommissioning = "asset_commissioning";
    public const string Depreciation = "depreciation";
    public const string AssetDisposal = "asset_disposal";
    public const string Payroll = "payroll";
    public const string PayrollPayment = "payroll_payment";
    public static readonly string[] PayrollTypes = [Payroll, PayrollPayment];

    public const string PeriodClosing = "period_closing";
    public const string FxRevaluation = "fx_revaluation";
    public const string ResultTransfer = "result_transfer";
    public static readonly string[] ClosingTypes = [PeriodClosing, FxRevaluation, ResultTransfer];

    public static readonly string[] AssetTypes = [AssetCommissioning, Depreciation, AssetDisposal];

    public static readonly string[] StockTypes = [GoodsReceipt, SalesInvoice, StockTransfer, StockWriteOff, InventoryCount];
    /// <summary>Documentele al căror cost depinde de ordinea cronologică (ieșiri evaluate la cost mediu).</summary>
    public static readonly string[] CostDependentTypes = [SalesInvoice, StockTransfer, StockWriteOff, InventoryCount];

    /// <summary>Tipurile care se editează ca operație manuală (rânduri Dt/Ct introduse direct).</summary>
    public static bool IsEntryBased(string type) => type is ManualOperation or Import1C;

    public static string NameOf(string type) => type switch
    {
        ManualOperation => "Operație manuală",
        Import1C => "Document importat (1C 7.7)",
        BankStatement => "Extras bancar",
        CashReceipt => "Dispoziție de încasare",
        CashPayment => "Dispoziție de plată",
        PaymentOrder => "Ordin de plată",
        GoodsReceipt => "Factură de achiziție",
        SalesInvoice => "Factură de vânzare",
        StockTransfer => "Transfer între gestiuni",
        StockWriteOff => "Casarea stocurilor",
        InventoryCount => "Inventarierea stocurilor",
        AssetCommissioning => "Punerea în funcțiune a mijloacelor fixe",
        Depreciation => "Calculul amortizării",
        AssetDisposal => "Ieșirea mijloacelor fixe",
        Payroll => "Calculul salariului",
        PayrollPayment => "Plata salariului",
        PeriodClosing => "Închiderea conturilor de venituri și cheltuieli",
        FxRevaluation => "Reevaluarea valutară",
        ResultTransfer => "Transferul rezultatului anului precedent",
        _ => type,
    };
}

/// <summary>Antetul comun al documentelor (doc.document).</summary>
public sealed class DocumentHeader
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string DocType { get; set; } = "";
    public string Number { get; set; } = "";
    public DateOnly DocDate { get; set; }
    public DocumentStatus Status { get; set; }
    public bool IsMarkedDeleted { get; set; }
    public string? Comment { get; set; }
    public decimal Total { get; set; }
    public Guid? ReversesDocumentId { get; set; }
    /// <summary>Documentul din care a fost copiat (1C: „Копировать”, F9) — doar trasabilitate; copia este independentă.</summary>
    public Guid? CopiedFromId { get; set; }
    /// <summary>Tipul documentului 1C de origine (pentru documentele importate și copiile lor), ex. „ПоступлениеТМЦ”.</summary>
    public string? SourceType { get; set; }
    public int RowVersion { get; set; }
    /// <summary>Utilizatorul care a creat documentul (persoana responsabilă de introducere) și momentul creării — doar citire.</summary>
    public string? AuthorName { get; set; }
    public DateTime? CreatedAt { get; set; }
    public bool IsNew => RowVersion == 0;
}

/// <summary>Rând de operație manuală = o înregistrare contabilă Dt/Ct introdusă de utilizator.</summary>
public sealed class EntryLine
{
    public Guid? DebitAccountId { get; set; }
    public Guid? CreditAccountId { get; set; }
    public Guid?[] DebitSubconto { get; set; } = new Guid?[3];
    public Guid?[] CreditSubconto { get; set; } = new Guid?[3];
    public decimal Amount { get; set; }
    public string? CurrencyCode { get; set; }
    public decimal CurrencyAmount { get; set; }
    public decimal Quantity { get; set; }
    public string? Content { get; set; }

    public EntryLine Clone()
    {
        var l = (EntryLine)MemberwiseClone();
        l.DebitSubconto = (Guid?[])DebitSubconto.Clone();
        l.CreditSubconto = (Guid?[])CreditSubconto.Clone();
        return l;
    }
}

public sealed class ManualOperation
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.ManualOperation };
    public List<EntryLine> Lines { get; set; } = [];
}
