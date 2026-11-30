using Avalonia;
using CE.Application;
using CE.Desktop.Ui;

namespace CE.Desktop.Views;

/// <summary>Registrul livrărilor sau al procurărilor (TVA), pe cote.</summary>
public sealed class VatRegisterView : ReportViewBase<VatRegisterView.Row>
{
    public sealed record Row(Guid? DocumentId, string No, string Date, string Doc, string? Invoice, string? InvoiceDate, string Partner, string? Fiscal, string? VatCode,
        string B20, string V20, string B8, string V8, string Bo, string Vo, string B0, string Bx, string TotalVat, bool IsTotal);

    private readonly bool _sales;

    public VatRegisterView(Workspace ws, bool sales) : base(ws, null, null)
    {
        _sales = sales;
        Title = (sales ? "Registrul livrărilor (TVA)" : "Registrul procurărilor (TVA)") + $" — {ws.Services.Session.CompanyName}";
        AddGenerateButton();
        Grid.Columns.Add(Col("Nr", nameof(Row.No), 40, true));
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 85));
        Grid.Columns.Add(Col(sales ? "Factura fiscală" : "Factura furnizorului", nameof(Row.Invoice), 120));
        if (!sales) Grid.Columns.Add(Col("Data facturii", nameof(Row.InvoiceDate), 85));
        Grid.Columns.Add(Col(sales ? "Cumpărător" : "Furnizor", nameof(Row.Partner), 0, minWidth: 170));
        Grid.Columns.Add(Col("Cod fiscal", nameof(Row.Fiscal), 115));
        Grid.Columns.Add(Col("Cod TVA", nameof(Row.VatCode), 80));
        Grid.Columns.Add(Col("Baza 20%", nameof(Row.B20), 100, true));
        Grid.Columns.Add(Col("TVA 20%", nameof(Row.V20), 90, true));
        Grid.Columns.Add(Col("Baza 8%", nameof(Row.B8), 90, true));
        Grid.Columns.Add(Col("TVA 8%", nameof(Row.V8), 80, true));
        Grid.Columns.Add(Col("Alte cote", nameof(Row.Bo), 85, true));
        Grid.Columns.Add(Col("TVA alte", nameof(Row.Vo), 80, true));
        Grid.Columns.Add(Col("Cota 0%", nameof(Row.B0), 85, true));
        Grid.Columns.Add(Col("Scutite", nameof(Row.Bx), 85, true));
        Grid.Columns.Add(Col("Total TVA", nameof(Row.TotalVat), 100, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(1350, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var co = Ws.Services.Session.RequireCompany();
        var rows = _sales ? await Ws.Services.Vat.SalesRegisterAsync(co, FromDate, ToDate) : await Ws.Services.Vat.PurchaseRegisterAsync(co, FromDate, ToDate);
        ReportFooter = $"Documente contabilizate: {rows.Count}";
        static string M(decimal v) => Fmt.Money(v);
        var list = rows.Select(r => new Row(r.DocumentId, r.No.ToString(), Fmt.Date(r.Date), r.DocNumber, r.InvoiceNo, r.InvoiceDate is { } d ? Fmt.Date(d) : null,
            r.Partner, r.PartnerFiscalCode, r.PartnerVatCode, M(r.Base20), M(r.Vat20), M(r.Base8), M(r.Vat8), M(r.BaseOther), M(r.VatOther), M(r.Base0),
            M(r.BaseExempt), Fmt.MoneyZero(r.TotalVat), false)).ToList();
        list.Add(new Row(null, "", "", "", "", null, "Total", null, null, Fmt.MoneyZero(rows.Sum(r => r.Base20)), Fmt.MoneyZero(rows.Sum(r => r.Vat20)),
            Fmt.MoneyZero(rows.Sum(r => r.Base8)), Fmt.MoneyZero(rows.Sum(r => r.Vat8)), Fmt.MoneyZero(rows.Sum(r => r.BaseOther)), Fmt.MoneyZero(rows.Sum(r => r.VatOther)),
            Fmt.MoneyZero(rows.Sum(r => r.Base0)), Fmt.MoneyZero(rows.Sum(r => r.BaseExempt)), Fmt.MoneyZero(rows.Sum(r => r.TotalVat)), true));
        return list;
    }

    protected override Task EditAsync(Row r) { if (r.DocumentId is { } id) OpenDocument(id); return Task.CompletedTask; }
}

/// <summary>Calculul TVA pe perioadă (datele pentru declarația TVA) + controlul față de contul 534.4.</summary>
public sealed class VatSummaryView : ReportViewBase<VatSummaryView.Row>
{
    public sealed record Row(string Indicator, string Base, string Vat, bool IsTotal);

    public VatSummaryView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Calculul TVA — {ws.Services.Session.CompanyName}";
        AddGenerateButton();
        Grid.Columns.Add(Col("Indicator", nameof(Row.Indicator), 0, minWidth: 380));
        Grid.Columns.Add(Col("Baza impozabilă", nameof(Row.Base), 150, true));
        Grid.Columns.Add(Col("TVA", nameof(Row.Vat), 150, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(820, 560);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var s = await Ws.Services.Vat.SummaryAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate);
        static string M(decimal v) => Fmt.MoneyZero(v);
        var rows = new List<Row>
        {
            new("Livrări impozabile la cota standard 20%", M(s.SalesBase20), M(s.SalesVat20), false),
            new("Livrări impozabile la cota redusă 8%", M(s.SalesBase8), M(s.SalesVat8), false),
            new("Livrări impozabile la alte cote", M(s.SalesBaseOther), M(s.SalesVatOther), false),
            new("Livrări impozabile la cota 0%", M(s.SalesBase0), "", false),
            new("Livrări scutite de TVA", M(s.SalesBaseExempt), "", false),
            new("TVA calculată pentru livrări", "", M(s.SalesVat), true),
            new("Procurări (conform registrului)", M(s.PurchasesBase), M(s.PurchasesVat), false),
            new(s.IsVatPayer ? "TVA spre deducere" : "TVA spre deducere (neplătitor — nu se deduce)", "", M(s.DeductibleVat), true),
            new(s.VatPayable >= 0 ? "TVA de plată la buget" : "TVA spre deducere în perioadele următoare / de restituit", "", M(Math.Abs(s.VatPayable)), true),
            new($"Control: rulaj credit cont {CE.Infrastructure.Vat.VatReports.VatAccountCode} (TVA calculată)", "", M(s.AccountCredit), false),
            new($"Control: rulaj debit cont {CE.Infrastructure.Vat.VatReports.VatAccountCode} (TVA dedusă)", "", M(s.AccountDebit), false),
            new("Diferențe din alte documente: credit / debit", M(s.OtherCredit), M(s.OtherDebit), false),
        };
        rows.AddRange(s.Notes.Select(n => new Row("⚠ " + n, "", "", false)));
        ReportFooter = "Indicatorii servesc la completarea declarației TVA; verificați corespondența cu rândurile formularului în vigoare.";
        return rows;
    }
}
