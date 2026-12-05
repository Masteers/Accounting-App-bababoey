using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CE.Desktop.Ui;
using CE.Platform.Tax;

namespace CE.Desktop.Views;

/// <summary>Un rând al unei anexe completate în program (VEN12 4D, 6D, 10D): doar coloanele de introdus; cele calculate le face serverul.</summary>
public static class RowAnnexDialog
{
    public static async Task<Dictionary<string, string>?> ShowAsync(Window? owner, RowAnnexDef a, Dictionary<string, string>? existing)
    {
        Dictionary<string, string>? result = null;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var boxes = new Dictionary<string, TextBox>();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 5, ColumnSpacing = 8 };
        var r = 0;
        foreach (var col in a.Inputs)
        {
            var v = existing?.GetValueOrDefault(col) ?? "";
            if (a.IsNumeric(col) && decimal.TryParse(v, System.Globalization.NumberStyles.Number, inv, out var d)) v = Fmt.MoneyZero(d);
            var tb = new TextBox { Width = a.IsNumeric(col) ? 140 : 360, Text = v, HorizontalAlignment = HorizontalAlignment.Left };
            if (a.IsNumeric(col)) tb.Classes.Add("num");
            boxes[col] = tb;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = col + ":", VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(l, r); Grid.SetRow(tb, r); Grid.SetColumn(tb, 1);
            grid.Children.Add(l); grid.Children.Add(tb);
            r++;
        }
        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Anulare", IsCancel = true };
        var w = new Window
        {
            Title = $"{a.Form} — {a.Tab}: {(existing is null ? "rând nou" : "modificarea rândului")}",
            SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(14), Spacing = 8,
                Children = { new TextBlock { Text = a.Note, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 600 }, grid, FormBuilder.Buttons(ok, cancel) },
            },
        };
        ok.Click += async (_, _) =>
        {
            var row = new Dictionary<string, string>();
            foreach (var (col, tb) in boxes)
            {
                var text = tb.Text?.Trim() ?? "";
                if (a.IsNumeric(col))
                {
                    if (text.Length == 0) text = "0";
                    if (Fmt.Parse(text) is not { } d) { await Dialogs.ErrorAsync(w, $"„{col}” nu este un număr."); return; }
                    text = d.ToString("0.00", inv);
                }
                row[col] = text;
            }
            result = row;
            w.Close();
        };
        cancel.Click += (_, _) => w.Close();
        if (owner is not null) await w.ShowDialog(owner); else await Dialogs.ShowStandaloneAsync(w);
        return result;
    }
}
