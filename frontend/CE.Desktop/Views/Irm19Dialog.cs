using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CE.Desktop.Ui;
using CE.Platform.Catalogs;
using CE.Platform.Tax;

namespace CE.Desktop.Views;

/// <summary>
/// O înscriere IRM19 introdusă manual (col.2–12): concediu de îngrijire a copilului / paternal (col.5–7), suspendare sau anularea ei (col.8, col.10),
/// funcție cu drept la pensie în condiții speciale (col.11, col.12). Codurile — doar din clasificatoarele oficiale (anexele nr.7, 8, 9).
/// </summary>
public static class Irm19EntryDialog
{
    public static async Task<Dictionary<string, string>?> ShowAsync(Window? owner, IReadOnlyList<CatalogItem> employees, Dictionary<string, string>? existing)
    {
        Dictionary<string, string>? result = null;
        string Get(string k) => existing?.GetValueOrDefault(k) ?? "";

        var emp = new ComboBox { Width = 360, ItemsSource = employees.Select(e => e.Base.Name).ToList() };
        var curEmp = Guid.TryParse(Get(Irm19.EmployeeKey), out var eid) ? employees.ToList().FindIndex(e => e.Base.Id == eid) : -1;
        if (curEmp < 0 && existing is not null) curEmp = employees.ToList().FindIndex(e => e.Base.Name == Get(Irm19.Name));
        emp.SelectedIndex = curEmp;

        static ComboBox Combo((string Code, string Name)[] items, string current)
        {
            var list = new List<string> { "—" };
            list.AddRange(items.Select(i => $"{i.Code} — {i.Name}"));
            var idx = Array.FindIndex(items, i => i.Code == current);
            return new ComboBox { Width = 360, ItemsSource = list, SelectedIndex = idx + 1 };
        }
        static string Code(ComboBox c, (string Code, string Name)[] items) => c.SelectedIndex > 0 ? items[c.SelectedIndex - 1].Code : "";

        var cat = Combo(Irm19.RiskCategories, Get(Irm19.Category));
        var from = new TextBox { Width = 110, Text = Get(Irm19.From), Watermark = "ZZ.LL.AAAA" };
        var to = new TextBox { Width = 110, Text = Get(Irm19.To), Watermark = "ZZ.LL.AAAA" };
        var rel = Combo(Irm19.RelationCodes, Get(Irm19.Relation));
        var reason = Combo(Irm19.DismissalReasons, Get(Irm19.Reason));
        var relDate = new TextBox { Width = 110, Text = Get(Irm19.RelationDate), Watermark = "ZZ.LL.AAAA" };
        var fn = new TextBox { Width = 110, Text = Get(Irm19.Function) };
        var fnDate = new TextBox { Width = 110, Text = Get(Irm19.FunctionDate), Watermark = "ZZ.LL.AAAA" };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 5, ColumnSpacing = 8 };
        var r = 0;
        void Add(string label, Control c)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(l, r); Grid.SetRow(c, r); Grid.SetColumn(c, 1);
            grid.Children.Add(l); grid.Children.Add(c);
            r++;
        }
        Add("Angajatul (col.2–4):", emp);
        Add("Categoria (col.5):", cat);
        Add("De la data (col.6):", from);
        Add("Până la data (col.7):", to);
        Add("Codul raporturilor de muncă (col.8):", rel);
        Add("Motivul eliberării (col.9):", reason);
        Add("Data atribuirii col.8 (col.10):", relDate);
        Add("Codul funcției, condiții speciale (col.11):", fn);
        Add("Data atribuirii col.11 (col.12):", fnDate);

        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Anulare", IsCancel = true };
        var w = new Window
        {
            Title = existing is null ? "IRM19 — înscriere nouă" : "IRM19 — înscrierea " + Get(Irm19.Nr),
            SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(14), Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Concediile (col.5–7) nu se completează pentru angajări și eliberări; acestea se iau din fișa angajatului.", TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 560 },
                    grid, FormBuilder.Buttons(ok, cancel),
                },
            },
        };
        ok.Click += async (_, _) =>
        {
            if (emp.SelectedIndex < 0) { await Dialogs.ErrorAsync(w, "Alegeți angajatul."); return; }
            var e = employees[emp.SelectedIndex];
            var row = new Dictionary<string, string>
            {
                [Irm19.Nr] = Get(Irm19.Nr) is { Length: > 0 } n ? n : "—", [Irm19.Name] = e.Base.Name, [Irm19.Idnp] = e["idnp"]?.ToString() ?? "",
                [Irm19.Cpas] = e["cpas"]?.ToString() is { Length: > 0 } c ? c : "0",
                [Irm19.Category] = Code(cat, Irm19.RiskCategories), [Irm19.From] = from.Text?.Trim() ?? "", [Irm19.To] = to.Text?.Trim() ?? "",
                [Irm19.Relation] = Code(rel, Irm19.RelationCodes), [Irm19.Reason] = Code(reason, Irm19.DismissalReasons),
                [Irm19.RelationDate] = relDate.Text?.Trim() ?? "", [Irm19.Function] = fn.Text?.Trim() ?? "", [Irm19.FunctionDate] = fnDate.Text?.Trim() ?? "",
                [Irm19.EmployeeKey] = e.Base.Id.ToString(),
            };
            foreach (var k in new[] { Irm19.From, Irm19.To, Irm19.RelationDate, Irm19.FunctionDate })
                if (row[k].Length > 0 && Irm19.ParseDate(row[k]) is null) { await Dialogs.ErrorAsync(w, $"{k}: data nu este validă (ZZ.LL.AAAA)."); return; }
            var errors = Irm19.Check(row).Where(x => x.Blocking).Select(x => x.Text).ToList();
            if (errors.Count > 0 && !await Dialogs.ConfirmAsync(w, string.Join("\n", errors) + "\n\nSalvați înscrierea totuși? (va apărea ca eroare blocantă)")) return;
            result = row;
            w.Close();
        };
        cancel.Click += (_, _) => w.Close();
        if (owner is not null) await w.ShowDialog(owner); else await Dialogs.ShowStandaloneAsync(w);
        return result;
    }
}
