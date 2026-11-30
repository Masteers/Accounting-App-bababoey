using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>Punerea în funcțiune / calculul amortizării / ieșirea mijloacelor fixe.</summary>
public sealed class AssetDocView : DocFormBase
{
    public sealed record LineRow(int No, string Asset, string? AssetAcc, string? Dep, string? Exp, string? Source, string Amount);

    private AssetDocument _doc;
    private readonly string _type;
    private IReadOnlyList<Account> _all = [];
    private Dictionary<Guid, CatalogItem> _assets = [];
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, CanUserSortColumns = false, MinHeight = 140 };
    private ComboBox _asset = new(), _assetAcc = new(), _dep = new(), _exp = new(), _source = new(), _sourceSc = new();
    private readonly TextBox _amount = new() { Width = 130, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly WrapPanel _editor = new();
    private readonly TextBlock _total = new() { FontWeight = Avalonia.Media.FontWeight.Bold, Margin = new Thickness(6, 2) };

    private bool Is(string t) => _type == t;

    public AssetDocView(Workspace ws, AssetDocument doc) : base(ws, doc.Header.DocDate, postable: true, printable: false)
    {
        _doc = doc;
        _type = doc.Header.DocType;
        var cols = new List<(string, string, double, bool)> { ("Nr", "No", 36, true), ("Mijloc fix", "Asset", 0, false) };
        if (!Is(DocumentTypes.Depreciation)) cols.Add(("Cont MF", "AssetAcc", 70, false));
        if (!Is(DocumentTypes.AssetCommissioning)) { cols.Add(("Cont amortizare", "Dep", 95, false)); cols.Add(("Cont cheltuieli", "Exp", 95, false)); }
        if (Is(DocumentTypes.AssetCommissioning)) cols.Add(("Proveniență", "Source", 90, false));
        if (!Is(DocumentTypes.AssetDisposal)) cols.Add(("Suma", "Amount", 120, true));
        foreach (var (h, p, w, num) in cols)
        {
            var c = new DataGridTextColumn { Header = h, Binding = new Avalonia.Data.Binding(p), Width = w == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(w) };
            if (num) c.CellStyleClasses.Add("num");
            _grid.Columns.Add(c);
        }
        _grid.SelectionChanged += (_, _) => FillEditor();
        _grid.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Insert) { AddLine(); e.Handled = true; }
            else if (e.Key == Key.Delete) { DeleteLine(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        bar.Children.Add(FormBuilder.ToolButton("➕ Rând", "Rând nou (Ins)", AddLine));
        bar.Children.Add(FormBuilder.ToolButton("✖ Șterge rândul", "Șterge rândul (Del)", DeleteLine));
        if (Is(DocumentTypes.Depreciation))
            bar.Children.Add(FormBuilder.ToolButton("⚙ Calculează", "Calculează amortizarea lunii pentru toate mijloacele fixe în exploatare", () => _ = GuardAsync(CalculateAsync)));
        _amount.TextChanged += (_, _) => Apply();
        var body = new DockPanel();
        var bottom = new StackPanel
        {
            Children =
            {
                new Border { BorderBrush = Avalonia.Media.Brushes.Silver, BorderThickness = new Thickness(1), Padding = new Thickness(4), Child = _editor },
                _total,
                new TextBlock
                {
                    Margin = new Thickness(6, 0), Foreground = Avalonia.Media.Brushes.DimGray, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Text = Is(DocumentTypes.AssetDisposal) ? "La contabilizare: amortizarea cumulată se decontează (Dt amortizare / Ct MF), valoarea rămasă trece pe cheltuieli (Dt cheltuieli / Ct MF)."
                         : Is(DocumentTypes.Depreciation) ? "Amortizarea liniară după fișa mijlocului fix (rată anuală sau durată); valoarea de intrare și amortizarea cumulată se iau din conturile 123 / 124."
                         : "Valoarea de intrare: Dt contul mijlocului fix / Ct contul de proveniență (121.x, 521.x …).",
                },
            },
        };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        body.Children.Add(bar);
        body.Children.Add(bottom);
        body.Children.Add(_grid);
        Compose(body);
    }

    public override Size DefaultSize => new(1050, 600);
    protected override DocumentHeader Header => _doc.Header;
    protected override string TypeTitle => DocumentTypes.NameOf(_type);
    private Guid? Acc(string code) => _all.FirstOrDefault(a => a.Code == code)?.Id;

    public override void OnOpened() => _ = GuardAsync(async () =>
    {
        _all = await Ws.AccountsAsync();
        _assets = (await Ws.Services.Catalogs.ListAsync(Header.CompanyId, "fixed_asset", false)).ToDictionary(a => a.Base.Id);
        var choices = new List<AnalyticChoice> { new(null) };
        choices.AddRange(_assets.Values.OrderBy(a => a.Base.Name).Select(a => new AnalyticChoice(a.Base)));
        _asset = new ComboBox { ItemsSource = choices, Width = 300, IsTextSearchEnabled = true };
        _asset.SelectionChanged += (_, _) => { if (!Filling) OnAssetChosen(); };
        _assetAcc = Pickers.AccountBox(AccountFilters.Leaves(_all, "123"), true, 220);
        _dep = Pickers.AccountBox(AccountFilters.Leaves(_all, "124"), true, 220);
        _exp = Pickers.AccountBox(AccountFilters.Leaves(_all, "711", "712", "713", "714", "721", "811", "821"), true, 240);
        _source = Pickers.AccountBox(AccountFilters.Postable(_all), true, 240);
        _sourceSc = AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("counterparty"), 240);
        foreach (var cb in new[] { _assetAcc, _dep, _exp, _source, _sourceSc }) cb.SelectionChanged += (_, _) => Apply();
        void Add(string label, Control c) { _editor.Children.Add(L(label)); _editor.Children.Add(c); }
        Add("Mijloc fix:", _asset);
        if (!Is(DocumentTypes.Depreciation)) Add("Cont MF:", _assetAcc);
        if (!Is(DocumentTypes.AssetCommissioning)) { Add("Cont amortizare:", _dep); Add("Cont cheltuieli:", _exp); }
        if (Is(DocumentTypes.AssetCommissioning)) { Add("Proveniență:", _source); Add("Partener:", _sourceSc); }
        if (!Is(DocumentTypes.AssetDisposal)) Add(Is(DocumentTypes.AssetCommissioning) ? "Valoarea de intrare:" : "Suma:", _amount);
        if (Header.IsNew && _doc.Lines.Count == 0 && !Is(DocumentTypes.Depreciation)) _doc.Lines.Add(new AssetLine());
        Fill();
        MarkSaved();
    });

    private void OnAssetChosen()
    {
        if (Current is not { } l || _asset.SelectedItem is not AnalyticChoice { Item: { } it }) { Apply(); return; }
        var a = _assets.GetValueOrDefault(it.Id);
        l.AssetId = it.Id;
        l.DepreciationAccountId ??= a?["depreciation_account_id"] as Guid?;
        l.ExpenseAccountId ??= Is(DocumentTypes.AssetDisposal) ? Acc("721.2") : a?["expense_account_id"] as Guid?;
        l.AssetAccountId ??= Acc("123.3");
        if (Is(DocumentTypes.AssetCommissioning)) l.SourceAccountId ??= Acc("521.1");
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
        FillEditor();
    }

    private async Task CalculateAsync()
    {
        ReadHeader();
        var lines = await Ws.Services.Assets.CalculateDepreciationAsync(Header.CompanyId, Header.DocDate);
        _doc.Lines = lines.ToList();
        if (lines.Count == 0) await Dialogs.InfoAsync(OwnerWindow, $"Nu există mijloace fixe de amortizat în luna {Header.DocDate:MM.yyyy} (sau luna este deja amortizată).");
        Filling = true;
        try { Refresh(0); } finally { Filling = false; }
        FillEditor();
    }

    private void Fill()
    {
        Filling = true;
        try { FillHeader(); Refresh(0); } finally { Filling = false; }
        FillEditor();
    }

    private string Code(Guid? id) => id is { } x ? _all.FirstOrDefault(a => a.Id == x)?.Code ?? "?" : "";

    private void Refresh(int select)
    {
        var n = 0;
        _grid.ItemsSource = _doc.Lines.Select(l => new LineRow(++n, l.AssetId is { } a && _assets.TryGetValue(a, out var x) ? x.Base.Name : "",
            Code(l.AssetAccountId), Code(l.DepreciationAccountId), Code(l.ExpenseAccountId), Code(l.SourceAccountId), Fmt.Money(l.Amount))).ToList();
        _grid.SelectedIndex = _doc.Lines.Count == 0 ? -1 : Math.Clamp(select, 0, _doc.Lines.Count - 1);
        _editor.IsEnabled = _doc.Lines.Count > 0;
        _total.Text = Is(DocumentTypes.AssetDisposal) ? $"Mijloace fixe: {_doc.Lines.Count}" : $"Total: {Fmt.MoneyZero(_doc.Total)}";
    }

    private AssetLine? Current => _grid.SelectedIndex >= 0 && _grid.SelectedIndex < _doc.Lines.Count ? _doc.Lines[_grid.SelectedIndex] : null;

    private void FillEditor()
    {
        if (Current is not { } l) return;
        var was = Filling;
        Filling = true;
        try
        {
            _asset.SelectAnalytic(l.AssetId);
            _assetAcc.SelectAccount(l.AssetAccountId);
            _dep.SelectAccount(l.DepreciationAccountId);
            _exp.SelectAccount(l.ExpenseAccountId);
            _source.SelectAccount(l.SourceAccountId);
            _sourceSc.SelectAnalytic(l.SourceSc1);
            _amount.Text = l.Amount == 0 ? "" : Fmt.MoneyZero(l.Amount);
        }
        finally { Filling = was; }
    }

    private void Apply()
    {
        if (Filling) return;
        if (Current is { } l)
        {
            l.AssetId = _asset.AnalyticId();
            l.AssetAccountId = _assetAcc.SelectedAccount()?.Id;
            l.DepreciationAccountId = _dep.SelectedAccount()?.Id;
            l.ExpenseAccountId = _exp.SelectedAccount()?.Id;
            l.SourceAccountId = _source.SelectedAccount()?.Id;
            l.SourceSc1 = _sourceSc.AnalyticId();
            var v = Fmt.Parse(_amount.Text);
            Error.Text = v is null ? "Sumă incorectă." : "";
            l.Amount = v ?? 0;
        }
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
    }

    private void AddLine()
    {
        _doc.Lines.Add(new AssetLine());
        Refresh(_doc.Lines.Count - 1);
        FillEditor();
    }

    private void DeleteLine()
    {
        if (Current is null) return;
        var i = _grid.SelectedIndex;
        _doc.Lines.RemoveAt(i);
        Refresh(i);
        FillEditor();
    }

    protected override string Snapshot() => JsonSerializer.Serialize(new { n = NumberBox.Text, d = DateBox.SelectedDate, _doc.Lines });

    protected override async Task SaveCoreAsync(bool post)
    {
        _doc = await Ws.Services.Assets.SaveAsync(_doc, post);
        Fill();
    }

    protected override async Task ReloadCoreAsync()
    {
        _doc = await Ws.Services.Assets.GetAsync(Header.CompanyId, Header.Id);
        Fill();
    }
}

public sealed class AssetRegisterView : ReportViewBase<AssetRegisterView.Row>
{
    public sealed record Row(Guid? AssetId, string Code, string Name, string? Inventory, string? Account, string? Date, string Cost, string Accumulated,
        string Book, string Monthly, string Status, bool IsTotal);

    public AssetRegisterView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Registrul mijloacelor fixe — {ws.Services.Session.CompanyName}";
        From.IsVisible = false;
        Toolbar.Children[0] = Label("La data:");
        Toolbar.Children.Remove(Toolbar.Children[2]);
        AddGenerateButton();
        Grid.Columns.Add(Col("Cod", nameof(Row.Code), 70));
        Grid.Columns.Add(Col("Mijloc fix", nameof(Row.Name), 0, minWidth: 200));
        Grid.Columns.Add(Col("Nr. inventar", nameof(Row.Inventory), 95));
        Grid.Columns.Add(Col("Cont", nameof(Row.Account), 65));
        Grid.Columns.Add(Col("În funcțiune din", nameof(Row.Date), 100));
        Grid.Columns.Add(Col("Valoarea de intrare", nameof(Row.Cost), 120, true));
        Grid.Columns.Add(Col("Amortizare cumulată", nameof(Row.Accumulated), 125, true));
        Grid.Columns.Add(Col("Valoarea contabilă", nameof(Row.Book), 120, true));
        Grid.Columns.Add(Col("Amortizarea lunii", nameof(Row.Monthly), 115, true));
        Grid.Columns.Add(Col("Starea", nameof(Row.Status), 170));
    }

    public override Size DefaultSize => new(1250, 500);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var rows = await Ws.Services.Assets.RegisterAsync(Ws.Services.Session.RequireCompany(), ToDate);
        ReportFooter = $"Mijloace fixe: {rows.Count}. „Amortizarea lunii” = suma care s-ar calcula pentru luna datei (0 dacă e deja calculată).";
        var list = rows.Select(r => new Row(r.AssetId, r.Code, r.Name, r.InventoryNo, r.Account, r.CommissioningDate is { } d ? Fmt.Date(d) : null,
            Fmt.MoneyZero(r.Cost), Fmt.MoneyZero(r.Accumulated), Fmt.MoneyZero(r.BookValue), Fmt.Money(r.MonthlyAmount), r.Status, false)).ToList();
        list.Add(new Row(null, "", "Total", null, null, null, Fmt.MoneyZero(rows.Sum(r => r.Cost)), Fmt.MoneyZero(rows.Sum(r => r.Accumulated)),
            Fmt.MoneyZero(rows.Sum(r => r.BookValue)), Fmt.MoneyZero(rows.Sum(r => r.MonthlyAmount)), "", true));
        return list;
    }

    protected override async Task EditAsync(Row r)
    {
        if (r.AssetId is not { } id) return;
        var item = await Ws.Services.Catalogs.GetAsync(Ws.Services.Session.RequireCompany(), "fixed_asset", id);
        Ws.Host.Open(new CatalogFormView(Ws, CatalogRegistry.Get("fixed_asset"), item), "catalog:" + id);
    }
}
