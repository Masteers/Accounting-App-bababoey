using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Common;

namespace CE.Desktop.Views;

/// <summary>Planul de conturi al firmei curente (1C: План счетов).</summary>
public sealed class ChartView : ListViewBase<ChartView.Row>
{
    public sealed record Row(Account Account, string Code, string Name, string Kind, string Cur, string Qty, string Off, string Subconto)
    {
        public Guid Id => Account.Id;
    }

    private readonly Workspace _ws;
    private readonly TextBox _search = new() { Watermark = "Caută cod sau denumire…", Width = 220 };

    public ChartView(Workspace ws)
    {
        _ws = ws;
        Title = $"Plan de conturi — {ws.Services.Session.CompanyName}";
        AddStandardButtons(CanEdit);
        Toolbar.Children.RemoveAt(CanEdit ? 2 : 0);   // conturile nu se marchează pentru ștergere (se dezactivează)
        Toolbar.Children.Add(FormBuilder.ToolButton("📄 Fișa contului", "Fișa contului selectat", () => OpenReport(a => new AccountCardView(_ws, a))));
        Toolbar.Children.Add(FormBuilder.ToolButton("📊 Analiza", "Analiza contului selectat", () => OpenReport(a => new AccountAnalysisView(_ws, a))));
        Toolbar.Children.Add(_search);
        _search.TextChanged += async (_, _) => await RunAsync(ReloadAsync);

        Grid.Columns.Add(Col("Cod", nameof(Row.Code), 90));
        Grid.Columns.Add(Col("Denumire", nameof(Row.Name), 0, minWidth: 200));
        Grid.Columns.Add(Col("Tip", nameof(Row.Kind), 40));
        Grid.Columns.Add(Col("Val.", nameof(Row.Cur), 40));
        Grid.Columns.Add(Col("Cant.", nameof(Row.Qty), 44));
        Grid.Columns.Add(Col("Extrabil.", nameof(Row.Off), 64));
        Grid.Columns.Add(Col("Subconto", nameof(Row.Subconto), 260));
        ws.ChartChanged += async (_, _) => await RunAsync(ReloadAsync);
    }

    public override Size DefaultSize => new(980, 560);
    protected override bool CanEdit => _ws.Services.Session.Can(Permissions.EditChart);
    protected override Func<Row, object>? KeyOf => r => r.Id;
    protected override string? RowClass(Row r) => r.Account.IsGroup ? "group" : r.Account.IsActive ? null : "deleted";

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        if (_ws.SubcontoKinds.Count == 0) _ws.SubcontoKinds = await _ws.Services.Chart.SubcontoKindsAsync();
        var accounts = await _ws.AccountsAsync();
        if (accounts.Count == 0 && CanEdit &&
            await Dialogs.ConfirmAsync(OwnerWindow, "Firma nu are plan de conturi. Încărcați Planul general de conturi al RM?"))
        {
            await _ws.Services.Chart.EnsureChartAsync(_ws.Services.Session.RequireCompany());
            _ws.NotifyChartChanged();
            accounts = await _ws.AccountsAsync();
        }
        var q = _search.Text?.Trim();
        return accounts
            .Where(a => string.IsNullOrEmpty(q) || a.Code.StartsWith(q, StringComparison.OrdinalIgnoreCase) || a.NameRo.Contains(q, StringComparison.OrdinalIgnoreCase))
            .Select(a => new Row(a, a.Code, new string(' ', (a.Level - 1) * 3) + a.NameRo, a.Kind.ToString(),
                a.IsCurrency ? "✓" : "", a.IsQuantity ? "✓" : "", a.IsOffBalance ? "✓" : "",
                string.Join(", ", a.Subconto.OfType<string>().Select(_ws.KindName)))).ToList();
    }

    protected override Task AddAsync()
    {
        var parent = Selected?.Account;
        var a = new Account
        {
            CompanyId = _ws.Services.Session.RequireCompany(),
            Code = parent is null ? "" : parent.Code + ".",
            Kind = parent?.Kind ?? AccountKind.A,
            IsCurrency = parent?.IsCurrency ?? false, IsQuantity = parent?.IsQuantity ?? false, IsOffBalance = parent?.IsOffBalance ?? false,
            Subconto = parent is null ? new string?[3] : (string?[])parent.Subconto.Clone(),
        };
        _ws.Host.Open(new AccountFormView(_ws, a));
        return Task.CompletedTask;
    }

    protected override Task EditAsync(Row item)
    {
        if (!_ws.Host.TryActivate("account:" + item.Id))
            _ws.Host.Open(new AccountFormView(_ws, item.Account.Clone()), "account:" + item.Id);
        return Task.CompletedTask;
    }

    private void OpenReport(Func<Account, MdiView> make)
    {
        if (Selected is { } s) _ws.Host.Open(make(s.Account));
    }
}

public sealed class AccountFormView : MdiView
{
    private readonly Workspace _ws;
    private Account _a;
    private readonly TextBox _code = FormBuilder.Text(40);
    private readonly TextBox _name = FormBuilder.Text(300);
    private readonly TextBox _nameRu = FormBuilder.Text(300);
    private readonly ComboBox _kind = new() { ItemsSource = new[] { "A — activ", "P — pasiv", "AP — activ-pasiv" }, Width = 180 };
    private readonly CheckBox _cur = new() { Content = "Evidență valutară" };
    private readonly CheckBox _qty = new() { Content = "Evidență cantitativă" };
    private readonly CheckBox _off = new() { Content = "Extrabilanțier (înregistrare cu o singură parte)" };
    private readonly CheckBox _group = new() { Content = "Cont-grup (nu primește înregistrări)" };
    private readonly CheckBox _active = new() { Content = "Activ" };
    private readonly ComboBox[] _sc = [new() { Width = 300 }, new() { Width = 300 }, new() { Width = 300 }];
    private readonly TextBlock _error = new() { Classes = { "error" }, Margin = new Thickness(6, 0) };
    private readonly TextBlock _note = new() { Foreground = Avalonia.Media.Brushes.DimGray, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    public AccountFormView(Workspace ws, Account a)
    {
        _ws = ws;
        _a = a;
        var kinds = new List<object> { "(fără)" };
        kinds.AddRange(ws.SubcontoKinds);
        foreach (var cb in _sc)
        {
            cb.ItemsSource = kinds;
            cb.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<object>((o, _) =>
                new TextBlock { Text = o is SubcontoKind k ? $"{k.NameRo}  [{k.Name1C}]" : "(fără)" });
        }
        var form = new FormBuilder()
            .Row("Cod:", _code).Row("Denumire:", _name).Row("Denumire (rusă):", _nameRu).Row("Tip:", _kind)
            .Row("", _cur).Row("", _qty).Row("", _off).Row("", _group).Row("", _active)
            .Section("Analitică (subconto)")
            .Row("Subconto 1:", _sc[0]).Row("Subconto 2:", _sc[1]).Row("Subconto 3:", _sc[2])
            .Row("", _note)
            .Build();
        var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = ws.Services.Session.Can(Permissions.EditChart) };
        var close = new Button { Content = "Închide" };
        ok.Click += async (_, _) => { if (await SaveAsync()) Close(); };
        close.Click += (_, _) => Close();
        var dock = new DockPanel();
        var bottom = new StackPanel { Children = { _error, FormBuilder.Buttons(ok, close) } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { Content = form });
        Content = dock;
        Fill();
    }

    public override Size DefaultSize => new(560, 520);

    private void Fill()
    {
        Title = _a.IsNew ? "Cont nou" : $"Cont {_a.Code}";
        _code.Text = _a.Code; _code.IsReadOnly = !_a.IsNew;
        _name.Text = _a.NameRo; _nameRu.Text = _a.NameRu;
        _kind.SelectedIndex = (int)_a.Kind;
        _cur.IsChecked = _a.IsCurrency; _qty.IsChecked = _a.IsQuantity; _off.IsChecked = _a.IsOffBalance;
        _group.IsChecked = _a.IsGroup; _active.IsChecked = _a.IsActive;
        for (var i = 0; i < 3; i++)
            _sc[i].SelectedItem = _a.Subconto[i] is { } k ? _ws.SubcontoKinds.FirstOrDefault(x => x.Code == k) : _sc[i].ItemsSource!.Cast<object>().First();
        _note.Text = _a.IsNew
            ? "Subcontul nou se creează sub contul indicat de partea de cod dinaintea ultimului punct (ex. 241.1.1 sub 241.1)."
            : "Dacă există înregistrări pe cont, se pot modifica doar denumirile și starea „Activ”.";
    }

    private async Task<bool> SaveAsync()
    {
        _error.Text = "";
        var a = _a.Clone();
        a.Code = _code.Text ?? ""; a.NameRo = _name.Text ?? ""; a.NameRu = string.IsNullOrWhiteSpace(_nameRu.Text) ? null : _nameRu.Text.Trim();
        a.Kind = (AccountKind)Math.Max(0, _kind.SelectedIndex);
        a.IsCurrency = _cur.IsChecked == true; a.IsQuantity = _qty.IsChecked == true; a.IsOffBalance = _off.IsChecked == true;
        a.IsGroup = _group.IsChecked == true; a.IsActive = _active.IsChecked == true;
        a.Subconto = _sc.Select(cb => (cb.SelectedItem as SubcontoKind)?.Code).ToArray();
        try
        {
            _a = await _ws.Services.Chart.SaveAsync(a);
            _ws.NotifyChartChanged();
            Fill();
            return true;
        }
        catch (ValidationException ex) { _error.Text = string.Join("\n", ex.Errors); return false; }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); return false; }
    }
}

/// <summary>Obiecte analitice (valori subconto) pe tipuri — nomenclator universal al Etapei 2.</summary>
public sealed class AnalyticView : ListViewBase<AnalyticItem>
{
    private readonly Workspace _ws;
    private readonly ComboBox _kind = new() { Width = 280 };
    private readonly CheckBox _showDeleted = new() { Content = "Afișează marcate", Margin = new Thickness(8, 0) };

    public AnalyticView(Workspace ws, string? kind = null)
    {
        _ws = ws;
        Title = $"Obiecte analitice (subconto) — {ws.Services.Session.CompanyName}";
        _kind.ItemsSource = ws.SubcontoKinds;
        _kind.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SubcontoKind>((k, _) => new TextBlock { Text = k?.NameRo });
        _kind.SelectedItem = ws.SubcontoKinds.FirstOrDefault(k => k.Code == kind) ?? ws.SubcontoKinds.FirstOrDefault();
        _kind.SelectionChanged += async (_, _) => await RunAsync(ReloadAsync);
        _showDeleted.IsCheckedChanged += async (_, _) => await RunAsync(ReloadAsync);
        Toolbar.Children.Add(new TextBlock { Text = "Tip:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        Toolbar.Children.Add(_kind);
        AddStandardButtons(CanEdit);
        Toolbar.Children.Add(_showDeleted);
        Grid.Columns.Add(Col("Cod", nameof(AnalyticItem.Code), 90));
        Grid.Columns.Add(Col("Denumire", nameof(AnalyticItem.Name), 0, minWidth: 200));
        ws.AnalyticsChanged += async (_, _) => await RunAsync(ReloadAsync);
    }

    public override Size DefaultSize => new(620, 440);
    protected override bool CanEdit => _ws.Services.Session.Can(Permissions.EditAnalytics);
    protected override Func<AnalyticItem, object>? KeyOf => x => x.Id;
    protected override string? RowClass(AnalyticItem x) => x.IsMarkedDeleted ? "deleted" : null;
    private string? Kind => (_kind.SelectedItem as SubcontoKind)?.Code;

    protected override async Task<IReadOnlyList<AnalyticItem>> LoadAsync() =>
        Kind is { } k ? await _ws.Services.Analytics.ListAsync(_ws.Services.Session.RequireCompany(), k, _showDeleted.IsChecked == true) : [];

    protected override async Task AddAsync()
    {
        if (Kind is not { } k) return;
        var name = await Dialogs.PromptAsync(OwnerWindow, "Obiect analitic nou", $"Denumire ({_ws.KindName(k)}):");
        if (name is null) return;
        await _ws.Services.Analytics.SaveAsync(_ws.Services.Session.RequireCompany(), new AnalyticItem { KindCode = k, Name = name });
        _ws.NotifyAnalyticsChanged(k);
    }

    protected override async Task EditAsync(AnalyticItem item)
    {
        if (!CanEdit) return;
        var name = await Dialogs.PromptAsync(OwnerWindow, $"Obiect analitic {item.Code}", "Denumire:", item.Name);
        if (name is null || name == item.Name) return;
        await _ws.Services.Analytics.SaveAsync(_ws.Services.Session.RequireCompany(),
            new AnalyticItem { Id = item.Id, KindCode = item.KindCode, Code = item.Code, Name = name, RowVersion = item.RowVersion });
        _ws.NotifyAnalyticsChanged(item.KindCode);
    }

    protected override async Task ToggleDeleteAsync(AnalyticItem item)
    {
        if (!await Dialogs.ConfirmAsync(OwnerWindow, item.IsMarkedDeleted ? $"Demarcați „{item.Name}”?" : $"Marcați „{item.Name}” pentru ștergere?")) return;
        await _ws.Services.Analytics.SetMarkedDeletedAsync(_ws.Services.Session.RequireCompany(), item.Id, !item.IsMarkedDeleted);
        _ws.NotifyAnalyticsChanged(item.KindCode);
    }
}
