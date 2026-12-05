using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;

namespace CE.Desktop.Views;

/// <summary>Service → Import din 1C:Предприятие 7.7. Sursa se citește doar; firma se creează nouă.</summary>
public sealed class ImportView : MdiView
{
    private readonly Workspace _ws;
    private readonly TextBox _folder = new() { Watermark = "Folderul infobazei 1C (conține 1Cv7.MD, 1SACCS.DBF…)" };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4) };
    private readonly TextBlock _progress = new() { Margin = new Thickness(4), FontWeight = FontWeight.SemiBold };
    private readonly Button _import = new() { Content = "Importă", IsEnabled = false };
    private readonly ListBox _warnings = new() { Height = 150 };
    private readonly DataGrid _recon = new() { AutoGenerateColumns = false, IsReadOnly = true, Height = 170 };
    private readonly CheckBox _openingMode = new() { Content = "Doar soldurile inițiale la data:", VerticalAlignment = VerticalAlignment.Center };
    private readonly CalendarDatePicker _openingDate = new() { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", Width = 130, IsEnabled = false };
    private ImportPreview? _preview;

    public sealed record ReconRow(string Account, string SourceDt, string SourceCt, string TargetDt, string TargetCt, string Status);

    public ImportView(Workspace ws)
    {
        _ws = ws;
        Title = "Import din 1C:Предприятие 7.7";
        var browse = new Button { Content = "Alege…", MinWidth = 0 };
        var analyse = new Button { Content = "Analizează", MinWidth = 0 };
        browse.Click += async (_, _) => await BrowseAsync();
        analyse.Click += async (_, _) => await PreviewAsync();
        _import.Click += async (_, _) => await ImportAsync();
        var row = new DockPanel { Margin = new Thickness(4) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4, 0, 0, 0), Children = { browse, analyse, _import } };
        DockPanel.SetDock(btns, Dock.Right);
        row.Children.Add(btns);
        row.Children.Add(_folder);
        _openingMode.IsCheckedChanged += (_, _) => _openingDate.IsEnabled = _openingMode.IsChecked == true;
        var modeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(4, 0, 4, 4),
            Children =
            {
                _openingMode, _openingDate,
                new TextBlock { Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center,
                    Text = "(soldurile din 1C la această dată + documentele de la ea încolo; fără bifă se importă tot istoricul)" },
            },
        };
        foreach (var (h, p, w) in new[] { ("Cont", "Account", 90), ("1C Dt", "SourceDt", 120), ("1C Ct", "SourceCt", 120), ("Import Dt", "TargetDt", 120), ("Import Ct", "TargetCt", 120), ("", "Status", 60) })
        {
            var c = new DataGridTextColumn { Header = h, Binding = new Avalonia.Data.Binding(p), Width = new DataGridLength(w) };
            if (h.Contains("Dt") || h.Contains("Ct")) c.CellStyleClasses.Add("num");
            _recon.Columns.Add(c);
        }
        var note = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(4),
            Text = "Fișierele 1C se deschid doar pentru citire și nu se modifică. Se creează o firmă nouă cu: rechizitele din constante, " +
                   "planul de conturi (+ conturile adăugate în 1C), nomenclatoarele folosite ca subconto și toate documentele cu înregistrări " +
                   "(ca „Document importat (1C 7.7)”, contabilizate). La final rulajele fiecărui cont se compară cu cele din 1C.",
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Children =
                {
                    note, row, modeRow, _info, _progress,
                    new TextBlock { Text = "Avertismente:", FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 6, 4, 2) }, _warnings,
                    new TextBlock { Text = "Reconcilierea rulajelor pe conturi (1C 1SENTRY vs. baza nouă):", FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 6, 4, 2) }, _recon,
                },
            },
        };
    }

    public override Size DefaultSize => new(860, 640);

    private async Task BrowseAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
        var res = await sp.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folderul infobazei 1C 7.7", AllowMultiple = false });
        if (res.Count > 0 && res[0].TryGetLocalPath() is { } path) { _folder.Text = path; await PreviewAsync(); }
    }

    private async Task PreviewAsync()
    {
        _import.IsEnabled = false;
        _info.Text = "Se analizează…";
        try
        {
            var p = _preview = await _ws.Services.Import.PreviewAsync(_folder.Text?.Trim() ?? "");
            _info.Text = $"Firma: {p.CompanyName}\nCod fiscal: {p.FiscalCode ?? "—"}   Cod TVA: {p.VatCode ?? "—"}   Generația configurației: {p.ConfigLineage}\n" +
                         $"Documente: {p.Documents} (cu înregistrări: {p.DocumentsWithEntries})   Înregistrări: {p.Entries}\n" +
                         $"Perioada: {(p.From is { } f ? Fmt.Date(f) : "—")} – {(p.To is { } t ? Fmt.Date(t) : "—")}" +
                         (p.ExistingCompanyId is not null ? "\n⚠ Există deja o firmă activă cu acest cod fiscal — importul va fi refuzat." : "");
            _import.IsEnabled = p.ExistingCompanyId is null;
        }
        catch (Exception ex) { _info.Text = ""; await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }

    private async Task ImportAsync()
    {
        if (_preview is null) return;
        DateOnly? opening = null;
        if (_openingMode.IsChecked == true)
        {
            if (_openingDate.SelectedDate is not { } od) { await Dialogs.ErrorAsync(OwnerWindow, "Alegeți data soldurilor inițiale."); return; }
            opening = DateOnly.FromDateTime(od);
        }
        var what = opening is { } o ? $"soldurile la {Fmt.Date(o)} și documentele de la această dată" : $"{_preview.DocumentsWithEntries} documente";
        if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Importați firma „{_preview.CompanyName}” cu {what}?")) return;
        _import.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(m => _progress.Text = m);
            var r = await Task.Run(() => _ws.Services.Import.ImportAsync(_preview.Folder, new ImportOptions(opening), progress));
            _warnings.ItemsSource = r.Warnings;
            _recon.ItemsSource = r.Reconciliation.Select(x => new ReconRow(x.Account, Fmt.Money(x.SourceDt), Fmt.Money(x.SourceCt),
                Fmt.Money(x.TargetDt), Fmt.Money(x.TargetCt), x.Ok ? "✓" : "✗")).ToList();
            _progress.Text = $"Importat în {r.Duration.TotalSeconds:0} s: {r.Documents} documente, {r.Entries} înregistrări, {r.AnalyticItems} obiecte analitice; " +
                             (r.FailedDocuments > 0 ? $"{r.FailedDocuments} documente neimportate; " : "") +
                             (r.Reconciled ? (opening is null ? "rulajele coincid cu 1C pe toate conturile ✓" : "soldurile finale coincid cu 1C pe toate conturile ✓")
                                           : "⚠ există diferențe față de 1C (vezi tabelul)");
            _ws.NotifyCompaniesChanged();
            _ws.Services.Session.SelectCompany(r.CompanyId, r.CompanyName);
        }
        catch (Exception ex) { _progress.Text = ""; await Dialogs.ShowExceptionAsync(OwnerWindow, ex); _import.IsEnabled = true; }
    }
}
