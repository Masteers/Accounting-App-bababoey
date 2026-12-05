using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Application;
using CE.Desktop.Ui;
using CE.Platform.PdfImport;

namespace CE.Desktop.Views;

public enum PdfConfirmResult { Cancel, Create, OpenForm }

/// <summary>
/// Formularul de verificare înainte de crearea documentului din PDF: tipul, organizația, jurnalul, partenerul, numărul și data,
/// rândurile (cantități, prețuri, TVA, totaluri), conturile, partenerii / articolele noi propuse, diferențele față de PDF.
/// „Создать” creează documentul necontabilizat; dacă lipsesc date, se poate deschide formularul documentului pentru completare.
/// </summary>
public static class PdfImportConfirm
{
    public sealed record LineRow(string Doc, string Op, string Text, string Unit, string Qty, string Price, string Amount, string VatRate, string Vat, string Total, string Accounts);

    public static string Describe(PdfCreationPreview p, string company)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Organizația: {company}");
        sb.AppendLine($"Tipul documentului din PDF: {PdfDocKinds.NameOf(p.Kind)}");
        if (p.Category is not null) sb.AppendLine($"Categoria de import: {PdfImportCategories.NameOf(p.Category)}");
        if (p.Target.Length > 0) sb.AppendLine($"Se creează în: {p.Target}");
        foreach (var d in p.Documents)
            sb.AppendLine($"• {d.TypeName} nr. {d.Number} din {Fmt.Date(d.Date)} — jurnalul {d.Journal}" +
                          (d.Partner is null ? "" : $"; partener {d.Partner}" + (d.PartnerFiscalCode is null ? "" : $" (IDNO {d.PartnerFiscalCode})")) +
                          (d.Warehouse is null ? "" : $"; depozit {d.Warehouse}") +
                          $"; fără TVA {Fmt.MoneyZero(d.Net)}, TVA {Fmt.MoneyZero(d.Vat)}, total {Fmt.MoneyZero(d.Total)}; {d.Lines.Count} rânduri" +
                          (d.Accounts.Length > 0 ? $"; {d.Accounts}" : ""));
        if (p.PdfTotal is { } t) sb.AppendLine($"În PDF: total {Fmt.MoneyZero(t)}" + (p.PdfVat is { } v ? $", TVA {Fmt.MoneyZero(v)}" : ""));
        void Block(string title, IReadOnlyList<string> items) { if (items.Count == 0) return; sb.AppendLine(title); foreach (var i in items) sb.AppendLine("   " + i); }
        Block("Diferențe față de PDF:", p.Differences);
        Block("Se vor adăuga în nomenclatoare (nu există încă):", p.NewCatalogItems);
        Block("ERORI — documentul nu se poate crea:", p.Errors);
        Block("De completat înainte de salvare:", p.Unresolved);
        Block("Avertismente:", p.Warnings);
        Block("Note:", p.Notes);
        return sb.ToString().TrimEnd();
    }

    public static async Task<PdfConfirmResult> ShowAsync(Window? owner, PdfCreationPreview p, string fileName, string company)
    {
        var text = Describe(p, company);
        if (Dialogs.Interceptor is { } intercept)
            return intercept("Verificarea documentului înainte de creare", text) switch
            {
                DialogResult.Yes or DialogResult.Ok => p.CanCreate ? PdfConfirmResult.Create : p.Errors.Count == 0 && p.Documents.Count > 0 ? PdfConfirmResult.OpenForm : PdfConfirmResult.Cancel,
                _ => PdfConfirmResult.Cancel,
            };

        var result = PdfConfirmResult.Cancel;
        var w = new Window
        {
            Title = $"Проверка документа — {fileName}", Width = 1100, Height = 680, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
        var rows = p.Documents.SelectMany(d => d.Lines.Select(l => new LineRow($"{d.TypeName} {d.Number} {Fmt.Date(d.Date)}", l.Direction ?? "",
            l.Text, l.Unit ?? "", l.Quantity is { } q ? Fmt.Qty(q) : "", l.Price is { } pr ? Fmt.Price(pr) : "", Fmt.MoneyZero(l.Amount),
            l.VatRate is { } vr ? $"{vr:0.##}" : "", Fmt.Money(l.Vat), Fmt.MoneyZero(l.Total), l.Accounts))).ToList();
        var grid = new DataGrid { AutoGenerateColumns = false, IsReadOnly = true, CanUserResizeColumns = true, ItemsSource = rows, MinHeight = 200 };
        foreach (var (h, path, width, num) in new (string, string, double, bool)[]
        {
            ("Document", nameof(LineRow.Doc), 170, false), ("Operație", nameof(LineRow.Op), 150, false), ("Denumire / partener / destinație", nameof(LineRow.Text), 300, false),
            ("U.m.", nameof(LineRow.Unit), 45, false), ("Cant.", nameof(LineRow.Qty), 65, true), ("Preț", nameof(LineRow.Price), 80, true),
            ("Valoare", nameof(LineRow.Amount), 85, true), ("TVA %", nameof(LineRow.VatRate), 50, true), ("TVA", nameof(LineRow.Vat), 70, true),
            ("Total", nameof(LineRow.Total), 85, true), ("Conturi", nameof(LineRow.Accounts), 160, false),
        })
        {
            var col = new DataGridTextColumn { Header = h, Binding = new Avalonia.Data.Binding(path), Width = new DataGridLength(width) };
            if (num) col.CellStyleClasses.Add("num");
            grid.Columns.Add(col);
        }
        var info = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        var create = new Button { Content = "Создать (ciornă, necontabilizat)", IsDefault = p.CanCreate, IsEnabled = p.CanCreate };
        var form = new Button { Content = "Открыть форму для заполнения", IsEnabled = p.Errors.Count == 0 && p.Documents.Count > 0 };
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        create.Click += (_, _) => { result = PdfConfirmResult.Create; w.Close(); };
        form.Click += (_, _) => { result = PdfConfirmResult.OpenForm; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(create); buttons.Children.Add(form); buttons.Children.Add(cancel);
        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(10) };
        var top = new ScrollViewer { Content = info, MaxHeight = 260 };
        Grid.SetRow(top, 0); Grid.SetRow(grid, 1); Grid.SetRow(buttons, 2);
        body.Children.Add(top); body.Children.Add(grid); body.Children.Add(buttons);
        w.Content = body;
        if (owner is not null) await w.ShowDialog(owner); else await Dialogs.ShowStandaloneAsync(w);
        return result;
    }
}
