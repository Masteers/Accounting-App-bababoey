using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Services;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Documents;
using CE.Platform.Periods;

namespace CE.Desktop.Views;

/// <summary>Fereastra principală: meniu, bară de instrumente, zonă MDI, bară de stare — structura clasică 1C 7.7.</summary>
public sealed class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly Workspace _ws;
    private readonly MdiHost _host = new();
    private readonly MenuItem _windowsMenu = new() { Header = "_Ferestre" };
    private readonly ComboBox _companyBox = new() { Width = 260, PlaceholderText = "(selectați firma)" };
    private readonly CalendarDatePicker _workingDate = new() { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", Width = 170 };
    private readonly TextBlock _statusUser = new(), _statusCompany = new(), _statusDate = new(), _statusPeriod = new(), _statusDb = new();
    private bool _syncing;

    public MainWindow(AppServices services)
    {
        _services = services;
        _ws = new Workspace(services, _host);
        Title = "Contabilitate Enterprise";
        Width = 1200; Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new DockPanel();
        var menu = BuildMenu();
        var toolbar = BuildToolbar();
        var status = BuildStatusBar();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(menu);
        root.Children.Add(toolbar);
        root.Children.Add(status);
        root.Children.Add(_host);
        Content = root;

        _host.Changed += (_, _) => RebuildWindowsMenu();
        services.Session.Changed += async (_, _) => await OnSessionChangedAsync();
        _ws.CompaniesChanged += async (_, _) => await LoadCompaniesAsync();
        _ws.DocumentsChanged += async (_, _) => await OnSessionChangedAsync();
        _companyBox.SelectionChanged += (_, _) =>
        {
            if (_syncing || _companyBox.SelectedItem is not CompanyListItem c) return;
            services.Session.SelectCompany(c.Id, c.Name);
        };
        _workingDate.SelectedDateChanged += (_, _) =>
        {
            if (_syncing || _workingDate.SelectedDate is not { } d) return;
            services.Session.SetWorkingDate(DateOnly.FromDateTime(d));
        };
        KeyDown += OnKeyDown;
        Opened += async (_, _) =>
        {
            await LoadCompaniesAsync();
            await OnSessionChangedAsync();
            try { _ws.SubcontoKinds = await services.Chart.SubcontoKindsAsync(); } catch { /* se reîncearcă la deschiderea formularelor */ }
        };
        Closing += OnClosing;
    }

    public MdiHost Host => _host;
    public Workspace Workspace => _ws;

    // ------------------------------------------------------------------ meniu
    private Menu BuildMenu()
    {
        var s = _services.Session;
        var menu = new Menu { Background = new SolidColorBrush(Color.Parse("#ECE9D8")) };
        menu.Items.Add(Item("_Fișier",
            Item("Selectare firmă...", () => OpenCompanies()),
            Item("_Conexiune la baza de date...", () => _ = ConnectionAsync()),
            new Separator(),
            Item("_Ieșire", Close, "Alt+F4")));
        var reports = s.Can(Permissions.ViewReports);
        menu.Items.Add(Item("_Operațiuni",
            Item("_Plan de conturi", () => WithCompany(() => _host.Open(new ChartView(_ws), "chart:" + s.CompanyId))),
            new Separator(),
            Item("Operație _manuală nouă", () => WithCompany(() => _host.Open(new ManualOperationView(_ws, ManualOperationView.New(_ws)))), "Ctrl+N",
                s.Can(Permissions.EditDocuments)),
            Item("_Jurnal de operații", () => WithCompany(() => _host.Open(new DocumentJournalView(_ws), "journal:" + s.CompanyId)), "Ctrl+J")));
        var edit = s.Can(Permissions.EditDocuments);
        menu.Items.Add(Item("_Banca și casa",
            Item("_Extras bancar nou", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.BankStatement))), enabled: edit),
            Item("Dispoziție de î_ncasare nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.CashReceipt))), enabled: edit),
            Item("Dispoziție de _plată nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.CashPayment))), enabled: edit),
            Item("_Ordin de plată nou", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.PaymentOrder))), enabled: edit),
            new Separator(),
            Item("_Registrul de casă", () => WithCompany(() => _host.Open(new CashBookView(_ws))), enabled: reports),
            Item("Situația decontărilor cu _clienții (221)", () => WithCompany(() => _host.Open(new SubcontoBalanceView(_ws, "221"))), enabled: reports),
            Item("Situația decontărilor cu _furnizorii (521)", () => WithCompany(() => _host.Open(new SubcontoBalanceView(_ws, "521"))), enabled: reports),
            Item("_Act de verificare", () => WithCompany(() => _host.Open(new ReconciliationActView(_ws))), enabled: reports)));
        menu.Items.Add(Item("_Stocuri și vânzări",
            Item("_Recepția mărfurilor nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.GoodsReceipt))), enabled: edit),
            Item("_Factură (livrare) nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.SalesInvoice))), enabled: edit),
            Item("_Transfer între gestiuni nou", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.StockTransfer))), enabled: edit),
            Item("_Casarea stocurilor nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.StockWriteOff))), enabled: edit),
            Item("_Inventariere nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.InventoryCount))), enabled: edit),
            new Separator(),
            Item("_Situația stocurilor", () => WithCompany(() => _host.Open(new StockBalanceView(_ws))), enabled: reports),
            Item("Fișa _articolului", () => WithCompany(() => _host.Open(new ItemCardView(_ws))), enabled: reports),
            Item("Registrul _vânzărilor", () => WithCompany(() => _host.Open(new SalesRegisterView(_ws))), enabled: reports)));
        menu.Items.Add(Item("_Mijloace fixe",
            Item("_Punerea în funcțiune", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.AssetCommissioning))), enabled: edit),
            Item("_Calculul amortizării", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.Depreciation))), enabled: edit),
            Item("_Ieșirea mijloacelor fixe", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.AssetDisposal))), enabled: edit),
            new Separator(),
            Item("_Registrul mijloacelor fixe", () => WithCompany(() => _host.Open(new AssetRegisterView(_ws))), enabled: reports),
            Item("_Nomenclatorul mijloacelor fixe", () => WithCompany(() => _host.Open(new CatalogListView(_ws, "fixed_asset"), "catalog-list:fixed_asset:" + s.CompanyId)))));
        menu.Items.Add(Item("Sa_larii",
            Item("_Calculul salariului", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.Payroll))), enabled: edit),
            Item("_Plata salariului", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.PayrollPayment))), enabled: edit),
            new Separator(),
            Item("_Situația salariilor", () => WithCompany(() => _host.Open(new PayrollSummaryView(_ws))), enabled: reports),
            Item("_Angajați", () => WithCompany(() => _host.Open(new CatalogListView(_ws, "employee"), "catalog-list:employee:" + s.CompanyId))),
            Item("Parametrii de _salarizare", () => WithCompany(() => _host.Open(new PayrollParamsView(_ws), "payroll-params:" + s.CompanyId)))));
        menu.Items.Add(Item("Î_nchidere",
            Item("_Reevaluarea valutară", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.FxRevaluation))), enabled: edit),
            Item("Închiderea conturilor de _venituri și cheltuieli", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.PeriodClosing))), enabled: edit),
            Item("_Transferul rezultatului anului precedent", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.ResultTransfer))), enabled: edit),
            new Separator(),
            Item("_Bilanțul", () => WithCompany(() => _host.Open(new FinancialStatementView(_ws, "BS"))), enabled: reports),
            Item("Situația de _profit și pierdere", () => WithCompany(() => _host.Open(new FinancialStatementView(_ws, "PL"))), enabled: reports),
            new Separator(),
            Item("_Cartea mare", () => WithCompany(() => _host.Open(new GeneralLedgerView(_ws))), enabled: reports),
            Item("Ș_ahmatka (rulaje între conturi)", () => WithCompany(() => _host.Open(new CorrespondenceView(_ws))), enabled: reports)));
        menu.Items.Add(Item("_TVA",
            Item("Registrul _livrărilor", () => WithCompany(() => _host.Open(new VatRegisterView(_ws, sales: true))), enabled: reports),
            Item("Registrul _procurărilor", () => WithCompany(() => _host.Open(new VatRegisterView(_ws, sales: false))), enabled: reports),
            new Separator(),
            Item("_Calculul TVA pe perioadă", () => WithCompany(() => _host.Open(new VatSummaryView(_ws))), enabled: reports)));
        var catalogs = Item("_Nomenclatoare", Item("_Firme", () => OpenCompanies(), "Ctrl+Shift+F"), new Separator());
        foreach (var def in CE.Platform.Catalogs.CatalogRegistry.All)
        {
            var kind = def.Kind;
            catalogs.Items.Add(Item(def.Title, () => WithCompany(() => _host.Open(new CatalogListView(_ws, kind), $"catalog-list:{kind}:{s.CompanyId}"))));
        }
        catalogs.Items.Add(new Separator());
        catalogs.Items.Add(Item("_Valute și cursuri", () => _host.Open(new CurrencyView(_ws), "currencies")));
        catalogs.Items.Add(Item("_Toate obiectele analitice (subconto)...", () => WithCompany(() => _host.Open(new AnalyticView(_ws), "analytics:" + s.CompanyId))));
        menu.Items.Add(catalogs);
        menu.Items.Add(Item("_Rapoarte",
            Item("_Balanța de verificare", () => WithCompany(() => _host.Open(new TrialBalanceView(_ws))), "Ctrl+B", reports),
            Item("_Fișa contului", () => WithCompany(() => _host.Open(new AccountCardView(_ws))), enabled: reports),
            Item("_Analiza contului", () => WithCompany(() => _host.Open(new AccountAnalysisView(_ws))), enabled: reports),
            Item("_Registrul jurnal al înregistrărilor", () => WithCompany(() => _host.Open(new EntryJournalView(_ws))), enabled: reports),
            new Separator(),
            Item("_Solduri pe analitică (subconto)", () => WithCompany(() => _host.Open(new SubcontoBalanceView(_ws))), enabled: reports)));
        var service = Item("_Service",
            Item("_Perioade contabile", OpenPeriods),
            Item("_Data de lucru...", () => _workingDate.Focus()),
            Item("_Import din 1C 7.7...", () => _host.Open(new ImportView(_ws), "import"), enabled: s.Can(Permissions.Import)),
            Item("Restabilirea _secvenței documentelor de stoc", () => WithCompany(() => _ = RestoreSequenceAsync()), enabled: s.Can(Permissions.PostDocuments)),
            Item("_Recalcularea rulajelor", () => WithCompany(() => _ = RecalculateAsync()), enabled: s.Can(Permissions.RecalculateTotals)),
            new Separator(),
            Item("_Utilizatori", () => _host.Open(new UserListView(_ws), "users"), enabled: s.Can(Permissions.ManageUsers)),
            Item("_Jurnal de audit", () => _host.Open(new AuditView(_ws), "audit")));
        menu.Items.Add(service);
        menu.Items.Add(_windowsMenu);
        menu.Items.Add(Item("_Ajutor",
            Item("_Despre program", () => _ = Dialogs.InfoAsync(this,
                "Contabilitate Enterprise\nEtapa 9 — Închiderea perioadei și situațiile financiare\n\nSistem de contabilitate inspirat din arhitectura 1C:Enterprise 7.7, reconstruit pe .NET, Avalonia și PostgreSQL.",
                "Despre program"))));
        RebuildWindowsMenu();
        return menu;
    }

    private static MenuItem Item(string header, params object[] children)
    {
        var mi = new MenuItem { Header = header };
        foreach (var c in children) mi.Items.Add(c);
        return mi;
    }

    private static MenuItem Item(string header, Action onClick, string? gesture = null, bool enabled = true)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled };
        if (gesture is not null) mi.InputGesture = KeyGesture.Parse(gesture);
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private void RebuildWindowsMenu()
    {
        _windowsMenu.Items.Clear();
        _windowsMenu.Items.Add(Item("În _cascadă", _host.Cascade));
        _windowsMenu.Items.Add(Item("Aranjare _orizontală", _host.TileHorizontally));
        _windowsMenu.Items.Add(Item("Aranjare _verticală", _host.TileVertically));
        _windowsMenu.Items.Add(Item("Închide _toate", () => _ = _host.CloseAllAsync()));
        _windowsMenu.Items.Add(Item("Închide fereastra activă", () => _ = _host.Active?.CloseAsync(), "Ctrl+F4", _host.Active is not null));
        if (_host.Windows.Count > 0) _windowsMenu.Items.Add(new Separator());
        var i = 1;
        foreach (var w in _host.Windows)
        {
            var child = w;
            var mi = Item($"{i++} {child.View.Title}", () => _host.Activate(child));
            if (child == _host.Active) mi.Icon = new TextBlock { Text = "✓" };
            _windowsMenu.Items.Add(mi);
        }
    }

    // ------------------------------------------------------------------ bară de instrumente
    private Control BuildToolbar()
    {
        var left = new WrapPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(FormBuilder.ToolButton("🏢 Firme", "Nomenclatorul firmelor", () => OpenCompanies()));
        left.Children.Add(FormBuilder.ToolButton("🤝 Parteneri", "Nomenclatorul partenerilor", () => WithCompany(() => _host.Open(new CatalogListView(_ws, "counterparty"), "catalog-list:counterparty:" + _services.Session.CompanyId))));
        left.Children.Add(FormBuilder.ToolButton("📒 Plan conturi", "Planul de conturi", () => WithCompany(() => _host.Open(new ChartView(_ws), "chart:" + _services.Session.CompanyId))));
        if (_services.Session.Can(Permissions.EditDocuments))
            left.Children.Add(FormBuilder.ToolButton("✍ Operație", "Operație manuală nouă (Ctrl+N)", () => WithCompany(() => _host.Open(new ManualOperationView(_ws, ManualOperationView.New(_ws))))));
        left.Children.Add(FormBuilder.ToolButton("🗂 Jurnal", "Jurnal de operații (Ctrl+J)", () => WithCompany(() => _host.Open(new DocumentJournalView(_ws), "journal:" + _services.Session.CompanyId))));
        if (_services.Session.Can(Permissions.EditDocuments))
        {
            left.Children.Add(FormBuilder.ToolButton("🏦 Extras", "Extras bancar nou", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.BankStatement)))));
            left.Children.Add(FormBuilder.ToolButton("💵 DI", "Dispoziție de încasare nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.CashReceipt)))));
            left.Children.Add(FormBuilder.ToolButton("💸 DP", "Dispoziție de plată nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.CashPayment)))));
            left.Children.Add(FormBuilder.ToolButton("📦 Recepție", "Recepția mărfurilor nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.GoodsReceipt)))));
            left.Children.Add(FormBuilder.ToolButton("🧾 Factură", "Factură (livrare) nouă", () => WithCompany(() => _host.Open(DocumentForms.New(_ws, DocumentTypes.SalesInvoice)))));
        }
        if (_services.Session.Can(Permissions.ViewReports))
            left.Children.Add(FormBuilder.ToolButton("⚖ Balanța", "Balanța de verificare (Ctrl+B)", () => WithCompany(() => _host.Open(new TrialBalanceView(_ws)))));
        left.Children.Add(FormBuilder.ToolButton("📅 Perioade", "Perioade contabile", OpenPeriods));
        if (_services.Session.Can(Permissions.ManageUsers))
            left.Children.Add(FormBuilder.ToolButton("👤 Utilizatori", "Utilizatori și roluri", () => _host.Open(new UserListView(_ws), "users")));
        left.Children.Add(FormBuilder.ToolButton("📜 Audit", "Jurnal de audit", () => _host.Open(new AuditView(_ws), "audit")));

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        right.Children.Add(new TextBlock { Text = "Firma:", VerticalAlignment = VerticalAlignment.Center });
        right.Children.Add(_companyBox);
        right.Children.Add(new TextBlock { Text = "Data de lucru:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        right.Children.Add(_workingDate);
        _companyBox.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<CompanyListItem>((c, _) =>
            new TextBlock { Text = c is null ? "" : string.IsNullOrEmpty(c.FiscalCode) ? c.Name : $"{c.Name}  ({c.FiscalCode})" });

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return new Border
        {
            Background = new SolidColorBrush(Color.Parse("#ECE9D8")),
            BorderBrush = Brushes.Silver, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(4, 3), Child = grid,
        };
    }

    private Control BuildStatusBar()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var t in new[] { _statusUser, _statusCompany, _statusDate, _statusPeriod, _statusDb })
            panel.Children.Add(new Border
            {
                BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1, 1, 0, 0), Padding = new Thickness(6, 1),
                Margin = new Thickness(0, 0, 3, 0), Child = t,
            });
        return new Border { Background = new SolidColorBrush(Color.Parse("#ECE9D8")), Padding = new Thickness(2), Child = panel };
    }

    // ------------------------------------------------------------------ comenzi
    public void OpenCompanies() => _host.Open(new CompanyListView(_ws), "companies");

    private async Task ConnectionAsync()
    {
        var w = new ConnectionWindow(Services.AppConfig.Load().ConnectionString, null);
        await w.ShowDialog(this);
        if (w.ConnectionString is not null)
            await Dialogs.InfoAsync(this, $"Setările au fost salvate în:\n{Services.AppConfig.UserConfigPath}\n\nReporniți programul pentru a folosi noua conexiune.");
    }

    private void WithCompany(Action a)
    {
        if (_services.Session.CompanyId is null) { _ = Dialogs.InfoAsync(this, "Selectați mai întâi firma curentă."); return; }
        try { a(); } catch (Exception ex) { _ = Dialogs.ShowExceptionAsync(this, ex); }
    }

    private async Task RestoreSequenceAsync()
    {
        var co = _services.Session.RequireCompany();
        var from = await _services.Stock.SequenceBrokenFromAsync(co);
        var text = from is { } f
            ? $"Secvența este încălcată de la {f:dd.MM.yyyy}. Documentele de ieșire (facturi, transferuri, casări, inventarieri) de la această dată vor fi recontabilizate în ordine cronologică, cu recalcularea costului mediu. Continuați?"
            : "Secvența documentelor de stoc nu este încălcată. Recontabilizați totuși ieșirile începând cu data de lucru?";
        if (!await Dialogs.ConfirmAsync(this, text)) return;
        try
        {
            var n = await _services.Stock.RestoreSequenceAsync(co, from ?? _services.Session.WorkingDate);
            await Dialogs.InfoAsync(this, $"Au fost recontabilizate {n} documente.");
            _ws.NotifyDocumentsChanged();
            await OnSessionChangedAsync();
        }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(this, ex); }
    }

    private async Task RecalculateAsync()
    {
        if (!await Dialogs.ConfirmAsync(this, "Recalculați rulajele contabile ale firmei curente din înregistrări?\n(Operațiunea verifică și repară totalurile; nu modifică documentele.)")) return;
        try
        {
            var diff = await _services.Posting.RecalculateTurnoverAsync(_services.Session.RequireCompany());
            await Dialogs.InfoAsync(this, diff == 0 ? "Rulajele sunt corecte; nu au fost găsite diferențe." : $"Au fost corectate {diff} rânduri de rulaje.");
            _ws.NotifyDocumentsChanged();
        }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(this, ex); }
    }

    private void OpenPeriods()
    {
        if (_services.Session.CompanyId is not { } id) { _ = Dialogs.InfoAsync(this, "Selectați mai întâi firma curentă."); return; }
        _host.Open(new PeriodsView(_ws), "periods:" + id);
    }

    private async Task LoadCompaniesAsync()
    {
        try
        {
            var list = await _services.Companies.ListAsync(false);
            _syncing = true;
            _companyBox.ItemsSource = list;
            _companyBox.SelectedItem = list.FirstOrDefault(c => c.Id == _services.Session.CompanyId);
            _syncing = false;
            if (_services.Session.CompanyId is { } id && list.All(c => c.Id != id))
                _services.Session.SelectCompany(null, null);   // firma a fost marcată pentru ștergere sau accesul retras
        }
        catch (Exception ex) { _syncing = false; await Dialogs.ShowExceptionAsync(this, ex); }
    }

    private async Task OnSessionChangedAsync()
    {
        var s = _services.Session;
        _syncing = true;
        if (_companyBox.ItemsSource is IEnumerable<CompanyListItem> items)
            _companyBox.SelectedItem = items.FirstOrDefault(c => c.Id == s.CompanyId);
        _workingDate.SelectedDate = s.WorkingDate.ToDateTime(TimeOnly.MinValue);
        _syncing = false;

        Title = s.CompanyName is null ? "Contabilitate Enterprise" : $"Contabilitate Enterprise — {s.CompanyName}";
        _statusUser.Text = $"Utilizator: {s.User?.FullName} ({s.User?.Login})";
        _statusCompany.Text = $"Firma: {s.CompanyName ?? "—"}";
        _statusDate.Text = $"Data de lucru: {s.WorkingDate:dd.MM.yyyy}";
        _statusDb.Text = $"Baza: {_services.DatabaseLabel}";
        _statusPeriod.Text = "";
        if (s.CompanyId is { } id)
        {
            _services.State.LastCompanyId = id;
            _services.State.Save();
            try
            {
                var closedThrough = await _services.Periods.ClosedThroughAsync(id);
                var closed = await _services.Periods.IsClosedAsync(id, s.WorkingDate);
                _statusPeriod.Text = (closed ? "🔒 Perioadă închisă" : "Perioadă deschisă") +
                                     (closedThrough is { } b ? $" (închis până la {PeriodMath.Describe(b)})" : "");
                if (await _services.Stock.SequenceBrokenFromAsync(id) is { } seq)
                    _statusPeriod.Text += $"   ⚠ Secvența stocurilor încălcată de la {seq:dd.MM.yyyy}";
            }
            catch { _statusPeriod.Text = ""; }
        }
    }

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F4) { e.Handled = true; if (_host.Active is { } a) await a.CloseAsync(); }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.Tab) { e.Handled = true; _host.ActivateNext(); }
        else if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.F) { e.Handled = true; OpenCompanies(); }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.N && _services.Session.Can(Permissions.EditDocuments))
        { e.Handled = true; WithCompany(() => _host.Open(new ManualOperationView(_ws, ManualOperationView.New(_ws)))); }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.J)
        { e.Handled = true; WithCompany(() => _host.Open(new DocumentJournalView(_ws), "journal:" + _services.Session.CompanyId)); }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.B && _services.Session.Can(Permissions.ViewReports))
        { e.Handled = true; WithCompany(() => _host.Open(new TrialBalanceView(_ws))); }
        else if (e.Key == Key.Escape && _host.Active is { } active && e.Source is not TextBox) { e.Handled = true; await active.CloseAsync(); }
    }

    private bool _closeConfirmed;
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || _host.Windows.Count == 0) return;
        e.Cancel = true;
        if (await _host.CloseAllAsync()) { _closeConfirmed = true; Close(); }
    }
}
