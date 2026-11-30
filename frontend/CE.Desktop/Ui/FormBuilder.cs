using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace CE.Desktop.Ui;

/// <summary>Construiește formulare „etichetă : câmp” pe două coloane, în stilul formularelor 1C.</summary>
public sealed class FormBuilder
{
    private readonly Grid _grid = new()
    {
        ColumnDefinitions = new ColumnDefinitions("Auto,*"),
        Margin = new Thickness(6),
    };

    public FormBuilder Row(string label, Control field)
    {
        var row = _grid.RowDefinitions.Count;
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 10, 3) };
        Grid.SetRow(l, row);
        field.Margin = new Thickness(0, 3);
        Grid.SetRow(field, row); Grid.SetColumn(field, 1);
        _grid.Children.Add(l); _grid.Children.Add(field);
        return this;
    }

    public FormBuilder Section(string title)
    {
        var row = _grid.RowDefinitions.Count;
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var t = new TextBlock { Text = title, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 10, 0, 2) };
        Grid.SetRow(t, row); Grid.SetColumnSpan(t, 2);
        _grid.Children.Add(t);
        return this;
    }

    public Grid Build() => _grid;

    public static TextBox Text(int maxLength = 0, string? watermark = null) =>
        new() { MaxLength = maxLength, Watermark = watermark };

    public static StackPanel Buttons(params Button[] buttons)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Margin = new Thickness(6) };
        foreach (var b in buttons) p.Children.Add(b);
        return p;
    }

    public static Button ToolButton(string text, string tip, Action onClick)
    {
        var b = new Button { Content = text, Classes = { "tool" }, Focusable = false };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => onClick();
        return b;
    }
}
