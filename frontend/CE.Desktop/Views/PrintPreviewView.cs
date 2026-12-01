using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;

namespace CE.Desktop.Views;

/// <summary>
/// Fereastra formei de tipar (ca documentul tabelar din 1C): foaia albă pe fond gri, cu „Tipărește” și „Salvează PDF”.
/// </summary>
public sealed class PrintPreviewView : MdiView
{
    private readonly PrintDoc _doc;

    /// <summary>Pentru teste: fișierul PDF salvat ultima dată (fără dialog de alegere).</summary>
    public static string? LastPdf { get; private set; }
    public static bool SuppressPicker { get; set; }

    public PrintPreviewView(PrintDoc doc)
    {
        _doc = doc;
        Title = doc.Title;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 0, 3) };
        bar.Children.Add(FormBuilder.Tool("print", "Tipărește", "Deschide forma pentru tipărire (Ctrl+P)", () => doc.OpenInBrowser()));
        bar.Children.Add(FormBuilder.Tool("doc", "Salvează PDF…", "Exportă forma în PDF", () => _ = SavePdfAsync()));
        bar.Children.Add(FormBuilder.ToolSeparator());
        bar.Children.Add(FormBuilder.Tool("close", "Închide", "Închide fereastra (Esc)", Close));

        var page = new StackPanel { Spacing = 2 };
        page.Children.Add(new TextBlock { Text = doc.Title, FontSize = 15, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        if (doc.Subtitle is { } st) page.Children.Add(new TextBlock { Text = st, HorizontalAlignment = HorizontalAlignment.Center });
        if (doc.Info.Count > 0)
        {
            var info = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*"), Margin = new Thickness(0, 8, 0, 4) };
            foreach (var (l, v) in doc.Info)
            {
                var r = info.RowDefinitions.Count;
                info.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var a = new TextBlock { Text = l };
                var b = new TextBlock { Text = v, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(a, r); Grid.SetRow(b, r); Grid.SetColumn(b, 1);
                info.Children.Add(a); info.Children.Add(b);
            }
            page.Children.Add(info);
        }
        if (doc.Table is { } t) page.Children.Add(BuildTable(t));
        foreach (var (l, v) in doc.Totals)
            page.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 12,
                Children = { new TextBlock { Text = l }, new TextBlock { Text = v, FontWeight = FontWeight.Bold, MinWidth = 100, TextAlignment = TextAlignment.Right } },
            });
        foreach (var n in doc.Notes) page.Children.Add(new TextBlock { Text = n, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (doc.Signatures.Count > 0)
        {
            var sign = new UniformGrid { Columns = 2, Margin = new Thickness(0, 24, 0, 0) };
            foreach (var (l, n) in doc.Signatures)
                sign.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 20, 18),
                    Children =
                    {
                        new TextBlock { Text = l + ":" },
                        new Border { BorderBrush = Brushes.Black, BorderThickness = new Thickness(0, 0, 0, 1), MinWidth = 180, Margin = new Thickness(6, 0, 0, 0),
                            Child = new TextBlock { Text = n ?? "", Margin = new Thickness(4, 0) } },
                    },
                });
            page.Children.Add(sign);
        }

        var sheet = new Border
        {
            Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(1),
            Width = doc.Landscape ? 1080 : 780, Padding = new Thickness(36, 28), Margin = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Center, Child = page,
        };
        TextElement.SetForeground(sheet, Brushes.Black);
        TextElement.SetFontFamily(sheet, new FontFamily("Arial, DejaVu Sans, Inter"));
        TextElement.SetFontSize(sheet, 11);

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(new ScrollViewer
        {
            Background = new SolidColorBrush(Color.Parse("#808080")), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = sheet,
        });
        Content = dock;
    }

    public override Size DefaultSize => new(_doc.Landscape ? 1140 : 860, 640);
    public PrintDoc Document => _doc;

    private static Control BuildTable(PrintTable t)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        foreach (var w in t.Weights) g.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Star));
        void Cell(string? text, int row, int col, bool head, bool total)
        {
            var b = new Border
            {
                BorderBrush = Brushes.Black, BorderThickness = new Thickness(col == 0 ? 1 : 0, row == 0 ? 1 : 0, 1, 1),
                Background = head || total ? new SolidColorBrush(Color.Parse("#EEEEEE")) : Brushes.White, Padding = new Thickness(3, 1),
                Child = new TextBlock
                {
                    Text = text ?? "", TextWrapping = TextWrapping.Wrap, FontWeight = head || total ? FontWeight.Bold : FontWeight.Normal,
                    TextAlignment = head ? TextAlignment.Center : t.Numeric[col] ? TextAlignment.Right : TextAlignment.Left,
                },
            };
            Grid.SetRow(b, row); Grid.SetColumn(b, col);
            g.Children.Add(b);
        }
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var c = 0; c < t.Headers.Count; c++) Cell(t.Headers[c], 0, c, true, false);
        for (var r = 0; r < t.Rows.Count; r++)
        {
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < t.Headers.Count; c++) Cell(t.Rows[r][c], r + 1, c, false, t.TotalRows.Contains(r));
        }
        return g;
    }

    private async Task SavePdfAsync()
    {
        try
        {
            string? path = null;
            if (!SuppressPicker && TopLevel.GetTopLevel(this)?.StorageProvider is { } sp)
            {
                var f = await sp.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Salvează PDF", SuggestedFileName = _doc.FileName + ".pdf", DefaultExtension = "pdf",
                    FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
                });
                if (f is null) return;
                path = f.TryGetLocalPath();
            }
            if (path is null)
            {
                var dir = Path.Combine(Path.GetTempPath(), "ContabilitateEnterprise");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, $"{_doc.FileName}_{DateTime.Now:HHmmss}.pdf");
            }
            _doc.SavePdf(path);
            LastPdf = path;
            if (!SuppressPicker) await Dialogs.InfoAsync(OwnerWindow, $"PDF salvat:\n{path}");
        }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }
}
