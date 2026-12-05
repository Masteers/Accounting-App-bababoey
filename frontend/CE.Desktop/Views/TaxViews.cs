using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Tax;

namespace CE.Desktop.Views;

/// <summary>Rapoarte → Declarații fiscale: toate declarațiile firmei (versiuni, stări), generare, deschidere, calendar.</summary>
public sealed class TaxDeclarationListView : ListViewBase<TaxDeclarationListView.Row>
{
    public sealed record Row(DeclarationListItem Item, string Form, string Period, string Version, string Status, string Kind, string Generated, string Issues, string Ref)
    {
        public Guid Id => Item.Id;
    }

    private readonly Workspace _ws;

    public TaxDeclarationListView(Workspace ws)
    {
        _ws = ws;
        Title = $"Declarații fiscale — {ws.Services.Session.CompanyName}";
        var s = ws.Services.Session;
        if (s.Can(Permissions.GenerateDeclarations))
        {
            var add = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { Icons.Get("new"), new TextBlock { Text = "Declarație nouă ▾", VerticalAlignment = VerticalAlignment.Center } } },
                Classes = { "tool" }, Focusable = false };
            var menu = new MenuFlyout();
            foreach (var f in TaxForms.All)
            {
                var form = f;
                var mi = new MenuItem { Header = $"{f.Code} — {f.Title}" + (f.Implemented ? "" : "  (neimplementat)") };
                mi.Click += (_, _) => _ = RunAsync(() => NewAsync(form));
                menu.Items.Add(mi);
            }
            add.Flyout = menu;
            Toolbar.Children.Add(add);
        }
        Toolbar.Children.Add(FormBuilder.IconButton("edit", "Deschide declarația (Enter)", () => _ = ExecuteAsync(Cmd.Edit)));
        Toolbar.Children.Add(FormBuilder.IconButton("refresh", "Actualizează (F5)", () => _ = ExecuteAsync(Cmd.Refresh)));
        Toolbar.Children.Add(FormBuilder.IconButton("print", "Tipărește lista", () => _ = ExecuteAsync(Cmd.Print)));
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
        Toolbar.Children.Add(FormBuilder.Tool("calendar", "Calendar fiscal", "Termenele și declarațiile așteptate ale firmei", () => _ws.Host.Open(new TaxCalendarView(_ws), "tax-calendar:" + s.CompanyId)));
        Toolbar.Children.Add(FormBuilder.Tool("help", "Formularele oficiale (SFS)", "Deschide pagina oficială a formularelor SFS în browser",
            () => OpenUrl("https://sfs.md/ro/formular/persoane_juridice")));
        Grid.Columns.Add(Col("Formularul", nameof(Row.Form), 80));
        Grid.Columns.Add(Col("Perioada", nameof(Row.Period), 90));
        Grid.Columns.Add(Col("Vers.", nameof(Row.Version), 45, true));
        Grid.Columns.Add(Col("Tipul", nameof(Row.Kind), 80));
        Grid.Columns.Add(Col("Starea", nameof(Row.Status), 220));
        Grid.Columns.Add(Col("Generată", nameof(Row.Generated), 120));
        Grid.Columns.Add(Col("Verificări", nameof(Row.Issues), 150));
        Grid.Columns.Add(Col("Referința SFS", nameof(Row.Ref), 0, minWidth: 140));
        ws.DocumentsChanged += async (_, _) => await RunAsync(ReloadAsync);
    }

    public override Size DefaultSize => new(980, 480);
    protected override bool CanEdit => false;
    protected override Func<Row, object>? KeyOf => r => r.Id;

    internal static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* fără browser implicit */ }
    }

    internal static string PeriodText(string form, DateOnly start, DateOnly end)
    {
        var f = TaxForms.Get(form);
        if (f.EventBased) return start == end ? start.ToString("dd.MM.yyyy") : $"{start:dd.MM}–{end:dd.MM.yyyy}";
        return f.Monthly ? start.ToString("MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : start.Year.ToString();
    }

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        var list = await _ws.Services.Tax.ListAsync(_ws.Services.Session.RequireCompany());
        return list.Select(d => new Row(d, d.FormCode, PeriodText(d.FormCode, d.PeriodStart, d.PeriodEnd), d.Version.ToString(), DeclarationStatus.NameOf(d.Status),
            d.Kind == "correction" ? "corectare" : "primară", d.GeneratedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
            d.Blocking > 0 ? $"✖ {d.Blocking} erori, {d.Warnings} avert." : d.Warnings > 0 ? $"⚠ {d.Warnings} avertismente" : "✔ fără probleme", d.SubmissionRef ?? "")).ToList();
    }

    protected override Task EditAsync(Row r) => TaxDeclarationView.OpenAsync(_ws, r.Id);

    /// <summary>Declarație nouă: perioada (luna de lucru precedentă pentru formularele lunare, anul precedent pentru cele anuale).</summary>
    private async Task NewAsync(TaxFormDef form)
    {
        if (!form.Implemented) { await Dialogs.InfoAsync(OwnerWindow, $"{form.Code}: {form.NotImplementedReason}\n\nFormularele oficiale: sfs.md → Formulare → Persoane juridice."); return; }
        var wd = _ws.Services.Session.WorkingDate;
        if (form.EventBased)
        {
            var range = await Dialogs.PromptAsync(OwnerWindow, $"{form.Code} — intervalul evenimentelor",
                "Data (ZZ.LL.AAAA) sau intervalul (ZZ.LL.AAAA-ZZ.LL.AAAA) al angajărilor / eliberărilor / concediilor:", wd.ToString("dd.MM.yyyy"));
            if (string.IsNullOrWhiteSpace(range)) return;
            var parts = range.Split('-', StringSplitOptions.TrimEntries);
            if (parts.Length is < 1 or > 2 || Irm19.ParseDate(parts[0]) is not { } from || Irm19.ParseDate(parts[^1]) is not { } to || to < from)
            { await Dialogs.ErrorAsync(OwnerWindow, "Intervalul nu este valid."); return; }
            var ev = await _ws.Services.Tax.GenerateAsync(_ws.Services.Session.RequireCompany(), form.Code, from, periodEnd: to);
            await ReloadAsync();
            _ws.Host.Open(new TaxDeclarationView(_ws, ev), "tax:" + ev.Id);
            return;
        }
        var def = form.Monthly ? new DateOnly(wd.Year, wd.Month, 1).AddMonths(-1).ToString("MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) : (wd.Year - 1).ToString();
        var text = await Dialogs.PromptAsync(OwnerWindow, $"{form.Code} — perioada fiscală", form.Monthly ? "Perioada (LL/AAAA):" : "Anul (AAAA):", def);
        if (string.IsNullOrWhiteSpace(text)) return;
        DateOnly start;
        if (form.Monthly && DateOnly.TryParseExact("01/" + text.Trim(), "dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var m)) start = m;
        else if (!form.Monthly && int.TryParse(text.Trim(), out var y) && y is > 1990 and < 2100) start = new DateOnly(y, 1, 1);
        else { await Dialogs.ErrorAsync(OwnerWindow, "Perioada nu este validă."); return; }
        var d = await _ws.Services.Tax.GenerateAsync(_ws.Services.Session.RequireCompany(), form.Code, start);
        await ReloadAsync();
        _ws.Host.Open(new TaxDeclarationView(_ws, d), "tax:" + d.Id);
    }
}

/// <summary>
/// Fereastra unei declarații: antet (firma, codul fiscal, formularul, perioada, versiunea, starea), boxele formularului oficial
/// (cu valoarea din perioada precedentă), anexele, verificările; acțiuni: recalculare, salvare, verificare, stări, sursa sumei, tipar, export.
/// </summary>
public sealed class TaxDeclarationView : MdiView
{
    public sealed class BoxRow(string code, string label, BoxKind kind, string value, string previous, string source, bool editable)
    {
        public string Code { get; } = code;
        public string Label { get; } = label;
        public string Kind { get; } = kind switch { BoxKind.Computed => "din contabilitate", BoxKind.Formula => "formulă", _ => "manual" };
        public string Value { get; set; } = value;
        public string Previous { get; } = previous;
        public string Source { get; } = source;
        public bool Editable { get; } = editable;
    }

    private readonly Workspace _ws;
    private TaxDeclaration _d;
    private TaxDeclaration? _prev;
    private readonly TextBlock _head = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) };
    private readonly TextBlock _status = new() { Classes = { "docTitle" }, Margin = new Thickness(4, 0) };
    private readonly DataGrid _boxes = NewBoxGrid();
    private readonly List<DataGrid> _sectionGrids = [];
    private static DataGrid NewBoxGrid() => new() { AutoGenerateColumns = false, IsReadOnly = false, SelectionMode = DataGridSelectionMode.Single, CanUserSortColumns = false };
    private IEnumerable<DataGrid> BoxGrids => _sectionGrids.Prepend(_boxes);
    private readonly TabControl _tabs = new();
    private readonly ListBox _issues = new() { Height = 110 };
    private readonly TextBox _note = new() { Watermark = "Notă internă" };

    public static async Task OpenAsync(Workspace ws, Guid id)
    {
        if (ws.Host.TryActivate("tax:" + id)) return;
        ws.Host.Open(new TaxDeclarationView(ws, await ws.Services.Tax.GetAsync(ws.Services.Session.RequireCompany(), id)), "tax:" + id);
    }

    public TaxDeclarationView(Workspace ws, TaxDeclaration d)
    {
        _ws = ws;
        _d = d;
        var s = ws.Services.Session;
        var bar = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
        Button B(string icon, string text, string tip, Func<Task> a) { var b = FormBuilder.Tool(icon, text, tip, () => _ = Guard(a)); bar.Children.Add(b); return b; }
        B("refresh", "Recalculează", "Generează o versiune nouă din datele contabile actuale (valorile manuale se păstrează)", RecalculateAsync);
        B("post", "Verifică", "Validare internă (erori blocante și avertismente)", ValidateAsync);
        B("find", "Arată sursa sumei", "Documentele din care provine valoarea boxei selectate", ShowSourceAsync);
        bar.Children.Add(FormBuilder.ToolSeparator());
        B("print", "Tipărește / PDF", "Forma de tipar a declarației", PrintAsync);
        B("export", "Export CSV", "Valorile boxelor și anexele, pentru verificare sau transcriere în sistemul oficial", ExportAsync);
        bar.Children.Add(FormBuilder.ToolSeparator());
        B("lock", "Pregătită", "Marchează declarația validată ca pregătită pentru transmitere", () => StatusAsync(DeclarationStatus.Ready));
        B("unlock", "Transmisă…", "Notează transmiterea făcută în sistemul SFS (cere referința primită)", () => StatusAsync(DeclarationStatus.Submitted));
        B("post", "Acceptată…", "Notează acceptarea de către SFS", () => StatusAsync(DeclarationStatus.Accepted));
        B("delete", "Respinsă…", "Notează respingerea de către SFS", () => StatusAsync(DeclarationStatus.Rejected));
        B("storno", "Corectare", "Declarație de corectare pentru aceeași perioadă (după transmitere)", CorrectionAsync);
        B("help", "Portal SFS", "Deschide portalul oficial (autentificare cu datele dumneavoastră)", () => { TaxDeclarationListView.OpenUrl("https://raportare.gov.md/"); return Task.CompletedTask; });

        ConfigureBoxGrid(_boxes);

        var save = new Button { Content = "Salvează valorile", IsEnabled = s.Can(Permissions.GenerateDeclarations) };
        save.Click += (_, _) => _ = Guard(SaveManualAsync);
        var close = new Button { Content = "Închide" };
        close.Click += (_, _) => Close();
        var bottom = new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "Verificări (✖ = eroare blocantă, ⚠ = avertisment):", FontWeight = FontWeight.Bold, Margin = new Thickness(4, 4, 4, 2) },
                _issues,
                new DockPanel { Margin = new Thickness(4, 4, 4, 0), Children = { new TextBlock { Text = "Notă:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }, _note } },
                FormBuilder.Buttons(save, close),
            },
        };
        var top = new StackPanel { Children = { bar, new DockPanel { Children = { _status, _head } } } };
        DockPanel.SetDock(_status, Dock.Right);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(_tabs);
        Content = root;
        Fill();
    }

    /// <summary>Coloanele grilei de boxe (formularul principal și fiecare anexă cu rânduri fixe).</summary>
    private void ConfigureBoxGrid(DataGrid g)
    {
        g.Columns.Add(new DataGridTextColumn { Header = "Boxa / rândul", Binding = new Avalonia.Data.Binding("Code"), Width = new DataGridLength(g == _boxes ? 70 : 105), IsReadOnly = true });
        g.Columns.Add(new DataGridTextColumn { Header = "Indicatorul", Binding = new Avalonia.Data.Binding("Label"), Width = new DataGridLength(1, DataGridLengthUnitType.Star), IsReadOnly = true });
        var val = new DataGridTextColumn { Header = "Valoarea (lei)", Binding = new Avalonia.Data.Binding("Value") { Mode = Avalonia.Data.BindingMode.TwoWay }, Width = new DataGridLength(120) };
        val.CellStyleClasses.Add("num");
        g.Columns.Add(val);
        var prev = new DataGridTextColumn { Header = "Perioada precedentă", Binding = new Avalonia.Data.Binding("Previous"), Width = new DataGridLength(120), IsReadOnly = true };
        prev.CellStyleClasses.Add("num");
        g.Columns.Add(prev);
        g.Columns.Add(new DataGridTextColumn { Header = "Tipul", Binding = new Avalonia.Data.Binding("Kind"), Width = new DataGridLength(110), IsReadOnly = true });
        g.Columns.Add(new DataGridTextColumn { Header = "Sursa", Binding = new Avalonia.Data.Binding("Source"), Width = new DataGridLength(260), IsReadOnly = true });
        g.BeginningEdit += (_, e) => { if (e.Row.DataContext is BoxRow { Editable: false }) e.Cancel = true; };
        g.DoubleTapped += (_, _) => _ = Guard(ShowSourceAsync);
    }

    /// <summary>Ordinea filelor anexelor ca în formular (1D, 1.1D, 2D, 2.1D, …), nu ordinea de calcul.</summary>
    private static decimal SectionOrder(string section) =>
        decimal.TryParse(section.Replace("Anexa ", "").Replace("D", ""), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 999;

    public override Size DefaultSize => new(1120, 700);
    public TaxDeclaration Declaration => _d;

    public override void OnOpened() => _ = Guard(async () =>
    {
        _prev = await _ws.Services.Tax.PreviousAsync(_d.CompanyId, _d.FormCode, _d.PeriodStart);
        Fill();
    });

    private bool Editable => _d.Status is DeclarationStatus.Draft or DeclarationStatus.Generated or DeclarationStatus.Validated
                             && _ws.Services.Session.Can(Permissions.GenerateDeclarations);

    private void Fill()
    {
        var form = TaxForms.Get(_d.FormCode);
        Title = $"{_d.FormCode} — {TaxDeclarationListView.PeriodText(_d.FormCode, _d.PeriodStart, _d.PeriodEnd)} (versiunea {_d.Version})";
        _ = FillHeadAsync(form);
        _status.Text = DeclarationStatus.NameOf(_d.Status) + (_d.SubmissionRef is { } r ? $" — {r}" : "");
        BoxRow Row(BoxDef b) => new(b.Code, b.Label, b.Kind, Fmt.MoneyZero(_d[b.Code]),
            _prev is null ? "" : Fmt.MoneyZero(_prev[b.Code]), _d.Boxes.GetValueOrDefault(b.Code)?.Source ?? b.Hint ?? "", b.Kind == BoxKind.Manual && Editable);
        _boxes.ItemsSource = form.Boxes.Where(b => b.Section is null).Select(Row).ToList();
        var tabs = new List<TabItem>();
        if (form.Boxes.Count > 0) tabs.Add(new TabItem { Header = "Formularul", Content = _boxes });
        // anexele cu rânduri fixe (VEN12 1D, 1.1D, 2D, 2.1D, 7D): câte o filă, în ordinea formularului
        _sectionGrids.Clear();
        var annexTabs = new List<(decimal Order, TabItem Tab)>();
        foreach (var sec in form.Boxes.Where(b => b.Section is not null).GroupBy(b => b.Section!))
        {
            var g = NewBoxGrid();
            ConfigureBoxGrid(g);
            g.ItemsSource = sec.Select(Row).ToList();
            _sectionGrids.Add(g);
            annexTabs.Add((SectionOrder(sec.Key), new TabItem { Header = sec.Key, Content = g }));
        }
        // anexele cu rânduri completate în program (VEN12 4D, 6D, 10D): fila apare și când anexa este goală
        foreach (var a in RowAnnexes.For(_d.FormCode))
        {
            var rows = _d.Annexes.GetValueOrDefault(a.Name) ?? [];
            annexTabs.Add((SectionOrder(a.Tab), new TabItem { Header = $"{a.Tab} ({rows.Count})", Content = RowAnnexTab(a, rows) }));
        }
        tabs.AddRange(annexTabs.OrderBy(x => x.Order).Select(x => x.Tab));   // ordinea formularului: 1D, 1.1D, 2D, 2.1D, 4D, 6D, 7D, 8D, 10D
        foreach (var (name, rows) in _d.Annexes)
        {
            if (RowAnnexes.Get(_d.FormCode, name) is not null) continue;
            if (name == Irm19.Annex) { tabs.Add(new TabItem { Header = $"Înscrierile IRM19 ({rows.Count})", Content = Irm19Tab(rows) }); continue; }
            // coloanele se leagă prin poziție: numele coloanelor oficiale pot conține virgule sau paranteze
            var keys = TaxForms.ColumnsOf(name, rows);
            var g = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true,
                ItemsSource = rows.Select(r => new Irm19Row(r, [.. keys.Select(k => r.GetValueOrDefault(k) ?? "")])).ToList(),
            };
            for (var i = 0; i < keys.Length; i++)
            {
                var key = keys[i];
                var c = new DataGridTextColumn { Header = key, Binding = new Avalonia.Data.Binding($"Cells[{i}]"), Width = DataGridLength.Auto };
                if (key.StartsWith("Valoarea") || key.StartsWith("Suma") || key.StartsWith("Baza") || key.StartsWith("Contribuția") || key.StartsWith("Indemniza")
                    || (name == Ials21.Annex && Array.IndexOf(Ials21.Columns, key) is >= 7 or 5 && key != Ials21.Country)
                    || key is Isapti17.Income or Isapti17.Months) c.CellStyleClasses.Add("num");
                g.Columns.Add(c);
            }
            g.DoubleTapped += (_, _) =>
            {
                if ((g.SelectedItem as Irm19Row)?.Source is { } r && r.TryGetValue("@doc", out var id) && Guid.TryParse(id, out var doc))
                    _ = Guard(() => DocumentForms.OpenAsync(_ws, doc));
            };
            tabs.Add(new TabItem { Header = name.StartsWith("IALS21") || name.StartsWith("ISAPTI17") || name.StartsWith("Anexă") ? $"{name} ({rows.Count})" : $"{name.Split(' ')[0]} {name.Split(' ').ElementAtOrDefault(1)} ({rows.Count})", Content = g });
        }
        _tabs.ItemsSource = tabs;
        _tabs.SelectedIndex = 0;
        _issues.ItemsSource = _d.Issues.Count == 0 ? new[] { "✔ Nu au fost găsite probleme." } : _d.Issues.Select(i => (i.Blocking ? "✖ " : "⚠ ") + i.Text).ToArray();
        _note.Text = _d.Note;
        _note.IsReadOnly = !Editable;
    }

    /// <summary>Fila înscrierilor IRM19: tabelul col.1–12; înscrierile manuale se adaugă / modifică / șterg aici (cele din fișe — din fișa angajatului).</summary>
    private Control Irm19Tab(List<Dictionary<string, string>> rows)
    {
        // cheile conțin paranteze („col.1”), deci coloanele se leagă prin poziție, nu prin indexatorul dicționarului
        var keys = Irm19.Columns.Append(Irm19.SourceKey).ToArray();
        var g = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
            ItemsSource = rows.Select(r => new Irm19Row(r, [.. keys.Select(k => r.GetValueOrDefault(k) ?? "")])).ToList(),
        };
        for (var i = 0; i < keys.Length; i++)
            g.Columns.Add(new DataGridTextColumn { Header = i < Irm19.Columns.Length ? keys[i] : "Sursa", Binding = new Avalonia.Data.Binding($"Cells[{i}]"), Width = DataGridLength.Auto });
        async Task EditAsync()
        {
            if ((g.SelectedItem as Irm19Row)?.Source is not { } r) { await Dialogs.InfoAsync(OwnerWindow, "Selectați o înscriere."); return; }
            if (r.GetValueOrDefault(Irm19.ManualKey) == "1") { await EditManualAsync(r); return; }
            if (Guid.TryParse(r.GetValueOrDefault(Irm19.EmployeeKey), out var emp))
            {
                var item = await _ws.Services.Catalogs.GetAsync(_d.CompanyId, "employee", emp);
                if (!_ws.Host.TryActivate("catalog:" + emp))
                    _ws.Host.Open(new CatalogFormView(_ws, CE.Platform.Catalogs.CatalogRegistry.Get("employee"), item), "catalog:" + emp);
                await Dialogs.InfoAsync(OwnerWindow, "Înscrierea provine din fișa angajatului. După corectarea fișei apăsați „Recalculează”.");
            }
        }
        g.DoubleTapped += (_, _) => _ = Guard(EditAsync);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 3) };
        Button B(string icon, string text, string tip, Func<Task> a)
        {
            var b = FormBuilder.Tool(icon, text, tip, () => _ = Guard(a));
            b.IsEnabled = Editable;
            bar.Children.Add(b);
            return b;
        }
        B("new", "Adaugă înscriere", "Concediu de îngrijire a copilului / paternal, suspendare, alte modificări ale raporturilor de muncă", () => EditManualAsync(null));
        B("edit", "Modifică", "Modifică înscrierea manuală selectată (sau deschide fișa angajatului)", EditAsync);
        B("delete", "Șterge înscrierea", "Șterge înscrierea manuală selectată", async () =>
        {
            if ((g.SelectedItem as Irm19Row)?.Source is not { } r || r.GetValueOrDefault(Irm19.ManualKey) != "1")
            { await Dialogs.InfoAsync(OwnerWindow, "Se șterg doar înscrierile introduse manual; celelalte provin din fișele angajaților."); return; }
            if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Ștergeți înscrierea {r[Irm19.Nr]} ({r[Irm19.Name]})?")) return;
            await SaveManualRowsAsync(ManualRows().Where(x => !ReferenceEquals(x, r)));
        });
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(g);
        return dock;
    }

    public sealed record Irm19Row(Dictionary<string, string> Source, string[] Cells);

    /// <summary>Fila unei anexe cu rânduri (VEN12 4D, 6D, 10D): tabelul, rândul TOTAL și butoanele de adăugare / modificare / ștergere.</summary>
    private Control RowAnnexTab(RowAnnexDef a, List<Dictionary<string, string>> rows)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string Cell(Dictionary<string, string> r, string k) =>
            a.IsNumeric(k) && decimal.TryParse(r.GetValueOrDefault(k), System.Globalization.NumberStyles.Number, inv, out var v) ? Fmt.MoneyZero(v) : r.GetValueOrDefault(k) ?? "";
        var items = rows.Select(r => new Irm19Row(r, [.. a.Columns.Select(k => Cell(r, k))])).ToList();
        if (rows.Count > 0)   // rândul TOTAL al formularului: doar coloanele de sume (procentele nu se adună)
            items.Add(new Irm19Row([], [.. a.Columns.Select((k, i) => i == 0 ? "TOTAL"
                : a.IsNumeric(k) && k != RowAnnexes.C6Pct ? Fmt.MoneyZero(RowAnnexes.Total(rows, k)) : "")]));
        var g = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, ItemsSource = items };
        for (var i = 0; i < a.Columns.Length; i++)
        {
            var c = new DataGridTextColumn { Header = a.Columns[i], Binding = new Avalonia.Data.Binding($"Cells[{i}]"), Width = DataGridLength.Auto };
            if (a.IsNumeric(a.Columns[i])) c.CellStyleClasses.Add("num");
            g.Columns.Add(c);
        }
        Dictionary<string, string>? Selected() => (g.SelectedItem as Irm19Row)?.Source is { Count: > 0 } r ? r : null;
        async Task SaveAsync(List<Dictionary<string, string>> list) =>
            Reload(await _ws.Services.Tax.SaveAnnexRowsAsync(_d.CompanyId, _d.Id, a.Name, list, _note.Text));
        async Task EditAsync(Dictionary<string, string>? existing)
        {
            if (!Editable) { await Dialogs.InfoAsync(OwnerWindow, $"Declarația este „{DeclarationStatus.NameOf(_d.Status)}” și nu se mai modifică."); return; }
            var row = await RowAnnexDialog.ShowAsync(OwnerWindow, a, existing);
            if (row is null) return;
            var list = rows.ToList();
            var i = existing is null ? -1 : list.FindIndex(x => ReferenceEquals(x, existing));
            if (i >= 0) list[i] = row; else list.Add(row);
            await SaveAsync(list);
        }
        g.DoubleTapped += (_, _) => { if (Selected() is { } r) _ = Guard(() => EditAsync(r)); };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 0, 3) };
        void B(string icon, string text, string tip, Func<Task> act)
        {
            var b = FormBuilder.Tool(icon, text, tip, () => _ = Guard(act));
            b.IsEnabled = Editable;
            bar.Children.Add(b);
        }
        B("new", "Adaugă rând", $"Rând nou în {a.Tab}", () => EditAsync(null));
        B("edit", "Modifică", "Modifică rândul selectat", async () =>
        {
            if (Selected() is { } r) await EditAsync(r); else await Dialogs.InfoAsync(OwnerWindow, "Selectați un rând.");
        });
        B("delete", "Șterge rândul", "Șterge rândul selectat", async () =>
        {
            if (Selected() is not { } r) { await Dialogs.InfoAsync(OwnerWindow, "Selectați un rând."); return; }
            if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Ștergeți rândul {rows.IndexOf(r) + 1} din {a.Tab}?")) return;
            await SaveAsync(rows.Where(x => !ReferenceEquals(x, r)).ToList());
        });
        var note = new TextBlock { Text = a.Note, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4), Opacity = 0.8 };
        var dock = new DockPanel();
        DockPanel.SetDock(note, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(note);
        dock.Children.Add(bar);
        dock.Children.Add(g);
        return dock;
    }

    private List<Dictionary<string, string>> ManualRows() =>
        (_d.Annexes.GetValueOrDefault(Irm19.Annex) ?? []).Where(r => r.GetValueOrDefault(Irm19.ManualKey) == "1").ToList();

    private async Task SaveManualRowsAsync(IEnumerable<Dictionary<string, string>> rows) =>
        Reload(await _ws.Services.Tax.SaveRowsAsync(_d.CompanyId, _d.Id, rows.ToList(), _note.Text));

    private async Task EditManualAsync(Dictionary<string, string>? existing)
    {
        if (!Editable) { await Dialogs.InfoAsync(OwnerWindow, $"Declarația este „{DeclarationStatus.NameOf(_d.Status)}” și nu se mai modifică."); return; }
        var emps = (await _ws.Services.Catalogs.ListAsync(_d.CompanyId, "employee", false)).OrderBy(e => e.Base.Name).ToList();
        var row = await Irm19EntryDialog.ShowAsync(OwnerWindow, emps, existing);
        if (row is null) return;
        var rows = ManualRows();
        var i = existing is null ? -1 : rows.FindIndex(x => ReferenceEquals(x, existing));
        if (i >= 0) rows[i] = row; else rows.Add(row);
        await SaveManualRowsAsync(rows);
    }

    private async Task FillHeadAsync(TaxFormDef form)
    {
        try
        {
            var c = await _ws.Services.Companies.GetAsync(_d.CompanyId);
            var period = TaxDeclarationListView.PeriodText(_d.FormCode, _d.PeriodStart, _d.PeriodEnd);
            string line2;
            if (form.EventBased)
            {
                var contact = string.Join(", ", new[] { c.Phone, c.Email }.Where(x => !string.IsNullOrWhiteSpace(x)));
                var deadline = (_d.Annexes.GetValueOrDefault(Irm19.Annex) ?? []).Select(Irm19.EventDate).OfType<DateOnly>()
                    .Select(Irm19.DeadlineFor).DefaultIfEmpty(form.Deadline(_d.PeriodStart)).Min();
                line2 = $"   Cod CNAS: {c.CnasCode ?? "—"}   SFS: {c.TaxInspectorate ?? "—"}   Contact: {(contact.Length > 0 ? contact : "—")}\n" +
                        $"Evenimentele din {period}   Termen: {deadline:dd.MM.yyyy} ({form.DeadlineText})\n";
            }
            else line2 = (form.Code is "IU17" or "ISAPTI17"
                             ? $"\nCodul rezidentului parcului: {c.ItParkCode ?? "—"}   CAEM: {c.Caem ?? "—"}   CUATM: {c.Cuatm ?? "—"}   SFS: {c.TaxInspectorate ?? "—"}" : "")
                         + $"   Perioada fiscală: {period}   Termen: {form.Deadline(_d.PeriodEnd):dd.MM.yyyy} ({form.DeadlineText})\n";
            _head.Text = $"{form.Title}\nOrganizația: {c.Name}, cod fiscal {c.FiscalCode ?? "—"}" + (c.VatCode is { } v ? $", cod TVA {v}" : "") + line2 +
                         $"Formularul: {form.Version}; {form.LegalAct}\nGenerată la {_d.GeneratedAt.ToLocalTime():dd.MM.yyyy HH:mm} de {_d.GeneratedBy}" +
                         (_d.Kind == "correction" ? "   — DECLARAȚIE DE CORECTARE" : "");
        }
        catch { /* antetul rămâne gol */ }
    }

    private async Task Guard(Func<Task> a)
    {
        try { await a(); }
        catch (ValidationException ex) { await Dialogs.ErrorAsync(OwnerWindow, string.Join("\n", ex.Errors)); }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }

    private void Reload(TaxDeclaration d) { _d = d; Fill(); _ws.NotifyDocumentsChanged(); }

    private async Task SaveManualAsync()
    {
        foreach (var g in BoxGrids) g.CommitEdit();
        if (!Editable) { await Dialogs.InfoAsync(OwnerWindow, $"Declarația este „{DeclarationStatus.NameOf(_d.Status)}” și nu se mai modifică."); return; }
        var manual = new Dictionary<string, decimal>();
        foreach (var r in BoxGrids.SelectMany(g => (IEnumerable<BoxRow>)g.ItemsSource!))
        {
            if (!r.Editable) continue;
            if (Fmt.Parse(r.Value) is not { } v) { await Dialogs.ErrorAsync(OwnerWindow, $"Valoarea boxei {r.Code} nu este un număr."); return; }
            manual[r.Code] = v;
        }
        Reload(await _ws.Services.Tax.SaveManualAsync(_d.CompanyId, _d.Id, manual, _note.Text));
    }

    private async Task RecalculateAsync()
    {
        if (!await Dialogs.ConfirmAsync(OwnerWindow, "Generați o versiune nouă din datele contabile actuale? Versiunea curentă rămâne în istoric, neschimbată.")) return;
        var d = await _ws.Services.Tax.GenerateAsync(_d.CompanyId, _d.FormCode, _d.PeriodStart, periodEnd: _d.PeriodEnd);
        _ws.Host.Open(new TaxDeclarationView(_ws, d), "tax:" + d.Id);
        _ws.NotifyDocumentsChanged();
    }

    private async Task CorrectionAsync()
    {
        if (_d.Status is not (DeclarationStatus.Submitted or DeclarationStatus.Accepted or DeclarationStatus.Rejected))
        { await Dialogs.InfoAsync(OwnerWindow, "Corectarea se face pentru o declarație transmisă. Până la transmitere folosiți „Recalculează”."); return; }
        if (!await Dialogs.ConfirmAsync(OwnerWindow, "Generați o declarație de corectare pentru aceeași perioadă? Declarația transmisă va fi marcată „înlocuită”.")) return;
        var d = await _ws.Services.Tax.GenerateAsync(_d.CompanyId, _d.FormCode, _d.PeriodStart, correction: true, periodEnd: _d.PeriodEnd);
        _ws.Host.Open(new TaxDeclarationView(_ws, d), "tax:" + d.Id);
        _ws.NotifyDocumentsChanged();
    }

    private async Task ValidateAsync()
    {
        var d = await _ws.Services.Tax.ValidateAsync(_d.CompanyId, _d.Id);
        Reload(d);
        await Dialogs.InfoAsync(OwnerWindow, d.HasBlocking ? "Declarația are erori blocante (✖). Corectați datele și verificați din nou." : "Declarația este validată intern.");
    }

    private async Task StatusAsync(string status)
    {
        string? reference = null;
        if (status is DeclarationStatus.Submitted or DeclarationStatus.Accepted or DeclarationStatus.Rejected)
        {
            reference = await Dialogs.PromptAsync(OwnerWindow, DeclarationStatus.NameOf(status),
                "Programul nu transmite declarația. După transmiterea în sistemul oficial SFS, introduceți referința primită (număr de înregistrare / confirmare):", _d.SubmissionRef);
            if (string.IsNullOrWhiteSpace(reference)) return;
        }
        Reload(await _ws.Services.Tax.SetStatusAsync(_d.CompanyId, _d.Id, status, reference));
    }

    /// <summary>„Показать источник суммы”: documentele din care provine valoarea boxei selectate.</summary>
    private async Task ShowSourceAsync()
    {
        if (_d.FormCode == "IRM19")
        {
            await Dialogs.InfoAsync(OwnerWindow, "Înscrierile IRM19 provin din fișele angajaților (data angajării / eliberării, codurile IRM19) sau sunt introduse manual. Dublu-clic pe o înscriere deschide fișa angajatului sau înscrierea manuală.");
            return;
        }
        if (((_tabs.SelectedContent as DataGrid) ?? _boxes).SelectedItem is not BoxRow r) { await Dialogs.InfoAsync(OwnerWindow, "Selectați o boxă."); return; }
        var box = _d.Boxes.GetValueOrDefault(r.Code);
        if (box is { Documents.Count: > 0 })
        {
            _ws.Host.Open(new SourceDocumentsView(_ws, $"{_d.FormCode} boxa {r.Code} — sursa sumei", _d.PeriodStart, _d.PeriodEnd, box.Documents));
            return;
        }
        if (_d.FormCode == "VEN12" && r.Code is "0101" or "0102")
        {
            _ws.Host.Open(new TrialBalanceView(_ws));
            await Dialogs.InfoAsync(OwnerWindow, $"Suma provine din rulajele claselor 6 și 7 pe {_d.PeriodStart.Year}: în balanța de verificare alegeți perioada 01.01–31.12.{_d.PeriodStart.Year}.");
            return;
        }
        await Dialogs.InfoAsync(OwnerWindow, $"Boxa {r.Code}: {box?.Source ?? r.Source}");
    }

    private Task PrintAsync()
    {
        var form = TaxForms.Get(_d.FormCode);
        var doc = new PrintDoc
        {
            Title = $"{form.Title}", Subtitle = $"Perioada {TaxDeclarationListView.PeriodText(_d.FormCode, _d.PeriodStart, _d.PeriodEnd)} — versiunea {_d.Version}" +
                                               (_d.Kind == "correction" ? " (corectare)" : "") + " — document de lucru, nu formularul transmis",
        };
        doc.Info.Add(("Formularul oficial:", $"{form.Version}; {form.LegalAct}"));
        doc.Info.Add(("Starea:", DeclarationStatus.NameOf(_d.Status) + (_d.SubmissionRef is { } r ? $" — {r}" : "")));
        if (_d.FormCode == "IRM19")
        {
            doc.Landscape = true;
            var t19 = new PrintTable
            {
                Headers = ["1", "2 Numele, prenumele", "3 IDNP", "4 CPAS", "5 Categ.", "6 De la", "7 Până la", "8 Cod rap.", "9 Motiv", "10 Data", "11 Funcția", "12 Data"],
                Weights = [25, 150, 85, 85, 40, 62, 62, 40, 40, 62, 55, 62], Numeric = new bool[12],
            };
            foreach (var ir in _d.Annexes.GetValueOrDefault(Irm19.Annex) ?? []) t19.Rows.Add([.. Irm19.Columns.Take(12).Select(k => ir.GetValueOrDefault(k) ?? "")]);
            doc.Table = t19;
            doc.Notes.Add("Clasificatoarele: col.5 — anexa nr.9, col.8 — anexa nr.7, col.9 — anexa nr.8 la Ordinul MF nr.126/2017.");
        }
        else
        {
            var t = new PrintTable { Headers = ["Boxa", "Indicatorul", "Valoarea (lei)"], Weights = [50, 420, 100], Numeric = [false, false, true] };
            foreach (var b in form.Boxes.Where(b => b.Section is null)) t.Rows.Add([b.Code, b.Label, Fmt.MoneyZero(_d[b.Code])]);
            // anexele cu rânduri fixe: doar rândurile completate (valoare ≠ 0)
            foreach (var sec in form.Boxes.Where(b => b.Section is not null).GroupBy(b => b.Section!).OrderBy(g => SectionOrder(g.Key)))
            {
                var filled = sec.Where(b => _d[b.Code] != 0).ToList();
                if (filled.Count == 0) { doc.Notes.Add($"{sec.Key}: nu are rânduri completate."); continue; }
                t.Rows.Add(["", sec.Key.ToUpperInvariant() + " (rândurile completate)", ""]);
                foreach (var b in filled) t.Rows.Add([b.Code, b.Label, Fmt.MoneyZero(_d[b.Code])]);
            }
            // anexele cu rânduri (VEN12 4D, 6D, 10D): fiecare rând, coloanele separate prin „|”
            foreach (var a in RowAnnexes.For(_d.FormCode))
            {
                var rows = _d.Annexes.GetValueOrDefault(a.Name) ?? [];
                if (rows.Count == 0) { doc.Notes.Add($"{a.Tab}: nu are rânduri completate."); continue; }
                t.Rows.Add(["", a.Name.ToUpperInvariant() + " — " + string.Join(" | ", a.Columns), ""]);
                foreach (var ar in rows) t.Rows.Add(["", string.Join(" | ", a.Columns.Select(k => ar.GetValueOrDefault(k) ?? "")), ""]);
            }
            doc.Table = t;
            foreach (var (name, rows) in _d.Annexes.Where(x => RowAnnexes.Get(_d.FormCode, x.Key) is null))
                doc.Notes.Add($"{name}: {rows.Count} rânduri (se tipăresc din fila anexei).");
        }
        foreach (var i in _d.Issues) doc.Notes.Add((i.Blocking ? "EROARE: " : "Avertisment: ") + i.Text);
        doc.Signatures.AddRange(_d.FormCode == "IRM19" ? [("Persoana responsabilă", null)] : [("Conducător", null), ("Contabil-șef", null)]);
        _ws.Host.Open(new PrintPreviewView(doc));
        return Task.CompletedTask;
    }

    private async Task ExportAsync()
    {
        var form = TaxForms.Get(_d.FormCode);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{form.Code};{TaxDeclarationListView.PeriodText(_d.FormCode, _d.PeriodStart, _d.PeriodEnd)};versiunea {_d.Version};{DeclarationStatus.NameOf(_d.Status)}");
        sb.AppendLine("Boxa;Indicatorul;Valoarea");
        foreach (var b in form.Boxes) sb.AppendLine($"{b.Code};\"{b.Label.Replace("\"", "\"\"")}\";{_d[b.Code].ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}");
        foreach (var (name, rows) in _d.Annexes)
        {
            sb.AppendLine().AppendLine(name);
            var keys = TaxForms.ColumnsOf(name, rows);
            sb.AppendLine(string.Join(';', keys.Select(k => k.Contains(';') || k.Contains(',') ? $"\"{k}\"" : k)));
            foreach (var r in rows) sb.AppendLine(string.Join(';', keys.Select(k => r.GetValueOrDefault(k) ?? "")));
        }
        var dir = Path.Combine(Path.GetTempPath(), "ContabilitateEnterprise");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{_d.FormCode}_{_d.PeriodStart:yyyyMM}_v{_d.Version}.csv");
        await File.WriteAllTextAsync(path, sb.ToString(), new System.Text.UTF8Encoding(true));
        LastExport = path;
        if (!PrintPreviewView.SuppressPicker)
            await Dialogs.InfoAsync(OwnerWindow, $"Exportat:\n{path}\n\nSFS nu publică o schemă XML pentru acest formular; datele se transcriu în sistemul oficial.");
    }

    public static string? LastExport { get; private set; }
}

/// <summary>Documentele din care provine o sumă (dublu-clic = deschide documentul).</summary>
public sealed class SourceDocumentsView : ListViewBase<DocumentListItem>
{
    private readonly Workspace _ws;
    private readonly DateOnly _from, _to;
    private readonly HashSet<Guid> _ids;

    public SourceDocumentsView(Workspace ws, string title, DateOnly from, DateOnly to, IEnumerable<Guid> ids)
    {
        _ws = ws; _from = from; _to = to; _ids = [.. ids];
        Title = title;
        AddStandardButtons(false);
        Grid.Columns.Add(Col("Data", nameof(DocumentListItem.DocDate), 85));
        Grid.Columns.Add(Col("Numărul", nameof(DocumentListItem.Number), 110));
        Grid.Columns.Add(Col("Documentul", nameof(DocumentListItem.TypeName), 200));
        Grid.Columns.Add(Col("Partener", nameof(DocumentListItem.Partner), 0, minWidth: 180));
        Grid.Columns.Add(Col("Suma", nameof(DocumentListItem.Total), 110, true));
    }

    public override Size DefaultSize => new(820, 400);
    protected override bool CanEdit => false;
    protected override async Task<IReadOnlyList<DocumentListItem>> LoadAsync() =>
        (await _ws.Services.Documents.ListAsync(_ws.Services.Session.RequireCompany(), _from, _to, null)).Where(d => _ids.Contains(d.Id)).ToList();
    protected override Task EditAsync(DocumentListItem d) => DocumentForms.OpenAsync(_ws, d.Id, d.DocType);
}

/// <summary>Calendarul fiscal: declarațiile așteptate ale firmei pe un an, termenele, starea; întârzierile sunt marcate.</summary>
public sealed class TaxCalendarView : ListViewBase<TaxCalendarView.Row>
{
    public sealed record Row(TaxCalendarRow Item, string Deadline, string Form, string Period, string State, string Version, bool Late)
    {
        public string Title => Item.FormTitle;
    }

    private readonly Workspace _ws;
    private readonly NumericUpDown _year = new() { Minimum = 2000, Maximum = 2100, Increment = 1, FormatString = "0", Width = 110 };

    public TaxCalendarView(Workspace ws)
    {
        _ws = ws;
        Title = $"Calendar fiscal — {ws.Services.Session.CompanyName}";
        _year.Value = ws.Services.Session.WorkingDate.Year;
        Toolbar.Children.Add(new TextBlock { Text = "Anul:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0) });
        Toolbar.Children.Add(_year);
        _year.ValueChanged += (_, _) => _ = RunAsync(ReloadAsync);
        Toolbar.Children.Add(FormBuilder.IconButton("refresh", "Actualizează (F5)", () => _ = ExecuteAsync(Cmd.Refresh)));
        Toolbar.Children.Add(FormBuilder.IconButton("print", "Tipărește", () => _ = ExecuteAsync(Cmd.Print)));
        Grid.Columns.Add(Col("Termen", nameof(Row.Deadline), 85));
        Grid.Columns.Add(Col("Formular", nameof(Row.Form), 80));
        Grid.Columns.Add(Col("Perioada", nameof(Row.Period), 80));
        Grid.Columns.Add(Col("Starea", nameof(Row.State), 260));
        Grid.Columns.Add(Col("Vers.", nameof(Row.Version), 45, true));
        Grid.Columns.Add(Col("Declarația", nameof(Row.Title), 0, minWidth: 220));
        Footer.Text = "Termenele se confirmă de contabil (D-071). Dublu-clic: deschide declarația sau o generează.";
    }

    public override Size DefaultSize => new(1000, 520);
    protected override bool CanEdit => false;
    protected override string? RowClass(Row r) => r.Late ? "total" : !r.Item.Implemented ? "deleted" : null;
    protected override string FooterText(IReadOnlyList<Row> items) =>
        $"Declarații: {items.Count}, întârziate: {items.Count(r => r.Late)}. Termenele se confirmă de contabil (D-071). Dublu-clic: deschide sau generează.";

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rows = await _ws.Services.Tax.CalendarAsync(_ws.Services.Session.RequireCompany(), (int)(_year.Value ?? today.Year));
        return rows.Select(r =>
        {
            var done = r.LatestStatus is DeclarationStatus.Submitted or DeclarationStatus.Accepted;
            var late = !done && r.Implemented && r.Deadline < today;
            var state = !r.Implemented ? "formular neimplementat în program"
                : r.LatestStatus is null ? (late ? "⚠ ÎNTÂRZIATĂ — negenerată" : r.Deadline <= today.AddDays(10) ? "⚠ de pregătit (termen apropiat)" : "negenerată")
                : (late ? "⚠ ÎNTÂRZIATĂ — " : "") + DeclarationStatus.NameOf(r.LatestStatus);
            return new Row(r, r.Deadline.ToString("dd.MM.yyyy"), r.FormCode, TaxDeclarationListView.PeriodText(r.FormCode, r.PeriodStart, r.PeriodEnd), state,
                r.LatestVersion?.ToString() ?? "", late);
        }).ToList();
    }

    protected override async Task EditAsync(Row r)
    {
        if (!r.Item.Implemented) { await Dialogs.InfoAsync(OwnerWindow, TaxForms.Get(r.Form).NotImplementedReason ?? ""); return; }
        if (r.Item.LatestId is { } id) { await TaxDeclarationView.OpenAsync(_ws, id); return; }
        if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Generați {r.Form} pentru {r.Period}?")) return;
        var d = await _ws.Services.Tax.GenerateAsync(_ws.Services.Session.RequireCompany(), r.Form, r.Item.PeriodStart, periodEnd: r.Item.PeriodEnd);
        _ws.Host.Open(new TaxDeclarationView(_ws, d), "tax:" + d.Id);
        await ReloadAsync();
    }
}
