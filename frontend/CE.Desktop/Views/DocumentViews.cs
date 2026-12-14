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

/// <summary>Așezarea coloanelor unui jurnal (fiecare categorie are coloanele ei, ca jurnalele 1C).</summary>
public enum JournalLayout { General, Trade, Money, Stock, Operations, Unclassified }

/// <summary>Descrierea unui jurnal de documente (1C: Журнал документов): ce tipuri conține și ce coloane arată.</summary>
public sealed record JournalDef(string Key, string Title, string[]? Types, JournalLayout Layout, string PartnerLabel = "Partener", string AccountLabel = "Cont")
{
    public static readonly JournalDef General = new("general", "Jurnal general", null, JournalLayout.General);
    public static readonly JournalDef Purchases = new("purchases", "Jurnalul achizițiilor", [DocumentTypes.GoodsReceipt], JournalLayout.Trade, "Furnizor");
    public static readonly JournalDef Sales = new("sales", "Jurnalul vânzărilor", [DocumentTypes.SalesInvoice], JournalLayout.Trade, "Client");
    public static readonly JournalDef Bank = new("bank", "Jurnalul documentelor bancare", [DocumentTypes.BankStatement, DocumentTypes.PaymentOrder], JournalLayout.Money, "Partener", "Cont bancar");
    public static readonly JournalDef Cash = new("cash", "Jurnalul documentelor de casă", [DocumentTypes.CashReceipt, DocumentTypes.CashPayment], JournalLayout.Money, "Partener / persoana", "Casierie");
    public static readonly JournalDef Stock = new("stock", "Jurnalul documentelor de gestiune",
        [DocumentTypes.StockTransfer, DocumentTypes.StockWriteOff, DocumentTypes.InventoryCount], JournalLayout.Stock);
    public static readonly JournalDef Operations = new("operations", "Jurnalul operațiilor contabile",
        [DocumentTypes.ManualOperation, DocumentTypes.Import1C, .. DocumentTypes.ClosingTypes], JournalLayout.Operations);
    public static readonly JournalDef Assets = new("assets", "Jurnalul mijloacelor fixe", DocumentTypes.AssetTypes, JournalLayout.Operations);
    public static readonly JournalDef Payroll = new("payroll", "Jurnalul salariilor", DocumentTypes.PayrollTypes, JournalLayout.Operations);

    public static readonly JournalDef Unclassified = new("unclassified", "Documente neclasificate", [], JournalLayout.Unclassified);

    public static readonly JournalDef[] All = [General, Purchases, Sales, Bank, Cash, Stock, Operations, Assets, Payroll, Unclassified];

    /// <summary>Documentul aparține jurnalului? (după clasificarea calculată — D-067 — nu după tipul intern)</summary>
    public bool Contains(DocumentListItem d) => Layout == JournalLayout.General || d.Journal == Key;

    /// <summary>Tipurile care se pot crea din jurnal (importul din 1C nu se creează manual).</summary>
    public string[] Creatable => (Types ?? AllCreatable).Where(t => t != DocumentTypes.Import1C).ToArray();

    private static readonly string[] AllCreatable =
    [
        DocumentTypes.ManualOperation, DocumentTypes.BankStatement, DocumentTypes.CashReceipt, DocumentTypes.CashPayment, DocumentTypes.PaymentOrder,
        DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice, DocumentTypes.StockTransfer, DocumentTypes.StockWriteOff, DocumentTypes.InventoryCount,
        DocumentTypes.AssetCommissioning, DocumentTypes.Depreciation, DocumentTypes.AssetDisposal, DocumentTypes.Payroll, DocumentTypes.PayrollPayment,
        DocumentTypes.FxRevaluation, DocumentTypes.PeriodClosing, DocumentTypes.ResultTransfer,
    ];
}

/// <summary>
/// Jurnal de documente al firmei curente, în stilul 1C: interval, filtre (tip, stare, partener, gestiune, căutare),
/// pictograma stării în prima coloană, deschidere la dublu-clic, copiere, marcare, contabilizare / anulare, storno, tipărire, export.
/// </summary>
public sealed class DocumentJournalView : ReportViewBase<DocumentJournalView.Row>
{
    public sealed record Row(DocumentListItem Item, string Icon, string Status, string Date, string Number, string Type, string Partner, string Warehouse,
        string Currency, string Account, string Operation, string Inflow, string Outflow, string Total, string? Comment, string Author)
    {
        public int Ordinal { get; init; }
        public string Series => Item.Series;
        public string NumberOnly => Item.NumberOnly;
        public string JournalName => Journals.NameOf(Item.Journal);
        public string Reason => Item.ClassifyReason ?? "";
        public Guid Id => Item.Id;
        public DateOnly SortDate => Item.DocDate;
        public decimal SortTotal => Item.Total;
        public decimal SortIn => Item.Inflow;
        public decimal SortOut => Item.Outflow;
    }

    private readonly JournalDef _def;
    private readonly TextBox _search = new() { Watermark = "Caută (număr, partener, comentariu)…", Width = 200 };
    private readonly ComboBox _type = new() { Width = 190 }, _state = new() { Width = 140 }, _partner = new() { Width = 190 }, _wh = new() { Width = 160 };
    private bool _filling, _autoHidden;

    public DocumentJournalView(Workspace ws) : this(ws, JournalDef.General) { }

    public DocumentJournalView(Workspace ws, JournalDef def) : base(ws, null, null)
    {
        _def = def;
        Title = $"{def.Title} — {ws.Services.Session.CompanyName}";
        var s = ws.Services.Session;
        var b = new Button { Content = "Afișează", Margin = new Thickness(6, 0), MinWidth = 0 };
        b.Click += async (_, _) => await RunAsync(ReloadAsync);
        Toolbar.Children.Add(b);
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
        if (s.Can(Permissions.EditDocuments) && def.Creatable.Length > 0)
        {
            var types = def.Creatable;
            if (types.Length == 1)
                Toolbar.Children.Add(FormBuilder.IconButton("new", $"{DocumentTypes.NameOf(types[0])} nou (Ins)", () => _ = ExecuteAsync(Cmd.Add)));
            else
            {
                var add = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { Icons.Get("new"), new TextBlock { Text = "▾", FontSize = 9, VerticalAlignment = VerticalAlignment.Center } } },
                    Classes = { "tool" }, Focusable = false };
                var flyout = new MenuFlyout();
                foreach (var t in types)
                {
                    var mi = new MenuItem { Header = DocumentTypes.NameOf(t) };
                    var type = t;
                    mi.Click += (_, _) => Ws.Host.Open(DocumentForms.New(Ws, type));
                    flyout.Items.Add(mi);
                }
                add.Flyout = flyout;
                ToolTip.SetTip(add, "Document nou (Ins = " + DocumentTypes.NameOf(types[0]) + ")");
                Toolbar.Children.Add(add);
            }
            Toolbar.Children.Add(FormBuilder.IconButton("copy", "Copiază documentul (F9)", () => _ = ExecuteAsync(Cmd.Copy)));
        }
        Toolbar.Children.Add(FormBuilder.IconButton("edit", "Deschide documentul (Enter, dublu-clic)", () => _ = ExecuteAsync(Cmd.Edit)));
        if (s.Can(Permissions.EditDocuments))
            Toolbar.Children.Add(FormBuilder.IconButton("delete", "Marchează / demarchează pentru ștergere (Del)", () => _ = ExecuteAsync(Cmd.Delete)));
        if (s.Can(Permissions.PostDocuments))
        {
            Toolbar.Children.Add(FormBuilder.ToolSeparator());
            Toolbar.Children.Add(FormBuilder.IconButton("post", "Contabilizează documentul selectat", () => _ = RunAsync(() => PostAsync(true))));
            Toolbar.Children.Add(FormBuilder.IconButton("unpost", "Anulează contabilizarea", () => _ = RunAsync(() => PostAsync(false))));
        }
        if (s.Can(Permissions.EditDocuments))
            Toolbar.Children.Add(FormBuilder.IconButton("storno", "Creează un document storno în data de lucru", () => _ = RunAsync(StornoAsync)));
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
        Toolbar.Children.Add(FormBuilder.IconButton("refresh", "Actualizează (F5)", () => _ = ExecuteAsync(Cmd.Refresh)));
        Toolbar.Children.Add(FormBuilder.IconButton("print", "Tipărește jurnalul (Ctrl+P)", () => _ = ExecuteAsync(Cmd.Print)));
        AddExportAndColumns();

        // al doilea rând: filtrele jurnalului (ca „Отбор” din 1C)
        _state.ItemsSource = new[] { "Toate", "Contabilizate", "Necontabilizate", "Marcate pentru ștergere" };
        _state.SelectedIndex = 0;
        var filters = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
        filters.Children.Add(Icons.Get("filter"));
        if (def.Types is not { Length: 1 })
        {
            _type.ItemsSource = new[] { "Toate tipurile" };
            _type.SelectedIndex = 0;
            filters.Children.Add(Label("Tipul:")); filters.Children.Add(_type);
        }
        filters.Children.Add(Label("Starea:")); filters.Children.Add(_state);
        if (def.Layout is JournalLayout.General or JournalLayout.Trade or JournalLayout.Money)
        { filters.Children.Add(Label(def.PartnerLabel + ":")); filters.Children.Add(_partner); }
        if (def.Layout is JournalLayout.Trade or JournalLayout.Stock)
        { filters.Children.Add(Label("Depozitul:")); filters.Children.Add(_wh); }
        filters.Children.Add(Label("Caută:")); filters.Children.Add(_search);
        SetSecondToolbar(filters);
        SearchBox = _search;
        _search.TextChanged += (_, _) => ApplyFilter();
        foreach (var c in new[] { _type, _state, _partner, _wh }) c.SelectionChanged += (_, _) => { if (!_filling) ApplyFilter(); };

        // prima coloană: pictograma stării (contabilizat / necontabilizat / marcat)
        Grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "", Width = new DataGridLength(24), CanUserSort = false,
            CellTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Row>((r, _) => r is null ? null : new Border { Padding = new Thickness(2, 0), Child = Icons.Get(r.Icon) }),
        });
        // ca în jurnalele 1C: №, Data, Serie, Număr, apoi coloanele categoriei
        Grid.Columns.Add(Sorted(Col("№", nameof(Row.Ordinal), 42, true), nameof(Row.Ordinal)));
        Grid.Columns.Add(Sorted(Col("Data", nameof(Row.Date), 78), nameof(Row.SortDate)));
        Grid.Columns.Add(Col("Serie", nameof(Row.Series), 55));
        Grid.Columns.Add(Col("Număr", nameof(Row.NumberOnly), 90));
        switch (def.Layout)
        {
            case JournalLayout.Trade:
                Grid.Columns.Add(Col(def.PartnerLabel, nameof(Row.Partner), 210));
                Grid.Columns.Add(Col("Depozit", nameof(Row.Warehouse), 140));
                Grid.Columns.Add(Sorted(Col("Total", nameof(Row.Total), 105, true), nameof(Row.SortTotal)));
                Grid.Columns.Add(Col("Valută", nameof(Row.Currency), 50));
                Grid.Columns.Add(Col("Documentul", nameof(Row.Type), 190));
                Grid.Columns.Add(Col("Stare", nameof(Row.Status), 100));
                break;
            case JournalLayout.Money:
                Grid.Columns.Add(Col(def.AccountLabel, nameof(Row.Account), 170));
                Grid.Columns.Add(Col(def.PartnerLabel, nameof(Row.Partner), 180));
                Grid.Columns.Add(Sorted(Col("Încasare", nameof(Row.Inflow), 95, true), nameof(Row.SortIn)));
                Grid.Columns.Add(Sorted(Col("Plată", nameof(Row.Outflow), 95, true), nameof(Row.SortOut)));
                Grid.Columns.Add(Col("Valută", nameof(Row.Currency), 50));
                Grid.Columns.Add(Col("Tip operațiune", nameof(Row.Operation), 170));
                Grid.Columns.Add(Col("Documentul", nameof(Row.Type), 170));
                Grid.Columns.Add(Col("Stare", nameof(Row.Status), 100));
                break;
            case JournalLayout.Stock:
                Grid.Columns.Add(Col("Documentul", nameof(Row.Type), 190));
                Grid.Columns.Add(Col("Depozit", nameof(Row.Warehouse), 160));
                Grid.Columns.Add(Sorted(Col("Suma", nameof(Row.Total), 105, true), nameof(Row.SortTotal)));
                Grid.Columns.Add(Col("Stare", nameof(Row.Status), 100));
                break;
            case JournalLayout.Unclassified:
                Grid.Columns.Add(Col("Documentul", nameof(Row.Type), 190));
                Grid.Columns.Add(Sorted(Col("Suma", nameof(Row.Total), 105, true), nameof(Row.SortTotal)));
                Grid.Columns.Add(Col("Motivul", nameof(Row.Reason), 320));
                break;
            default:
                Grid.Columns.Add(Col("Documentul", nameof(Row.Type), 190));
                if (def.Layout == JournalLayout.General)
                {
                    Grid.Columns.Add(Col("Jurnalul", nameof(Row.JournalName), 120));
                    Grid.Columns.Add(Col("Partener", nameof(Row.Partner), 170));
                }
                Grid.Columns.Add(Sorted(Col("Suma", nameof(Row.Total), 105, true), nameof(Row.SortTotal)));
                if (def.Layout == JournalLayout.General) Grid.Columns.Add(Col("Valută", nameof(Row.Currency), 50));
                Grid.Columns.Add(Col("Stare", nameof(Row.Status), 100));
                break;
        }
        Grid.Columns.Add(Col("Comentariu", nameof(Row.Comment), 0, minWidth: 140));
        Grid.Columns.Add(Col("Autor", nameof(Row.Author), 130));
    }

    private static DataGridTextColumn Sorted(DataGridTextColumn c, string path) { c.SortMemberPath = path; return c; }

    public JournalDef Def => _def;

    public override Size DefaultSize => new(1080, 540);
    protected override bool CanEdit => Ws.Services.Session.Can(Permissions.EditDocuments);
    protected override bool SupportsAdd => _def.Creatable.Length > 0;
    protected override bool SupportsCopy => true;
    protected override Func<Row, object>? KeyOf => r => r.Id;
    protected override string? RowClass(Row r) => r.Item.IsMarkedDeleted ? "deleted" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);
    private IReadOnlyList<Row> _all = [];

    private static string M(decimal v) => v == 0 ? "" : Fmt.MoneyZero(v);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var docs = await Ws.Services.Documents.ListAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate, null);
        _all = docs.Where(_def.Contains)
            .Select(d => new Row(d,
                d.IsMarkedDeleted ? "delete" : d.IsPosted ? "post" : "doc",
                d.IsMarkedDeleted ? "Marcat (ștergere)" : d.IsPosted ? "Contabilizat" : "Necontabilizat",
                Fmt.Date(d.DocDate), d.Number, d.TypeName, d.Partner ?? "", d.Warehouse ?? "", d.Currency ?? "",
                d.MoneyAccount ?? "", d.Operation ?? d.TypeName, M(d.Inflow), M(d.Outflow), Fmt.MoneyZero(d.Total), d.Comment, d.Author ?? "")).ToList();
        // coloanele fără nicio informație în perioada aleasă nu se afișează (se pot reafișa din „Coloane”)
        if (!_autoHidden && _all.Count > 0)
        {
            _autoHidden = true;
            foreach (var c in Grid.Columns.OfType<DataGridTextColumn>())
            {
                var path = ((Avalonia.Data.Binding)c.Binding!).Path;
                if (path is nameof(Row.Series) or nameof(Row.Warehouse) or nameof(Row.Partner) or nameof(Row.Account) or nameof(Row.Operation))
                {
                    var prop = typeof(Row).GetProperty(path)!;
                    c.IsVisible = _all.Any(r => !string.IsNullOrEmpty(prop.GetValue(r) as string));
                }
            }
        }
        // listele filtrelor se completează din documentele perioadei
        _filling = true;
        var p = _partner.SelectedItem as string; var w = _wh.SelectedItem as string;
        var ty = _type.SelectedItem as string;
        _type.ItemsSource = new[] { "Toate tipurile" }.Concat(_all.Select(r => r.Type).Distinct().Order()).ToList();
        _type.SelectedItem = ty is not null && ((List<string>)_type.ItemsSource).Contains(ty) ? ty : "Toate tipurile";
        _partner.ItemsSource = new[] { "(toți)" }.Concat(_all.Select(r => r.Partner).Where(x => x.Length > 0).Distinct().Order()).ToList();
        _wh.ItemsSource = new[] { "(toate)" }.Concat(_all.Select(r => r.Warehouse).Where(x => x.Length > 0).Distinct().Order()).ToList();
        _partner.SelectedItem = p is not null && ((List<string>)_partner.ItemsSource).Contains(p) ? p : "(toți)";
        _wh.SelectedItem = w is not null && ((List<string>)_wh.ItemsSource).Contains(w) ? w : "(toate)";
        _filling = false;
        return Filter();
    }

    private IReadOnlyList<Row> Filter()
    {
        var q = _search.Text?.Trim();
        var type = _type.SelectedIndex > 0 ? _type.SelectedItem as string : null;
        var partner = _partner.SelectedIndex > 0 ? _partner.SelectedItem as string : null;
        var wh = _wh.SelectedIndex > 0 ? _wh.SelectedItem as string : null;
        var rows = _all.Where(r =>
                (_state.SelectedIndex switch
                {
                    1 => r.Item.IsPosted,
                    2 => !r.Item.IsPosted && !r.Item.IsMarkedDeleted,
                    3 => r.Item.IsMarkedDeleted,
                    _ => true,
                }) &&
                (type is null || r.Type == type) && (partner is null || r.Partner == partner) && (wh is null || r.Warehouse == wh) &&
                (string.IsNullOrEmpty(q) || r.Number.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                 r.Partner.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Type.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                 r.Account.Contains(q, StringComparison.OrdinalIgnoreCase) || (r.Comment?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)))
            .Select((r, i) => r with { Ordinal = i + 1 })
            .ToList();
        var live = rows.Where(r => !r.Item.IsMarkedDeleted).ToList();
        ReportFooter = _def.Layout == JournalLayout.Money
            ? $"Documente: {rows.Count}   Încasări: {Fmt.MoneyZero(live.Sum(r => r.Item.Inflow))}   Plăți: {Fmt.MoneyZero(live.Sum(r => r.Item.Outflow))}"
            : $"Documente: {rows.Count}, contabilizate: {rows.Count(r => r.Item.IsPosted)}, suma: {Fmt.MoneyZero(live.Sum(r => r.Item.Total))}";
        return rows;
    }

    private void ApplyFilter()
    {
        Grid.ItemsSource = Filter();
        Footer.Text = ReportFooter;
    }

    protected override Task AddAsync()
    {
        if (_def.Creatable.Length == 0) return Task.CompletedTask;
        Ws.Host.Open(DocumentForms.New(Ws, _def.Creatable[0]));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Copiere (1C: „Копировать”): document nou, necontabilizat, cu aceleași date, în data de lucru.
    /// Cu mai multe rânduri selectate (Ctrl/Shift + clic), se creează câte o copie salvată pentru fiecare.
    /// </summary>
    protected override async Task CopyAsync(Row r)
    {
        var selected = Grid.SelectedItems.OfType<Row>().ToList();
        if (selected.Count > 1)
        {
            var copyable = selected;
            if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Creați {copyable.Count} copii necontabilizate, datate {Fmt.Date(Ws.Services.Session.WorkingDate)}?")) return;
            var ok = 0;
            var errors = new List<string>();
            foreach (var x in copyable)
            {
                try { await DocumentForms.SaveCopyAsync(Ws, x.Id, x.Item.DocType); ok++; }
                catch (Exception ex) { errors.Add($"nr. {x.Number}: {ex.Message}"); }
            }
            Ws.NotifyDocumentsChanged();
            await ReloadAsync();
            await Dialogs.InfoAsync(OwnerWindow, $"Copii create: {ok}." + (errors.Count > 0 ? "\nErori:\n" + string.Join("\n", errors) : ""));
            return;
        }
        // documentele importate din 1C se copiază ca operație cu aceleași rânduri Dt/Ct și cu tipul 1C de origine (rămâne în același jurnal)
        await DocumentForms.OpenCopyAsync(Ws, r.Id, r.Item.DocType);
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
        else
        {
            if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Anulați contabilizarea documentului nr. {r.Number}? Înregistrările lui contabile vor fi șterse.")) return;
            await Ws.Services.Posting.UnpostAsync(co, r.Id);
        }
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
        var kind = h.SourceType is { } st ? $"{OneCDocNames.Ro(st)} ({(h.DocType == DocumentTypes.Import1C ? "1C" : "operație")})"
                 : h.DocType == DocumentTypes.Import1C ? DocumentTypes.NameOf(h.DocType) : "Operație manuală";
        Title = h.IsNew ? $"{kind} — {(h.CopiedFromId is null ? "nouă" : "copie nouă, necontabilizată")}" : $"{kind} nr. {h.Number} din {Fmt.Date(h.DocDate)}";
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

/// <summary>
/// Raportul de clasificare (Service → Clasificarea documentelor pe jurnale): câte documente are fiecare jurnal, pe tipuri de document,
/// cu seriile găsite și intervalul numerelor; documentele neclasificate apar cu motivul. Controlul: suma jurnalelor = jurnalul general.
/// </summary>
public sealed class JournalClassificationView : ReportViewBase<JournalClassificationView.Row>
{
    public sealed record Row(string Journal, string Type, string Count, string Series, string FirstNumber, string LastNumber, string Period, string Reason, bool IsTotal, string JournalKey);

    public JournalClassificationView(Workspace ws) : base(ws, new DateOnly(1990, 1, 1), new DateOnly(ws.Services.Session.WorkingDate.Year, 12, 31))
    {
        Title = $"Clasificarea documentelor pe jurnale — {ws.Services.Session.CompanyName}";
        AddGenerateButton();
        Grid.Columns.Add(Col("Jurnalul", nameof(Row.Journal), 150));
        Grid.Columns.Add(Col("Tipul documentului", nameof(Row.Type), 260));
        Grid.Columns.Add(Col("Documente", nameof(Row.Count), 80, true));
        Grid.Columns.Add(Col("Serii", nameof(Row.Series), 160));
        Grid.Columns.Add(Col("Primul număr", nameof(Row.FirstNumber), 110));
        Grid.Columns.Add(Col("Ultimul număr", nameof(Row.LastNumber), 110));
        Grid.Columns.Add(Col("Perioada", nameof(Row.Period), 160));
        Grid.Columns.Add(Col("Motivul (neclasificate)", nameof(Row.Reason), 0, minWidth: 200));
    }

    public override Size DefaultSize => new(1150, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var docs = await Ws.Services.Documents.ListAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate, null);
        var order = JournalDef.All.Select(j => j.Key).ToList();
        var rows = new List<Row>();
        foreach (var j in docs.GroupBy(d => d.Journal).OrderBy(g => order.IndexOf(g.Key)))
        {
            foreach (var t in j.GroupBy(d => d.TypeName).OrderByDescending(g => g.Count()))
            {
                var series = t.Select(d => d.Series).Where(x => x.Length > 0).GroupBy(x => x).OrderByDescending(g => g.Count())
                    .Select(g => $"{g.Key} ({g.Count()})").ToList();
                var byNo = t.OrderBy(d => d.DocDate).ThenBy(d => d.Number).ToList();
                rows.Add(new Row(Journals.NameOf(j.Key), t.Key, t.Count().ToString(), series.Count == 0 ? "—" : string.Join(", ", series.Take(4)) + (series.Count > 4 ? $" … (+{series.Count - 4})" : ""),
                    byNo.First().Number, byNo.Last().Number, $"{Fmt.Date(byNo.First().DocDate)} – {Fmt.Date(byNo.Last().DocDate)}",
                    string.Join("; ", t.Select(d => d.ClassifyReason).Where(x => x is not null).Distinct()), false, j.Key));
            }
            rows.Add(new Row(Journals.NameOf(j.Key), "Total jurnal", j.Count().ToString(), "", "", "", "", "", true, j.Key));
        }
        var specialized = docs.Count(d => d.Journal != Journals.Unclassified);
        var unclassified = docs.Count - specialized;
        var distinct = docs.Select(d => d.Id).Distinct().Count();
        rows.Add(new Row("Jurnalul general", "Toate documentele", docs.Count.ToString(), "", "", "", "", "", true, "general"));
        ReportFooter = $"Jurnalul general: {docs.Count} documente = {specialized} repartizate în jurnalele specializate + {unclassified} neclasificate" +
                       (distinct == docs.Count ? "; fiecare document apare o singură dată ✓" : $"; ATENȚIE: {docs.Count - distinct} dubluri");
        return rows;
    }

    /// <summary>Dublu-clic pe un rând: deschide jurnalul respectiv.</summary>
    protected override Task EditAsync(Row r)
    {
        if (JournalDef.All.FirstOrDefault(j => j.Key == r.JournalKey) is { } def)
            Ws.Host.Open(new DocumentJournalView(Ws, def));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Service → Duplicate în nomenclatoare (D-093): parteneri cu același cod fiscal / aceeași denumire normalizată / același IBAN
/// și articole cu aceeași denumire sau același cod. Raportul doar arată grupurile (primul rând = elementul propus ca principal,
/// cel mai folosit); dublu-clic deschide fișa elementului. Nimic nu se unește sau se șterge automat.
/// </summary>
public sealed class DuplicateAuditView : ReportViewBase<DuplicateAuditView.Row>
{
    public sealed record Row(string Catalog, string Kind, string Key, string Code, string Name, string FiscalCode, string Iban, string Documents, string Verdict,
        bool IsHeader, Guid? Id, string KindCode);

    public DuplicateAuditView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Duplicate în nomenclatoare — {ws.Services.Session.CompanyName}";
        From.IsVisible = To.IsVisible = false;
        foreach (var t in Toolbar.Children.OfType<TextBlock>().ToList()) t.IsVisible = false;
        AddGenerateButton();
        Grid.Columns.Add(Col("Nomenclatorul", nameof(Row.Catalog), 110));
        Grid.Columns.Add(Col("Tipul", nameof(Row.Kind), 190));
        Grid.Columns.Add(Col("Cheia comună", nameof(Row.Key), 200));
        Grid.Columns.Add(Col("Cod", nameof(Row.Code), 80));
        Grid.Columns.Add(Col("Denumirea", nameof(Row.Name), 240));
        Grid.Columns.Add(Col("Cod fiscal / cod articol", nameof(Row.FiscalCode), 130));
        Grid.Columns.Add(Col("IBAN", nameof(Row.Iban), 200));
        Grid.Columns.Add(Col("Documente", nameof(Row.Documents), 80, true));
        Grid.Columns.Add(Col("Ce înseamnă", nameof(Row.Verdict), 0, minWidth: 260));
    }

    public override Size DefaultSize => new(1250, 560);
    protected override string? RowClass(Row r) => r.IsHeader ? "total" : null;
    protected override string? PrintSubtitle => Ws.Services.Session.CompanyName;

    private static string KindName(string k) => k switch
    {
        "same_fiscal_code" => "Același cod fiscal",
        "same_name" => "Aceeași denumire",
        "same_name_other_code" => "Aceeași denumire, alt cod fiscal",
        "same_iban" => "Același IBAN",
        "item_same_name" => "Aceeași denumire",
        "item_same_code" => "Același cod",
        _ => k,
    };

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var groups = await Ws.Services.Duplicates.AuditAsync(Ws.Services.Session.RequireCompany());
        var rows = new List<Row>();
        foreach (var g in groups)
        {
            var cat = g.Catalog switch { "counterparty" => "Parteneri", "material" => "Materiale", _ => "Mărfuri și servicii" };
            rows.Add(new Row(cat, KindName(g.Kind), g.Key, "", $"{g.Members.Count} elemente", "", "", "", g.Verdict, true, null, g.Catalog));
            var first = true;
            foreach (var m in g.Members)
            {
                rows.Add(new Row("", first ? "principal propus" : "", "", m.Code, m.Name, m.FiscalCode ?? "", m.Iban ?? "", m.Documents.ToString(), "", false, m.Id, g.Catalog));
                first = false;
            }
        }
        var parties = groups.Count(g => g.Catalog == "counterparty");
        ReportFooter = groups.Count == 0
            ? "Nu s-au găsit duplicate."
            : $"{groups.Count} grupuri: {parties} la parteneri, {groups.Count - parties} la articole. Nimic nu s-a modificat; unificarea se decide de contabil.";
        return rows;
    }

    /// <summary>Dublu-clic: fișa elementului din nomenclator.</summary>
    protected override async Task EditAsync(Row r)
    {
        if (r.Id is not { } id) return;
        var item = await Ws.Services.Catalogs.GetAsync(Ws.Services.Session.RequireCompany(), r.KindCode, id);
        if (!Ws.Host.TryActivate("catalog:" + id))
            Ws.Host.Open(new CatalogFormView(Ws, CE.Platform.Catalogs.CatalogRegistry.Get(r.KindCode), item), "catalog:" + id);
    }
}
