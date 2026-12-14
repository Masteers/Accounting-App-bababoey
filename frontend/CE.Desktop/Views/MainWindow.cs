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
using CE.Platform.PdfImport;
using CE.Platform.Periods;

namespace CE.Desktop.Views;

/// <summary>Fereastra principală: meniu, bară de instrumente, zonă MDI, bară de stare — structura clasică 1C 7.7.</summary>
public sealed class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly Workspace _ws;
    private readonly MdiHost _host = new();
    private readonly MenuItem _windowsMenu = new() { Header = "Fe_restre" };
    private readonly MenuItem _actionsMenu = new() { Header = "_Acțiuni" };
    private readonly WrapPanel _windowBar = new() { Orientation = Orientation.Horizontal };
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
        menu.Background = this.FindResource("Face") as IBrush;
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

        _host.Changed += (_, _) => { RebuildWindowsMenu(); RebuildWindowBar(); };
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

    // ------------------------------------------------------------------ meniu (ordinea din 1C 7.7)
    private void Open(MdiView v, string? key = null) => WithCompany(() => _host.Open(v, key));
    private void OpenDoc(string type) => WithCompany(() => _host.Open(DocumentForms.New(_ws, type)));
    private void OpenCatalog(string kind) => WithCompany(() => _host.Open(new CatalogListView(_ws, kind), $"catalog-list:{kind}:{_services.Session.CompanyId}"));
    private void OpenDocumentImport() => WithCompany(() => _host.Open(new DocumentImportView(_ws), $"document-import:{_services.Session.CompanyId}"));
    private void OpenPdfImport(string? category) => WithCompany(() =>
        _host.Open(new PdfImportView(_ws, category: category), $"pdf-import:{category ?? "all"}:{_services.Session.CompanyId}"));
    public void OpenJournal(JournalDef def) => WithCompany(() => _host.Open(new DocumentJournalView(_ws, def), $"journal:{def.Key}:{_services.Session.CompanyId}"));

    /// <summary>Execută o comandă din „Acțiuni” asupra ferestrei active.</summary>
    private void Act(string cmd)
    {
        if (_host.Active?.View is { } v && v.Supports(cmd)) _ = v.ExecuteAsync(cmd);
    }

    private Menu BuildMenu()
    {
        var s = _services.Session;
        var edit = s.Can(Permissions.EditDocuments);
        var reports = s.Can(Permissions.ViewReports);
        var menu = new Menu();

        menu.Items.Add(Item("_Fișier",
            Item("_Firme...", () => OpenCompanies(), "Ctrl+Shift+F", icon: "company"),
            Item("_Conexiune la baza de date...", () => _ = ConnectionAsync()),
            new Separator(),
            Item("_Tipărește...", () => Act(Cmd.Print), "Ctrl+P", icon: "print"),
            new Separator(),
            Item("_Ieșire", Close, "Alt+F4")));

        _actionsMenu.Items.Clear();
        _actionsMenu.Items.Add(ActItem(Cmd.Add, "_Nou", "Insert", "new"));
        _actionsMenu.Items.Add(ActItem(Cmd.Copy, "_Copiază", "F9", "copy"));
        _actionsMenu.Items.Add(ActItem(Cmd.Edit, "_Modifică / deschide", "F2", "edit"));
        _actionsMenu.Items.Add(ActItem(Cmd.Delete, "Marchează pentru _ștergere", "Delete", "delete"));
        _actionsMenu.Items.Add(new Separator());
        _actionsMenu.Items.Add(ActItem(Cmd.Refresh, "_Actualizează", "F5", "refresh"));
        _actionsMenu.Items.Add(ActItem(Cmd.Find, "_Caută...", "Ctrl+F", "find"));
        _actionsMenu.Items.Add(ActItem(Cmd.Print, "_Tipărește", "Ctrl+P", "print"));
        _actionsMenu.SubmenuOpened += (_, _) => { foreach (var mi in _actionsMenu.Items.OfType<MenuItem>()) mi.IsEnabled = _host.Active?.View.Supports((string)mi.Tag!) == true; };
        menu.Items.Add(_actionsMenu);

        menu.Items.Add(Item("_Operațiuni",
            Item("_Plan de conturi", () => Open(new ChartView(_ws), "chart:" + s.CompanyId), icon: "chart"),
            Item("_Operație manuală nouă", () => OpenDoc(DocumentTypes.ManualOperation), "Ctrl+N", edit, "operation"),
            Item("_Jurnal general", () => OpenJournal(JournalDef.General), "Ctrl+J", icon: "journal"),
            new Separator(),
            Item("_Contabilizarea documentelor necontabilizate...", () => WithCompany(() => _ = PostDraftsAsync()), enabled: s.Can(Permissions.PostDocuments), icon: "post"),
            Item("Închiderea _perioadei (conturile de venituri și cheltuieli)", () => OpenDoc(DocumentTypes.PeriodClosing), enabled: edit),
            Item("Perioade _contabile...", OpenPeriods, icon: "calendar"),
            Item("Restabilirea _secvenței documentelor de stoc...", () => WithCompany(() => _ = RestoreSequenceAsync()), enabled: s.Can(Permissions.PostDocuments)),
            Item("_Recalcularea rulajelor...", () => WithCompany(() => _ = RecalculateAsync()), enabled: s.Can(Permissions.RecalculateTotals)),
            new Separator(),
            Item("_Import din 1C 7.7...", () => _host.Open(new ImportView(_ws), "import"), enabled: s.Can(Permissions.Import), icon: "import")));

        var catalogs = Item("_Nomenclatoare", Item("_Firme", () => OpenCompanies(), icon: "company"), new Separator());
        // ordinea uzuală de lucru: parteneri, produse, depozite, bani, personal, contracte, apoi celelalte
        string[] first = ["counterparty", "item", "material", "accountable", "bank_account", "employee", "contract", "fixed_asset"];
        var ordered = CE.Platform.Catalogs.CatalogRegistry.All.OrderBy(d => Array.IndexOf(first, d.Kind) is var i && i >= 0 ? i : 100).ToList();
        foreach (var def in ordered)
        {
            var kind = def.Kind;
            if (kind == "vat_rate") catalogs.Items.Add(new Separator());
            catalogs.Items.Add(Item(def.Title, () => OpenCatalog(kind), icon: "catalog"));
        }
        catalogs.Items.Add(new Separator());
        catalogs.Items.Add(Item("_Plan de conturi", () => Open(new ChartView(_ws), "chart:" + s.CompanyId), icon: "chart"));
        catalogs.Items.Add(Item("_Valute și cursuri", () => _host.Open(new CurrencyView(_ws), "currencies")));
        catalogs.Items.Add(Item("_Toate obiectele analitice (subconto)...", () => Open(new AnalyticView(_ws), "analytics:" + s.CompanyId)));
        menu.Items.Add(catalogs);

        // documentele grupate pe module (ca în 1C: Документы → submeniuri pe domenii)
        MenuItem Doc(string header, string type, string? icon = null) => Item(header, () => OpenDoc(type), enabled: edit, icon: icon);
        MenuItem Jr(JournalDef j) => Item("Jurnalul...", () => OpenJournal(j), icon: "journal");
        menu.Items.Add(Item("_Documente",
            Item("_Импорт документов (import documente PDF)",
                Item("_Импорт документов...", OpenDocumentImport, enabled: edit, icon: "import"),
                new Separator(),
                Item("Импорт _банковских документов (bancă)...", () => OpenPdfImport(PdfImportCategories.Bank), enabled: edit),
                Item("Импорт _поступлений (achiziții)...", () => OpenPdfImport(PdfImportCategories.Purchase), enabled: edit),
                Item("Импорт _реализаций (vânzări)...", () => OpenPdfImport(PdfImportCategories.Sales), enabled: edit),
                new Separator(),
                Item("_Все импортированные PDF (toate)...", () => OpenPdfImport(null), enabled: edit)),
            new Separator(),
            Item("_Achiziții",
                Doc("_Factură de achiziție (mărfuri, materiale, servicii)", DocumentTypes.GoodsReceipt, "receipt"),
                new Separator(), Jr(JournalDef.Purchases)),
            Item("_Vânzări",
                Doc("_Factură de vânzare (livrare de mărfuri, servicii)", DocumentTypes.SalesInvoice, "invoice"),
                new Separator(), Jr(JournalDef.Sales)),
            Item("_Bancă",
                Doc("_Extras bancar (încasări, plăți, comisioane, transferuri)", DocumentTypes.BankStatement, "bank"),
                Doc("_Ordin de plată", DocumentTypes.PaymentOrder, "doc"),
                new Separator(), Jr(JournalDef.Bank)),
            Item("_Casă",
                Doc("Dispoziție de î_ncasare", DocumentTypes.CashReceipt, "cashIn"),
                Doc("Dispoziție de _plată", DocumentTypes.CashPayment, "cashOut"),
                new Separator(), Jr(JournalDef.Cash)),
            Item("Operațiuni _contabile",
                Doc("_Operație manuală (notă contabilă)", DocumentTypes.ManualOperation, "operation"),
                new Separator(),
                Doc("_Reevaluarea valutară", DocumentTypes.FxRevaluation),
                Doc("Închiderea conturilor de _venituri și cheltuieli", DocumentTypes.PeriodClosing),
                Doc("_Transferul rezultatului anului precedent", DocumentTypes.ResultTransfer),
                new Separator(), Jr(JournalDef.Operations)),
            Item("Alte documente (_gestiune)",
                Doc("_Transfer între depozite", DocumentTypes.StockTransfer),
                Doc("_Casarea stocurilor", DocumentTypes.StockWriteOff),
                Doc("_Inventariere", DocumentTypes.InventoryCount),
                new Separator(), Jr(JournalDef.Stock)),
            new Separator(),
            Item("_Mijloace fixe",
                Doc("_Punerea în funcțiune", DocumentTypes.AssetCommissioning),
                Doc("_Calculul amortizării", DocumentTypes.Depreciation),
                Doc("_Ieșirea mijloacelor fixe", DocumentTypes.AssetDisposal),
                new Separator(), Jr(JournalDef.Assets)),
            Item("_Salarii",
                Doc("_Calculul salariului", DocumentTypes.Payroll),
                Doc("_Plata salariului", DocumentTypes.PayrollPayment),
                new Separator(), Jr(JournalDef.Payroll))));

        var journals = Item("_Jurnale");
        foreach (var j in JournalDef.All)
        {
            var def = j;
            journals.Items.Add(Item(def.Title, () => OpenJournal(def), def == JournalDef.General ? "Ctrl+J" : null, icon: "journal"));
            if (def == JournalDef.General || def == JournalDef.Payroll) journals.Items.Add(new Separator());
        }
        journals.Items.Add(new Separator());
        journals.Items.Add(Item("Registrul jurnal al î_nregistrărilor contabile", () => Open(new EntryJournalView(_ws)), enabled: reports, icon: "operation"));
        menu.Items.Add(journals);

        menu.Items.Add(Item("_Rapoarte",
            Item("_Balanța de verificare", () => Open(new TrialBalanceView(_ws)), "Ctrl+B", reports, "balance"),
            Item("Balanța pe c_ont (pe subconto: parteneri, contracte...)", () => Open(new AccountSheetView(_ws)), enabled: reports, icon: "balance"),
            Item("_Fișa contului", () => Open(new AccountCardView(_ws)), enabled: reports, icon: "report"),
            Item("_Analiza contului", () => Open(new AccountAnalysisView(_ws)), enabled: reports, icon: "report"),
            Item("_Cartea mare", () => Open(new GeneralLedgerView(_ws)), enabled: reports, icon: "report"),
            Item("Ș_ahmatka (rulaje între conturi)", () => Open(new CorrespondenceView(_ws)), enabled: reports),
            Item("_Solduri pe analitică (subconto)", () => Open(new SubcontoBalanceView(_ws)), enabled: reports),
            new Separator(),
            Item("Creanțe și datorii",
                Item("Decontări cu _clienții (221)", () => Open(new SubcontoBalanceView(_ws, "221")), enabled: reports),
                Item("Decontări cu _furnizorii (521)", () => Open(new SubcontoBalanceView(_ws, "521")), enabled: reports),
                Item("_Act de verificare", () => Open(new ReconciliationActView(_ws)), enabled: reports)),
            Item("Solduri _bancare (242, 243)", () => Open(new SubcontoBalanceView(_ws, "242")), enabled: reports, icon: "bank"),
            Item("Solduri de _casă (241)", () => Open(new SubcontoBalanceView(_ws, "241")), enabled: reports, icon: "cashIn"),
            Item("_Registrul de casă", () => Open(new CashBookView(_ws)), enabled: reports, icon: "cashIn"),
            Item("S_tocuri",
                Item("_Situația stocurilor", () => Open(new StockBalanceView(_ws)), enabled: reports, icon: "balances"),
                Item("Fișa _articolului", () => Open(new ItemCardView(_ws)), enabled: reports),
                Item("Registrul _vânzărilor", () => Open(new SalesRegisterView(_ws)), enabled: reports)),
            Item("_TVA",
                Item("Registrul _livrărilor", () => Open(new VatRegisterView(_ws, sales: true)), enabled: reports),
                Item("Registrul _procurărilor", () => Open(new VatRegisterView(_ws, sales: false)), enabled: reports),
                Item("_Calculul TVA pe perioadă", () => Open(new VatSummaryView(_ws)), enabled: reports)),
            Item("_Mijloace fixe",
                Item("_Registrul mijloacelor fixe", () => Open(new AssetRegisterView(_ws)), enabled: reports)),
            Item("Sa_larii",
                Item("_Situația salariilor", () => Open(new PayrollSummaryView(_ws)), enabled: reports)),
            new Separator(),
            Item("_Declarații fiscale",
                Item("_Lista declarațiilor (TVA12, VEN12, IPC21 …)", () => Open(new TaxDeclarationListView(_ws), "tax-list:" + s.CompanyId), enabled: s.Can(Permissions.ViewDeclarations), icon: "report"),
                Item("_Calendar fiscal", () => Open(new TaxCalendarView(_ws), "tax-calendar:" + s.CompanyId), enabled: s.Can(Permissions.ViewDeclarations), icon: "calendar")),
            new Separator(),
            Item("_Bilanțul", () => Open(new FinancialStatementView(_ws, "BS")), enabled: reports, icon: "report"),
            Item("Situația de _profit și pierdere", () => Open(new FinancialStatementView(_ws, "PL")), enabled: reports, icon: "report")));

        menu.Items.Add(Item("_Service",
            Item("_Data de lucru...", () => _workingDate.Focus(), icon: "calendar"),
            Item("_Perioade contabile...", OpenPeriods),
            Item("_Clasificarea documentelor pe jurnale", () => Open(new JournalClassificationView(_ws)), icon: "journal"),
            Item("_Duplicate în nomenclatoare", () => Open(new DuplicateAuditView(_ws), "duplicates:" + s.CompanyId), enabled: s.Can(Permissions.ViewReports), icon: "report"),
            Item("Parametrii de _salarizare...", () => Open(new PayrollParamsView(_ws), "payroll-params:" + s.CompanyId), icon: "settings"),
            new Separator(),
            Item("_Utilizatori", () => _host.Open(new UserListView(_ws), "users"), enabled: s.Can(Permissions.ManageUsers), icon: "users"),
            Item("_Jurnal de audit", () => _host.Open(new AuditView(_ws), "audit"), icon: "audit"),
            new Separator(),
            Item("_Import din 1C 7.7...", () => _host.Open(new ImportView(_ws), "import"), enabled: s.Can(Permissions.Import), icon: "import"),
            Item("_Conexiune la baza de date...", () => _ = ConnectionAsync())));
        menu.Items.Add(_windowsMenu);
        menu.Items.Add(Item("_Ajutor",
            Item("_Despre program", () => _ = Dialogs.InfoAsync(this,
                "Contabilitate Enterprise\n\nSistem de contabilitate inspirat din arhitectura și modul de lucru al 1C:Предприятие 7.7, " +
                "reconstruit pe .NET, Avalonia și PostgreSQL.\n\nTaste: Ins — nou, F9 — copiază, F2/Enter — deschide, Del — marchează pentru ștergere, " +
                "F5 — actualizează, Ctrl+F — caută, Ctrl+P — tipărește, Ctrl+F4 — închide fereastra, Ctrl+Tab — fereastra următoare.",
                "Despre program"), icon: "help")));
        RebuildWindowsMenu();
        return menu;
    }

    private MenuItem ActItem(string cmd, string header, string gesture, string icon)
    {
        var mi = Item(header, () => Act(cmd), gesture, icon: icon);
        mi.Tag = cmd;
        return mi;
    }

    private static MenuItem Item(string header, params object[] children)
    {
        var mi = new MenuItem { Header = header };
        foreach (var c in children) mi.Items.Add(c);
        return mi;
    }

    private static MenuItem Item(string header, Action onClick, string? gesture = null, bool enabled = true, string? icon = null)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled };
        if (icon is not null) mi.Icon = Icons.Get(icon);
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

    // ------------------------------------------------------------------ bare de instrumente (pictograme mici, ca în 1C)
    private Control BuildToolbar()
    {
        var s = _services.Session;
        var edit = s.Can(Permissions.EditDocuments);
        Button B(string icon, string tip, Action a) => FormBuilder.IconButton(icon, tip, a);

        // bara „Standard”: acțiunile asupra ferestrei active
        var standard = Strip(
            B("new", "Nou (Ins)", () => Act(Cmd.Add)), B("copy", "Copiază (F9)", () => Act(Cmd.Copy)),
            B("edit", "Modifică / deschide (F2)", () => Act(Cmd.Edit)), B("delete", "Marchează pentru ștergere (Del)", () => Act(Cmd.Delete)),
            FormBuilder.ToolSeparator(),
            B("refresh", "Actualizează (F5)", () => Act(Cmd.Refresh)), B("find", "Caută (Ctrl+F)", () => Act(Cmd.Find)), B("print", "Tipărește (Ctrl+P)", () => Act(Cmd.Print)),
            FormBuilder.ToolSeparator(),
            B("help", "Despre program", () => _ = Dialogs.InfoAsync(this, "Contabilitate Enterprise — vezi Ajutor → Despre program.")));

        // bara modulelor, în ordinea: Companii, Parteneri, Produse, Depozite | Achiziții, Vânzări, Bancă, Casă | Contabilitate | Rapoarte
        var acc = new List<Control>
        {
            B("company", "Firme (companii)", () => OpenCompanies()),
            B("partners", "Parteneri (clienți, furnizori)", () => OpenCatalog("counterparty")),
            B("catalog", "Mărfuri și servicii", () => OpenCatalog("item")),
            B("receipt", "Depozite (gestiuni)", () => OpenCatalog("accountable")),
            FormBuilder.ToolSeparator(),
            B("receipt", "Jurnalul achizițiilor", () => OpenJournal(JournalDef.Purchases)),
            B("invoice", "Jurnalul vânzărilor", () => OpenJournal(JournalDef.Sales)),
            B("bank", "Jurnalul documentelor bancare", () => OpenJournal(JournalDef.Bank)),
            B("cashIn", "Jurnalul documentelor de casă", () => OpenJournal(JournalDef.Cash)),
            FormBuilder.ToolSeparator(),
            B("journal", "Jurnal general (Ctrl+J)", () => OpenJournal(JournalDef.General)),
            B("operation", "Jurnalul operațiilor contabile", () => OpenJournal(JournalDef.Operations)),
            B("chart", "Planul de conturi", () => Open(new ChartView(_ws), "chart:" + s.CompanyId)),
            FormBuilder.ToolSeparator(),
        };
        if (s.Can(Permissions.ViewReports))
            acc.AddRange([
                B("balance", "Balanța de verificare (Ctrl+B)", () => Open(new TrialBalanceView(_ws))),
                B("report", "Fișa contului", () => Open(new AccountCardView(_ws))),
                B("balances", "Situația stocurilor", () => Open(new StockBalanceView(_ws))),
            ]);
        if (s.Can(Permissions.ManageUsers))
            acc.AddRange([FormBuilder.ToolSeparator(), B("users", "Administrare: utilizatori și drepturi", () => _host.Open(new UserListView(_ws), "users"))]);
        var accounting = Strip([.. acc]);

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
        right.Children.Add(new TextBlock { Text = "Firma:", VerticalAlignment = VerticalAlignment.Center });
        right.Children.Add(_companyBox);
        right.Children.Add(new TextBlock { Text = "Data de lucru:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        right.Children.Add(_workingDate);
        _companyBox.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<CompanyListItem>((c, _) =>
            new TextBlock { Text = c is null ? "" : string.IsNullOrEmpty(c.FiscalCode) ? c.Name : $"{c.Name}  ({c.FiscalCode})" });

        var bars = new WrapPanel { Orientation = Orientation.Horizontal };
        bars.Children.Add(standard);
        bars.Children.Add(accounting);
        bars.Children.Add(new Border { Child = right, Margin = new Thickness(2, 1) });
        return new Border
        {
            Background = this.FindResource("Face") as IBrush, BorderBrush = Brushes.White, BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(1), Child = bars },
        };
    }

    /// <summary>O bară de instrumente: mâner în relief + butoane.</summary>
    private static Control Strip(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 0 };
        p.Children.Add(new Border { Width = 3, Margin = new Thickness(2, 2, 3, 2), BorderBrush = Brushes.White, BorderThickness = new Thickness(1, 1, 0, 0),
            Child = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 0, 1, 1) } });
        foreach (var i in items) p.Children.Add(i);
        return new Border { Margin = new Thickness(1), Padding = new Thickness(0, 1, 4, 1), BorderBrush = Brushes.White, BorderThickness = new Thickness(1, 1, 0, 0),
            Child = p, };
    }

    /// <summary>Bara ferestrelor (jos, deasupra barei de stare): câte un buton pentru fiecare fereastră deschisă, ca în 1C 7.7.</summary>
    private void RebuildWindowBar()
    {
        _windowBar.Children.Clear();
        foreach (var w in _host.Windows)
        {
            var child = w;
            var active = child == _host.Active;
            var b = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { Icons.Get("window"),
                    new TextBlock { Text = child.View.Title, MaxWidth = 170, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                        FontWeight = active ? FontWeight.Bold : FontWeight.Normal } } },
                MinWidth = 120, Height = 22, Padding = new Thickness(4, 0), HorizontalContentAlignment = HorizontalAlignment.Left, Focusable = false,
                Margin = new Thickness(1, 1, 0, 1),
                Background = active ? new SolidColorBrush(Color.Parse("#E8E6E0")) : null,
            };
            if (active) b.Classes.Add("pressed");
            ToolTip.SetTip(b, child.View.Title);
            b.Click += (_, _) => _host.Activate(child);
            _windowBar.Children.Add(b);
        }
    }

    private Control BuildStatusBar()
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var t in new[] { _statusUser, _statusCompany, _statusDate, _statusPeriod, _statusDb })
            panel.Children.Add(new Border
            {
                BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1, 1, 0, 0), Margin = new Thickness(0, 0, 2, 0),
                Child = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(5, 0), Child = t },
            });
        var root = new DockPanel();
        var winBar = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 1, 0, 0), Child = new Border
            { BorderBrush = Brushes.White, BorderThickness = new Thickness(0, 1, 0, 0), MinHeight = 25, Child = _windowBar } };
        DockPanel.SetDock(winBar, Dock.Top);
        root.Children.Add(winBar);
        root.Children.Add(new Border { Padding = new Thickness(2), Child = panel });
        return root;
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

    /// <summary>Contabilizează în ordine cronologică documentele necontabilizate (nemarcate) dintr-o perioadă (1C: „Проведение документов”).</summary>
    private async Task PostDraftsAsync()
    {
        var co = _services.Session.RequireCompany();
        var wd = _services.Session.WorkingDate;
        var from = new DateOnly(wd.Year, wd.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var drafts = (await _services.Documents.ListAsync(co, from, to, null)).Where(d => !d.IsPosted && !d.IsMarkedDeleted).ToList();
        if (drafts.Count == 0) { await Dialogs.InfoAsync(this, $"Nu există documente necontabilizate în {from:MM.yyyy}."); return; }
        if (!await Dialogs.ConfirmAsync(this, $"Contabilizați cele {drafts.Count} documente necontabilizate din {from:MM.yyyy}, în ordine cronologică?")) return;
        var ok = 0;
        var errors = new List<string>();
        foreach (var d in drafts)
        {
            try { await _services.Posting.PostAsync(co, d.Id); ok++; }
            catch (Exception ex) { errors.Add($"{d.TypeName} nr. {d.Number} din {d.DocDate:dd.MM.yyyy}: {ex.Message}"); }
        }
        _ws.NotifyDocumentsChanged();
        await Dialogs.InfoAsync(this, $"Contabilizate: {ok}. Cu erori: {errors.Count}." + (errors.Count > 0 ? "\n\n" + string.Join("\n", errors.Take(15)) : ""));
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
                if (s.Can(Permissions.ViewDeclarations))
                {
                    var today = DateOnly.FromDateTime(DateTime.Today);
                    var due = (await _services.Tax.CalendarAsync(id, today.Year)).Concat(today.Month <= 3 ? await _services.Tax.CalendarAsync(id, today.Year - 1) : [])
                        .Where(r => r.Implemented && r.LatestStatus is not ("submitted" or "accepted") && r.Deadline >= today.AddDays(-60) && r.Deadline <= today.AddDays(10))
                        .OrderBy(r => r.Deadline).ToList();
                    if (due.Count > 0)
                        _statusPeriod.Text += $"   ⚠ Declarații: {string.Join(", ", due.Take(3).Select(r => $"{r.FormCode} {(r.PeriodStart.Month == 1 && r.FormCode == "VEN12" ? r.PeriodStart.Year.ToString() : r.PeriodStart.ToString("MM/yyyy", System.Globalization.CultureInfo.InvariantCulture))} până la {r.Deadline:dd.MM}"))}" +
                                              (due.Count > 3 ? $" (+{due.Count - 3})" : "");
                }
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
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.J) { e.Handled = true; OpenJournal(JournalDef.General); }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.P) { e.Handled = true; Act(Cmd.Print); }
        else if (e.KeyModifiers == KeyModifiers.Control && e.Key == Key.F) { e.Handled = true; Act(Cmd.Find); }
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
