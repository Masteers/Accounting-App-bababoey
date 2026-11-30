using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>Jurnalul de operații (1C: Журнал операций / Общий журнал) al firmei curente.</summary>
public sealed class DocumentJournalView : ReportViewBase<DocumentJournalView.Row>
{
    public sealed record Row(DocumentListItem Item, string Status, string Date, string Number, string Type, string Total, string? Comment)
    {
        public Guid Id => Item.Id;
    }

    public DocumentJournalView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Jurnal de operații — {ws.Services.Session.CompanyName}";
        var s = ws.Services.Session;
        var b = new Button { Content = "Afișează", Margin = new Thickness(6, 0), MinWidth = 0 };
        b.Click += async (_, _) => await RunAsync(ReloadAsync);
        Toolbar.Children.Add(b);
        if (s.Can(Permissions.EditDocuments))
        {
            var add = new Button { Content = "➕ Nou ▾", Classes = { "tool" }, Focusable = false };
            var flyout = new MenuFlyout();
            foreach (var t in new[] { DocumentTypes.ManualOperation, DocumentTypes.BankStatement, DocumentTypes.CashReceipt, DocumentTypes.CashPayment, DocumentTypes.PaymentOrder,
                         DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice, DocumentTypes.StockTransfer, DocumentTypes.StockWriteOff, DocumentTypes.InventoryCount,
                         DocumentTypes.AssetCommissioning, DocumentTypes.Depreciation, DocumentTypes.AssetDisposal, DocumentTypes.Payroll, DocumentTypes.PayrollPayment,
                         DocumentTypes.FxRevaluation, DocumentTypes.PeriodClosing, DocumentTypes.ResultTransfer })
            {
                var mi = new MenuItem { Header = DocumentTypes.NameOf(t) };
                var type = t;
                mi.Click += (_, _) => Ws.Host.Open(DocumentForms.New(Ws, type));
                flyout.Items.Add(mi);
            }
            add.Flyout = flyout;
            ToolTip.SetTip(add, "Document nou (Ins = operație manuală)");
            Toolbar.Children.Add(add);
            Toolbar.Children.Add(FormBuilder.ToolButton("✖ Marchează", "Marchează / demarchează pentru ștergere (Del)", () => _ = RunAsync(() => Selected is { } r ? ToggleDeleteAsync(r) : Task.CompletedTask)));
        }
        if (s.Can(Permissions.PostDocuments))
        {
            Toolbar.Children.Add(FormBuilder.ToolButton("✔ Contabilizează", "Contabilizează documentul selectat", () => _ = RunAsync(() => PostAsync(true))));
            Toolbar.Children.Add(FormBuilder.ToolButton("↺ Anulează", "Anulează contabilizarea", () => _ = RunAsync(() => PostAsync(false))));
        }
        if (s.Can(Permissions.EditDocuments))
            Toolbar.Children.Add(FormBuilder.ToolButton("⇄ Storno", "Creează un document storno în data de lucru", () => _ = RunAsync(StornoAsync)));
        Grid.Columns.Add(Col("", nameof(Row.Status), 28));
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 85));
        Grid.Columns.Add(Col("Numărul", nameof(Row.Number), 80));
        Grid.Columns.Add(Col("Tipul documentului", nameof(Row.Type), 150));
        Grid.Columns.Add(Col("Suma", nameof(Row.Total), 120, true));
        Grid.Columns.Add(Col("Comentariu", nameof(Row.Comment), 0, minWidth: 150));
    }

    public override Size DefaultSize => new(900, 500);
    protected override bool CanEdit => Ws.Services.Session.Can(Permissions.EditDocuments);
    protected override Func<Row, object>? KeyOf => r => r.Id;
    protected override string? RowClass(Row r) => r.Item.IsMarkedDeleted ? "deleted" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var docs = await Ws.Services.Documents.ListAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate, null);
        ReportFooter = $"Documente: {docs.Count}   (✔ contabilizat, ✖ marcat pentru ștergere)";
        return docs.Select(d => new Row(d, d.IsMarkedDeleted ? "✖" : d.IsPosted ? "✔" : "", Fmt.Date(d.DocDate), d.Number, d.TypeName,
            Fmt.MoneyZero(d.Total), d.Comment)).ToList();
    }

    protected override Task AddAsync()
    {
        Ws.Host.Open(new ManualOperationView(Ws, ManualOperationView.New(Ws)));
        return Task.CompletedTask;
    }

    protected override Task EditAsync(Row item) => DocumentForms.OpenAsync(Ws, item.Id, item.Item.DocType);

    protected override async Task ToggleDeleteAsync(Row r)
    {
        var q = r.Item.IsMarkedDeleted ? $"Demarcați documentul nr. {r.Number}?"
              : r.Item.IsPosted ? $"Documentul nr. {r.Number} este contabilizat. Marcarea pentru ștergere îi anulează contabilizarea. Continuați?"
              : $"Marcați documentul nr. {r.Number} pentru ștergere?";
        if (!await Dialogs.ConfirmAsync(OwnerWindow, q)) return;
        await Ws.Services.Posting.SetMarkedDeletedAsync(Ws.Services.Session.RequireCompany(), r.Id, !r.Item.IsMarkedDeleted);
        Ws.NotifyDocumentsChanged();
        await ReloadAsync();
    }

    private async Task PostAsync(bool post)
    {
        if (Selected is not { } r) return;
        var co = Ws.Services.Session.RequireCompany();
        if (post) await Ws.Services.Posting.PostAsync(co, r.Id);
        else await Ws.Services.Posting.UnpostAsync(co, r.Id);
        Ws.NotifyDocumentsChanged();
        await ReloadAsync();
    }

    private async Task StornoAsync()
    {
        if (Selected is not { } r) return;
        if (!r.Item.IsPosted) { await Dialogs.InfoAsync(OwnerWindow, "Se poate storna doar un document contabilizat."); return; }
        var op = await Ws.Services.ManualOperations.CreateReversalAsync(Ws.Services.Session.RequireCompany(), r.Id, Ws.Services.Session.WorkingDate);
        Ws.Host.Open(new ManualOperationView(Ws, op));
    }
}

/// <summary>Formularul „Operație manuală”: antet + rânduri Dt/Ct, editorul rândului selectat, contabilizare.</summary>
public sealed class ManualOperationView : MdiView
{
    public sealed record LineRow(int No, string? Dt, string? DtSub, string? Ct, string? CtSub, string Amount, string Qty, string? Cur, string CurAmount, string? Content);

    private readonly Workspace _ws;
    private ManualOperation _op;
    private string _savedSnapshot = "";
    private bool _filling;
    private IReadOnlyList<Account> _accounts = [];

    private readonly TextBox _number = new() { Width = 110, Watermark = "(automat)" };
    private readonly CalendarDatePicker _date = Pickers.DateBox(DateOnly.FromDateTime(DateTime.Today));
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = Avalonia.Media.FontWeight.Bold, Margin = new Thickness(12, 0) };
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, CanUserSortColumns = false, MinHeight = 160 };
    private readonly TextBox _comment = new();
    private readonly TextBlock _total = new() { FontWeight = Avalonia.Media.FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _error = new() { Classes = { "error" }, Margin = new Thickness(6, 0), MaxHeight = 90 };

    private readonly AccountSubcontoPicker _debit, _credit;
    private readonly TextBox _amount = new() { Width = 130, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _qty = new() { Width = 110, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly ComboBox _cur = new() { Width = 80 };
    private readonly TextBox _curAmount = new() { Width = 110, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _content = new();
    private readonly Control _editor;
    private readonly Button _postButton = new() { Content = "Contabilizează" };

    public ManualOperationView(Workspace ws, ManualOperation op)
    {
        _ws = ws;
        _op = op;
        _debit = new AccountSubcontoPicker(ws, "Debit", () => _filling, ApplyEditor, () => OwnerWindow);
        _credit = new AccountSubcontoPicker(ws, "Credit", () => _filling, ApplyEditor, () => OwnerWindow);

        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(4) };
        header.Children.Add(new TextBlock { Text = "Nr.:", VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(_number);
        header.Children.Add(new TextBlock { Text = "din", VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(_date);
        header.Children.Add(_status);

        var lineBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        lineBar.Children.Add(FormBuilder.ToolButton("➕ Rând", "Rând nou (Ins)", AddLine));
        lineBar.Children.Add(FormBuilder.ToolButton("⧉ Copiază rândul", "Copiază rândul selectat (F9)", CopyLine));
        lineBar.Children.Add(FormBuilder.ToolButton("✖ Șterge rândul", "Șterge rândul selectat (Del)", DeleteLine));

        _grid.Columns.Add(Col("Nr", nameof(LineRow.No), 36));
        _grid.Columns.Add(Col("Dt", nameof(LineRow.Dt), 70));
        _grid.Columns.Add(Col("Subconto Dt", nameof(LineRow.DtSub), 150));
        _grid.Columns.Add(Col("Ct", nameof(LineRow.Ct), 70));
        _grid.Columns.Add(Col("Subconto Ct", nameof(LineRow.CtSub), 150));
        _grid.Columns.Add(Col("Suma", nameof(LineRow.Amount), 105, true));
        _grid.Columns.Add(Col("Cant.", nameof(LineRow.Qty), 70, true));
        _grid.Columns.Add(Col("Val.", nameof(LineRow.Cur), 45));
        _grid.Columns.Add(Col("Suma val.", nameof(LineRow.CurAmount), 90, true));
        _grid.Columns.Add(Col("Conținut", nameof(LineRow.Content), 0));
        _grid.SelectionChanged += (_, _) => FillEditor();
        _grid.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Insert) { AddLine(); e.Handled = true; }
            else if (e.Key == Key.Delete) { DeleteLine(); e.Handled = true; }
            else if (e.Key == Key.F9) { CopyLine(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);

        var sides = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Margin = new Thickness(0, 4) };
        sides.Children.Add(_debit.Panel);
        Grid.SetColumn(_credit.Panel, 1);
        sides.Children.Add(_credit.Panel);
        var values = new WrapPanel();
        foreach (var (label, ctl) in new (string, Control)[] { ("Suma:", _amount), ("Cantitatea:", _qty), ("Valuta:", _cur), ("Suma în valută:", _curAmount) })
        {
            values.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) });
            values.Children.Add(ctl);
        }
        var contentRow = new DockPanel { Margin = new Thickness(0, 4) };
        var cl = new TextBlock { Text = "Conținutul înregistrării:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
        DockPanel.SetDock(cl, Dock.Left);
        contentRow.Children.Add(cl);
        contentRow.Children.Add(_content);
        _editor = new Border
        {
            BorderBrush = Avalonia.Media.Brushes.Silver, BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(0, 4),
            Child = new StackPanel { Children = { sides, values, contentRow } },
        };

        foreach (var tb in new[] { _amount, _qty, _curAmount, _content }) tb.TextChanged += (_, _) => ApplyEditor();
        _cur.SelectionChanged += (_, _) => ApplyEditor();
        _cur.ItemsSource = new[] { "", "MDL", "EUR", "USD", "RON", "RUB", "UAH" };

        var footer = new DockPanel { Margin = new Thickness(4) };
        var cmt = new TextBlock { Text = "Comentariu:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(cmt, Dock.Left);
        DockPanel.SetDock(_total, Dock.Right);
        _total.Margin = new Thickness(12, 0, 0, 0);
        footer.Children.Add(cmt);
        footer.Children.Add(_total);
        footer.Children.Add(_comment);

        var s = ws.Services.Session;
        var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = s.Can(Permissions.EditDocuments) && s.Can(Permissions.PostDocuments) };
        var save = new Button { Content = "Salvează", IsEnabled = s.Can(Permissions.EditDocuments) };
        var close = new Button { Content = "Închide" };
        _postButton.IsEnabled = s.Can(Permissions.PostDocuments);
        ToolTip.SetTip(ok, "Salvează, contabilizează și închide");
        ok.Click += async (_, _) => { if (await SaveAsync(post: true)) Close(); };
        save.Click += async (_, _) => await SaveAsync(post: _op.Header.Status == DocumentStatus.Posted);
        _postButton.Click += async (_, _) => await TogglePostAsync();
        close.Click += (_, _) => Close();

        var root = new DockPanel();
        var top = new StackPanel { Children = { header, lineBar } };
        var bottom = new StackPanel { Children = { _editor, footer, _error, FormBuilder.Buttons(ok, save, _postButton, close) } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_grid);
        Content = root;
        UpdateTitle();
    }

    private static DataGridTextColumn Col(string h, string p, double w, bool num = false)
    {
        var c = new DataGridTextColumn
        {
            Header = h, Binding = new Avalonia.Data.Binding(p),
            Width = w <= 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(w),
        };
        if (num) c.CellStyleClasses.Add("num");
        return c;
    }

    public override Size DefaultSize => new(1060, 680);

    public static ManualOperation New(Workspace ws) => new()
    {
        Header = new DocumentHeader { CompanyId = ws.Services.Session.RequireCompany(), DocType = DocumentTypes.ManualOperation, DocDate = ws.Services.Session.WorkingDate },
        Lines = [new EntryLine()],
    };

    public static async Task OpenAsync(Workspace ws, Guid id)
    {
        if (ws.Host.TryActivate("doc:" + id)) return;
        var op = await ws.Services.ManualOperations.GetAsync(ws.Services.Session.RequireCompany(), id);
        ws.Host.Open(new ManualOperationView(ws, op), "doc:" + id);
    }

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        if (_ws.SubcontoKinds.Count == 0) _ws.SubcontoKinds = await _ws.Services.Chart.SubcontoKindsAsync();
        _accounts = (await _ws.AccountsAsync()).Where(a => !a.IsGroup && a.IsActive).ToList();
        _debit.SetAccounts(_accounts);
        _credit.SetAccounts(_accounts);
        foreach (var kind in _accounts.SelectMany(a => a.Subconto.OfType<string>()).Distinct())
            await _ws.AnalyticsAsync(kind);
        FillHeader();
        RefreshGrid(0);
        _savedSnapshot = Snapshot();
    });

    private IEnumerable<string> KindsOf(Guid? accountId) =>
        accountId is { } id && _accounts.FirstOrDefault(a => a.Id == id) is { } a ? a.Subconto.OfType<string>() : [];

    private void UpdateTitle()
    {
        var h = _op.Header;
        Title = h.IsNew ? "Operație manuală (nouă)" : $"Operație manuală nr. {h.Number} din {Fmt.Date(h.DocDate)}";
        _status.Text = h.IsNew ? "" : h.Status == DocumentStatus.Posted ? "✔ Contabilizat" : h.IsMarkedDeleted ? "✖ Marcat pentru ștergere" : "Necontabilizat";
        _postButton.Content = h.Status == DocumentStatus.Posted ? "Anulează contabilizarea" : "Contabilizează";
    }

    private void FillHeader()
    {
        _number.Text = _op.Header.Number;
        _date.SelectedDate = _op.Header.DocDate.ToDateTime(TimeOnly.MinValue);
        _comment.Text = _op.Header.Comment;
        UpdateTitle();
    }

    private void ReadHeader()
    {
        _op.Header.Number = _number.Text?.Trim() ?? "";
        _op.Header.DocDate = _date.Value() ?? _ws.Services.Session.WorkingDate;
        _op.Header.Comment = _comment.Text;
    }

    private string Code(Guid? id) => id is { } x ? _accounts.FirstOrDefault(a => a.Id == x)?.Code ?? "?" : "";

    private string? SubText(Guid? accountId, Guid?[] values)
    {
        var kinds = KindsOf(accountId).ToList();
        var parts = new List<string>();
        for (var i = 0; i < kinds.Count; i++)
            if (values[i] is { } v)
                parts.Add(_ws.CachedAnalytics(kinds[i]).FirstOrDefault(x => x.Id == v)?.Name ?? "?");
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private void RefreshGrid(int select)
    {
        var i = 0;
        _grid.ItemsSource = _op.Lines.Select(l => new LineRow(++i, Code(l.DebitAccountId), SubText(l.DebitAccountId, l.DebitSubconto),
            Code(l.CreditAccountId), SubText(l.CreditAccountId, l.CreditSubconto), Fmt.Money(l.Amount), Fmt.Qty(l.Quantity), l.CurrencyCode,
            Fmt.Money(l.CurrencyAmount), l.Content)).ToList();
        _total.Text = $"Total: {Fmt.MoneyZero(_op.Lines.Sum(l => l.Amount))}";
        _grid.SelectedIndex = _op.Lines.Count == 0 ? -1 : Math.Clamp(select, 0, _op.Lines.Count - 1);
        _editor.IsEnabled = _op.Lines.Count > 0;
    }

    private EntryLine? Current => _grid.SelectedIndex >= 0 && _grid.SelectedIndex < _op.Lines.Count ? _op.Lines[_grid.SelectedIndex] : null;

    private async void FillEditor()
    {
        if (Current is not { } l) return;
        _filling = true;
        try
        {
            await _debit.FillAsync(l.DebitAccountId, l.DebitSubconto);
            await _credit.FillAsync(l.CreditAccountId, l.CreditSubconto);
            _amount.Text = l.Amount == 0 ? "" : Fmt.MoneyZero(l.Amount);
            _qty.Text = Fmt.Qty(l.Quantity);
            _cur.SelectedItem = l.CurrencyCode ?? "";
            _curAmount.Text = Fmt.Money(l.CurrencyAmount);
            _content.Text = l.Content;
        }
        finally { _filling = false; }
    }

    /// <summary>Copiază valorile din editor în rândul curent și actualizează tabelul.</summary>
    private void ApplyEditor()
    {
        if (_filling || Current is not { } l) return;
        var idx = _grid.SelectedIndex;
        l.DebitAccountId = _debit.Account?.Id;
        l.CreditAccountId = _credit.Account?.Id;
        l.DebitSubconto = _debit.Values;
        l.CreditSubconto = _credit.Values;
        _error.Text = "";
        l.Amount = Fmt.Parse(_amount.Text) ?? l.Amount;
        l.Quantity = Fmt.Parse(_qty.Text) ?? l.Quantity;
        l.CurrencyAmount = Fmt.Parse(_curAmount.Text) ?? l.CurrencyAmount;
        if (Fmt.Parse(_amount.Text) is null || Fmt.Parse(_qty.Text) is null || Fmt.Parse(_curAmount.Text) is null) _error.Text = "Număr incorect.";
        l.CurrencyCode = string.IsNullOrEmpty(_cur.SelectedItem as string) ? null : (string)_cur.SelectedItem!;
        l.Content = string.IsNullOrWhiteSpace(_content.Text) ? null : _content.Text;
        _filling = true;
        try { RefreshGrid(idx); } finally { _filling = false; }
    }

    private void AddLine()
    {
        // ca în 1C: rândul nou preia conținutul rândului anterior
        _op.Lines.Add(new EntryLine { Content = _op.Lines.LastOrDefault()?.Content });
        RefreshGrid(_op.Lines.Count - 1);
        _debit.FocusAccount();
    }

    private void CopyLine()
    {
        if (Current is not { } l) return;
        _op.Lines.Insert(_grid.SelectedIndex + 1, l.Clone());
        RefreshGrid(_grid.SelectedIndex + 1);
    }

    private void DeleteLine()
    {
        if (Current is null) return;
        var i = _grid.SelectedIndex;
        _op.Lines.RemoveAt(i);
        RefreshGrid(i);
        if (_op.Lines.Count > 0) FillEditor();
    }

    private string Snapshot()
    {
        ReadHeader();
        return JsonSerializer.Serialize(new { _op.Header.Number, _op.Header.DocDate, _op.Header.Comment, _op.Lines });
    }

    private async Task<bool> SaveAsync(bool post)
    {
        _error.Text = "";
        ReadHeader();
        var wasNew = _op.Header.IsNew;
        try
        {
            var svc = _ws.Services.ManualOperations;
            _op = post ? await svc.SaveAndPostAsync(_op) : await svc.SaveAsync(_op);
            if (_op.Lines.Count == 0) _op.Lines.Add(new EntryLine());
            FillHeader();
            RefreshGrid(_grid.SelectedIndex);
            _savedSnapshot = Snapshot();
            _ws.NotifyDocumentsChanged();
            _ = wasNew;
            return true;
        }
        catch (ValidationException ex) { _error.Text = string.Join("\n", ex.Errors); return false; }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); return false; }
    }

    private async Task TogglePostAsync()
    {
        if (_op.Header.Status == DocumentStatus.Posted)
        {
            try
            {
                await _ws.Services.Posting.UnpostAsync(_op.Header.CompanyId, _op.Header.Id);
                _op = await _ws.Services.ManualOperations.GetAsync(_op.Header.CompanyId, _op.Header.Id);
                FillHeader();
                _savedSnapshot = Snapshot();
                _ws.NotifyDocumentsChanged();
            }
            catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
        }
        else await SaveAsync(post: true);
    }

    public override async Task<bool> CanCloseAsync()
    {
        if (Snapshot() == _savedSnapshot) return true;
        return await Dialogs.YesNoCancelAsync(OwnerWindow, "Documentul a fost modificat. Salvați modificările?") switch
        {
            DialogResult.Yes => await SaveAsync(post: _op.Header.Status == DocumentStatus.Posted),
            DialogResult.No => true,
            _ => false,
        };
    }

    private async Task RunAsync(Func<Task> a)
    {
        try { await a(); } catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }
}
