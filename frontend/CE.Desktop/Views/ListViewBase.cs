using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CE.Desktop.Mdi;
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

    protected ListViewBase()
    {
        Grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
            CanUserResizeColumns = true, CanUserSortColumns = true,
        };
        Grid.DoubleTapped += async (_, _) => await RunAsync(EditSelectedAsync);
        Grid.LoadingRow += (_, e) =>
        {
            e.Row.Classes.Remove("total"); e.Row.Classes.Remove("group"); e.Row.Classes.Remove("deleted");
            if (e.Row.DataContext is T item && RowClass(item) is { } cls) e.Row.Classes.Add(cls);
        };
        Grid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);

        Toolbar = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 0, 3) };
        var dock = new DockPanel();
        DockPanel.SetDock(Toolbar, Dock.Top);
        DockPanel.SetDock(Footer, Dock.Bottom);
        dock.Children.Add(Toolbar);
        dock.Children.Add(Footer);
        dock.Children.Add(Grid);
        Content = dock;
    }

    protected T? Selected => Grid.SelectedItem as T;

    protected void AddStandardButtons(bool canEdit)
    {
        if (canEdit)
        {
            Toolbar.Children.Add(FormBuilder.ToolButton("➕ Adaugă", "Adaugă (Ins)", () => _ = RunAsync(AddAsync)));
            Toolbar.Children.Add(FormBuilder.ToolButton("✎ Modifică", "Modifică (F2, Enter)", () => _ = RunAsync(EditSelectedAsync)));
            Toolbar.Children.Add(FormBuilder.ToolButton("✖ Marchează", "Marchează / demarchează pentru ștergere (Del)", () => _ = RunAsync(ToggleDeleteAsync)));
        }
        else
        {
            Toolbar.Children.Add(FormBuilder.ToolButton("🔍 Deschide", "Deschide (Enter)", () => _ = RunAsync(EditSelectedAsync)));
        }
        Toolbar.Children.Add(FormBuilder.ToolButton("⟳ Actualizează", "Reîmprospătează lista (F5)", () => _ = RunAsync(ReloadAsync)));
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
