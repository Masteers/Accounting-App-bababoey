using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Controls.Primitives;
using CE.Desktop.Mdi;
using Avalonia.Platform.Storage;
using CE.Desktop.Ui;

namespace CE.Desktop.Views;

/// <summary>
/// Formular de listă în stilul 1C: tabel + bară de instrumente, cu tastele
/// Ins (adăugare), F2/Enter/dublu-clic (modificare), Del (marcare pentru ștergere), F5 (reîmprospătare).
/// </summary>
public abstract class ListViewBase<T> : MdiView where T : class
{
    protected readonly DataGrid Grid;
    protected readonly StackPanel Toolbar;
    protected readonly TextBlock Footer = new() { Margin = new Thickness(4, 2), Foreground = Avalonia.Media.Brushes.DimGray };
    private bool _loading;
    private readonly DockPanel _bottom = new();

    private readonly StackPanel _top = new();

    /// <summary>Al doilea rând de sus (ex. filtrele jurnalului), sub bara de instrumente.</summary>
    protected void SetSecondToolbar(Control c) => _top.Children.Add(c);

    /// <summary>Butoanele „Export” (CSV pentru Excel / LibreOffice) și „Coloane” (alegerea coloanelor vizibile).</summary>
    protected void AddExportAndColumns()
    {
        Toolbar.Children.Add(FormBuilder.IconButton("export", "Exportă tabelul (CSV pentru Excel / LibreOffice)", () => _ = RunAsync(ExportCsvAsync)));
        var cols = new Button { Content = Icons.Get("columns"), Classes = { "tool" }, Focusable = false };
        ToolTip.SetTip(cols, "Coloanele afișate");
        cols.Click += (_, _) =>
        {
            var m = new ContextMenu();
            foreach (var c in Grid.Columns.Where(c => c.Header is string h && h.Length > 0))
            {
                var col = c;
                var mi = new MenuItem { Header = c.Header, Icon = new CheckBox { IsChecked = c.IsVisible, IsHitTestVisible = false } };
                mi.Click += (_, _) => col.IsVisible = !col.IsVisible;
                m.Items.Add(mi);
            }
            m.Open(cols);
        };
        Toolbar.Children.Add(cols);
    }

    /// <summary>Pentru teste: ultimul fișier exportat (fără dialog de alegere).</summary>
    public static string? LastExport { get; private set; }

    private async Task ExportCsvAsync()
    {
        if (Grid.ItemsSource is not IEnumerable<T> rows) return;
        var cols = Grid.Columns.OfType<DataGridTextColumn>().Where(c => c.IsVisible).ToList();
        var props = cols.Select(c => typeof(T).GetProperty(((Avalonia.Data.Binding)c.Binding!).Path)).ToList();
        static string Q(string? v) => v is null ? "" : v.Contains(';') || v.Contains('"') || v.Contains('\n') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(';', cols.Select(c => Q(c.Header?.ToString()))));
        foreach (var r in rows) sb.AppendLine(string.Join(';', props.Select(p => Q(p?.GetValue(r)?.ToString()))));
        string? path = null;
        if (!PrintPreviewView.SuppressPicker && TopLevel.GetTopLevel(this)?.StorageProvider is { } sp)
        {
            var f = await sp.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "Exportă tabelul", DefaultExtension = "csv",
                SuggestedFileName = string.Concat(Title.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')) + ".csv",
                FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType("CSV") { Patterns = ["*.csv"] }],
            });
            if (f is null) return;
            path = Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f);
        }
        if (path is null)
        {
            var dir = Path.Combine(Path.GetTempPath(), "ContabilitateEnterprise");
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, $"export_{DateTime.Now:HHmmss}.csv");
        }
        await File.WriteAllTextAsync(path, sb.ToString(), new System.Text.UTF8Encoding(true));
        LastExport = path;
        if (!PrintPreviewView.SuppressPicker) await Dialogs.InfoAsync(OwnerWindow, $"Tabelul a fost exportat:\n{path}");
    }

    /// <summary>Butoane sub tabel (dreapta jos), lângă numărul de înregistrări.</summary>
    protected void SetBottom(Control buttons)
    {
        DockPanel.SetDock(buttons, Dock.Right);
        _bottom.Children.Insert(0, buttons);
    }

    protected ListViewBase()
    {
        Grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Extended,
            CanUserResizeColumns = true, CanUserSortColumns = true,
        };
        Grid.DoubleTapped += async (_, _) => await RunAsync(EditSelectedAsync);
        Grid.LoadingRow += (_, e) =>
        {
            e.Row.Classes.Remove("total"); e.Row.Classes.Remove("group"); e.Row.Classes.Remove("deleted");
            if (e.Row.DataContext is T item && RowClass(item) is { } cls) e.Row.Classes.Add(cls);
        };
        Grid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
        Grid.ContextRequested += (_, _) => Grid.ContextMenu = BuildContextMenu();

        Toolbar = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 0, 3) };
        var dock = new DockPanel();
        _top.Children.Add(Toolbar);
        DockPanel.SetDock(_top, Dock.Top);
        DockPanel.SetDock(_bottom, Dock.Bottom);
        _bottom.Children.Add(Footer);
        dock.Children.Add(_top);
        dock.Children.Add(_bottom);
        dock.Children.Add(Grid);
        Content = dock;
    }

    protected T? Selected => Grid.SelectedItem as T;

    /// <summary>Bara standard a listelor 1C: Nou, Copiază, Modifică, Marchează | Actualizează, Caută, Tipărește.</summary>
    protected void AddStandardButtons(bool canEdit)
    {
        if (canEdit)
        {
            Toolbar.Children.Add(FormBuilder.IconButton("new", "Nou (Ins)", () => _ = ExecuteAsync(Cmd.Add)));
            if (SupportsCopy) Toolbar.Children.Add(FormBuilder.IconButton("copy", "Copiază (F9)", () => _ = ExecuteAsync(Cmd.Copy)));
            Toolbar.Children.Add(FormBuilder.IconButton("edit", "Modifică (F2, Enter)", () => _ = ExecuteAsync(Cmd.Edit)));
            Toolbar.Children.Add(FormBuilder.IconButton("delete", "Marchează / demarchează pentru ștergere (Del)", () => _ = ExecuteAsync(Cmd.Delete)));
        }
        else
        {
            Toolbar.Children.Add(FormBuilder.IconButton("edit", "Deschide (Enter)", () => _ = ExecuteAsync(Cmd.Edit)));
        }
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
        Toolbar.Children.Add(FormBuilder.IconButton("refresh", "Actualizează (F5)", () => _ = ExecuteAsync(Cmd.Refresh)));
        Toolbar.Children.Add(FormBuilder.IconButton("find", "Caută (Ctrl+F)", () => _ = ExecuteAsync(Cmd.Find)));
        Toolbar.Children.Add(FormBuilder.IconButton("print", "Tipărește lista (Ctrl+P)", () => _ = ExecuteAsync(Cmd.Print)));
        AddExportAndColumns();
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
    }

    /// <summary>Câmpul de căutare rapidă al listei (dacă există); „Caută” mută cursorul în el.</summary>
    protected TextBox? SearchBox { get; set; }
    protected virtual bool SupportsAdd => CanEdit;
    protected virtual bool SupportsCopy => false;
    protected virtual Task CopyAsync(T item) => Task.CompletedTask;
    protected virtual string? PrintSubtitle => null;

    public override bool Supports(string command) => command switch
    {
        Cmd.Add or Cmd.Delete => CanEdit && SupportsAdd,
        Cmd.Copy => CanEdit && SupportsCopy,
        Cmd.Edit or Cmd.Refresh or Cmd.Find or Cmd.Print => true,
        _ => false,
    };

    public override Task ExecuteAsync(string command) => RunAsync(command switch
    {
        Cmd.Add => AddAsync,
        Cmd.Copy => () => Selected is { } s ? CopyAsync(s) : Task.CompletedTask,
        Cmd.Edit => EditSelectedAsync,
        Cmd.Delete => ToggleDeleteAsync,
        Cmd.Refresh => ReloadAsync,
        Cmd.Find => FindAsync,
        Cmd.Print => PrintAsync,
        _ => () => Task.CompletedTask,
    });

    private ContextMenu BuildContextMenu()
    {
        var m = new ContextMenu();
        void Add(string cmd, string icon, string text, string gesture)
        {
            var mi = new MenuItem { Header = text, Icon = Icons.Get(icon), IsEnabled = Supports(cmd), InputGesture = KeyGesture.Parse(gesture) };
            mi.Click += (_, _) => _ = ExecuteAsync(cmd);
            m.Items.Add(mi);
        }
        Add(Cmd.Add, "new", "Nou", "Insert");
        if (SupportsCopy) Add(Cmd.Copy, "copy", "Copiază", "F9");
        Add(Cmd.Edit, "edit", CanEdit ? "Modifică" : "Deschide", "F2");
        Add(Cmd.Delete, "delete", "Marchează pentru ștergere", "Delete");
        m.Items.Add(new Separator());
        Add(Cmd.Refresh, "refresh", "Actualizează", "F5");
        Add(Cmd.Find, "find", "Caută...", "Ctrl+F");
        Add(Cmd.Print, "print", "Tipărește lista", "Ctrl+P");
        return m;
    }

    /// <summary>Caută: în câmpul de căutare al listei, altfel cere textul și selectează primul rând care îl conține.</summary>
    private async Task FindAsync()
    {
        if (SearchBox is { } sb) { sb.Focus(); sb.SelectAll(); return; }
        var text = await Dialogs.PromptAsync(OwnerWindow, "Caută", "Textul căutat:");
        if (string.IsNullOrWhiteSpace(text) || Grid.ItemsSource is not IEnumerable<T> rows) return;
        var props = typeof(T).GetProperties().Where(p => p.PropertyType == typeof(string)).ToList();
        var list = rows.ToList();
        var start = Selected is { } cur ? list.IndexOf(cur) + 1 : 0;
        var hit = list.Skip(start).Concat(list.Take(start))
            .FirstOrDefault(r => props.Any(p => (p.GetValue(r) as string)?.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) == true));
        if (hit is null) { await Dialogs.InfoAsync(OwnerWindow, $"„{text.Trim()}” nu a fost găsit."); return; }
        Grid.SelectedItem = hit;
        Grid.ScrollIntoView(hit, null);
    }

    /// <summary>Tipărește tabelul așa cum se vede (coloane, rânduri de total) într-o formă de tipar.</summary>
    protected virtual Task PrintAsync()
    {
        if (Grid.ItemsSource is not IEnumerable<T> rows || Frame is null) return Task.CompletedTask;
        var cols = Grid.Columns.OfType<DataGridTextColumn>().Where(c => c.IsVisible).ToList();
        var props = cols.Select(c => typeof(T).GetProperty(((Avalonia.Data.Binding)c.Binding!).Path)).ToList();
        var list = rows.ToList();
        var table = new PrintTable
        {
            Headers = cols.Select(c => c.Header?.ToString() ?? "").ToList(),
            Weights = cols.Select(c => c.Width.IsStar ? 220.0 : Math.Max(30, c.Width.Value)).ToList(),
            Numeric = cols.Select(c => c.CellStyleClasses.Contains("num")).ToList(),
        };
        for (var i = 0; i < list.Count; i++)
        {
            table.Rows.Add(props.Select(p => p?.GetValue(list[i])?.ToString()).ToList());
            if (RowClass(list[i]) == "total") table.TotalRows.Add(i);
        }
        var doc = new PrintDoc { Title = Title, Subtitle = PrintSubtitle, Table = table, Landscape = table.Weights.Sum() > 900 };
        Frame.Host.Open(new PrintPreviewView(doc));
        return Task.CompletedTask;
    }

    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected abstract Task<IReadOnlyList<T>> LoadAsync();
    protected abstract bool CanEdit { get; }
    protected virtual Task AddAsync() => Task.CompletedTask;
    protected virtual Task EditAsync(T item) => Task.CompletedTask;
    protected virtual Task ToggleDeleteAsync(T item) => Task.CompletedTask;
    protected virtual Func<T, object>? KeyOf => null;
    /// <summary>Clasa de stil a rândului: „total”, „group”, „deleted” sau null.</summary>
    protected virtual string? RowClass(T item) => null;
    protected virtual string FooterText(IReadOnlyList<T> items) => $"Înregistrări: {items.Count}";

    protected static DataGridTextColumn Col(string header, string path, double width, bool numeric = false, double? minWidth = null)
    {
        var c = new DataGridTextColumn
        {
            Header = header, Binding = new Avalonia.Data.Binding(path),
            Width = width <= 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(width),
        };
        if (minWidth is { } m) c.MinWidth = m;
        if (numeric) c.CellStyleClasses.Add("num");
        return c;
    }

    private Task EditSelectedAsync() => Selected is { } s ? EditAsync(s) : Task.CompletedTask;
    private Task ToggleDeleteAsync() => Selected is { } s ? ToggleDeleteAsync(s) : Task.CompletedTask;

    public async Task ReloadAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var key = Selected is { } s && KeyOf is { } k ? k(s) : null;
            var items = await LoadAsync();
            Grid.ItemsSource = items;
            Footer.Text = FooterText(items);
            var again = key is null ? items.FirstOrDefault() : items.FirstOrDefault(i => Equals(KeyOf!(i), key)) ?? items.FirstOrDefault();
            if (again is not null) { Grid.SelectedItem = again; Grid.ScrollIntoView(again, null); }
        }
        finally { _loading = false; }
    }

    private async void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        Func<Task>? action = e.Key switch
        {
            Key.Insert when CanEdit => AddAsync,
            Key.F2 or Key.Enter => EditSelectedAsync,
            Key.Delete when CanEdit => ToggleDeleteAsync,
            Key.F5 => ReloadAsync,
            Key.F9 when CanEdit && SupportsCopy => () => Selected is { } s ? CopyAsync(s) : Task.CompletedTask,
            _ => null,
        };
        if (action is null) return;
        e.Handled = true;
        await RunAsync(action);
    }

    protected async Task RunAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }
}
