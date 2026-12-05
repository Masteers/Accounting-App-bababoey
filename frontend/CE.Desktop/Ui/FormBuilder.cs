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

    /// <summary>Buton de bară de instrumente: pictogramă mică + text (textul „🖨 Tipărește” primește pictograma „print”).</summary>
    public static Button ToolButton(string text, string tip, Action onClick)
    {
        var (icon, label) = Icons.Split(text);
        return Tool(icon, label, tip, onClick);
    }

    /// <summary>Buton doar cu pictogramă (ca în barele 1C); textul apare în indiciu.</summary>
    public static Button IconButton(string icon, string tip, Action onClick) => Tool(icon, "", tip, onClick);

    public static Button Tool(string? icon, string label, string tip, Action onClick)
    {
        object content = label;
        if (icon is not null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            sp.Children.Add(Icons.Get(icon));
            if (label.Length > 0) sp.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            content = sp;
        }
        var b = new Button { Content = content, Classes = { "tool" }, Focusable = false };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>Separator vertical între grupurile unei bare de instrumente.</summary>
    public static Control ToolSeparator() => new Border
    {
        Width = 2, Margin = new Thickness(3, 2), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1, 0, 0, 0),
        Background = Brushes.White,
    };
}
