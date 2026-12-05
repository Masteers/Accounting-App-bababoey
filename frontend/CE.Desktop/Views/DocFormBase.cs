using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>
/// Bază pentru formularele de document: antet (număr, dată, stare), butoanele OK / Salvează / Contabilizează / Tipărește / Închide,
/// detectarea modificărilor și întrebarea „Salvați modificările?”.
/// </summary>
public abstract class DocFormBase : MdiView
{
    protected readonly Workspace Ws;
    protected readonly TextBox NumberBox = new() { Width = 110, Watermark = "(automat)" };
    protected readonly CalendarDatePicker DateBox;
    protected readonly TextBlock Status = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Bold, Margin = new Thickness(12, 0) };
    protected readonly TextBlock Error = new() { Classes = { "error" }, Margin = new Thickness(6, 0), MaxHeight = 90 };
    protected readonly StackPanel HeaderPanel = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(4) };
    private readonly TextBlock _docTitle = new() { Classes = { "docTitle" }, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>Comentariul documentului (1C: „Комментарий”), comun tuturor documentelor.</summary>
    protected readonly TextBox CommentBox = new() { MaxLength = 500 };
    private readonly TextBlock _author = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBlock _company = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private readonly Button _post = new() { Content = "Contabilizează" };
    private string _saved = "";
    protected bool Filling;

    protected DocFormBase(Workspace ws, DateOnly date, bool postable, bool printable)
    {
        Ws = ws;
        DateBox = Pickers.DateBox(date);
        // antet ca în formularele 1C: „<Documentul> nr. [....] din [data]”, cu titlul în roșu închis
        HeaderPanel.Children.Add(_docTitle);
        HeaderPanel.Children.Add(new TextBlock { Text = "nr.", Classes = { "docTitle" }, VerticalAlignment = VerticalAlignment.Center });
        HeaderPanel.Children.Add(NumberBox);
        HeaderPanel.Children.Add(new TextBlock { Text = "din", Classes = { "docTitle" }, VerticalAlignment = VerticalAlignment.Center });
        HeaderPanel.Children.Add(DateBox);
        HeaderPanel.Children.Add(Status);
        HeaderPanel.Children.Add(_company);
        _company.Text = "Firma: " + ws.Services.Session.CompanyName;
        _ = ShowCompanyAsync();
        var s = ws.Services.Session;
        var buttons = new List<Button>();
        var save = new Button { Content = "Salvează", IsEnabled = s.Can(Permissions.EditDocuments) };
        ToolTip.SetTip(save, "Salvează fără a închide (1C: „Записать”)");
        save.Click += async (_, _) => await SaveAsync(IsPosted);
        buttons.Add(save);
        if (printable)
        {
            var print = new Button { Content = "Tipărește" };
            ToolTip.SetTip(print, "Forma de tipar a documentului (Ctrl+P)");
            print.Click += async (_, _) => await GuardAsync(PrintAsync);
            buttons.Add(print);
        }
        var ok = new Button
        {
            Content = "OK", IsDefault = true,
            IsEnabled = s.Can(Permissions.EditDocuments) && (!postable || s.Can(Permissions.PostDocuments)),
        };
        ToolTip.SetTip(ok, postable ? "Salvează, contabilizează și închide" : "Salvează și închide");
        ok.Click += async (_, _) => { if (await SaveAsync(postable)) Close(); };
        buttons.Add(ok);
        if (postable)
        {
            _post.IsEnabled = s.Can(Permissions.PostDocuments);
            _post.Click += async (_, _) => await TogglePostAsync();
            buttons.Add(_post);
        }
        var close = new Button { Content = "Închide" };
        close.Click += (_, _) => Close();
        buttons.Add(close);
        _printable = printable;
        Buttons = FormBuilder.Buttons([.. buttons]);
    }

    protected Control Buttons { get; }

    /// <summary>Organizația și codul ei fiscal în antet.</summary>
    private async Task ShowCompanyAsync()
    {
        try
        {
            if (Ws.Services.Session.CompanyId is not { } id) return;
            var c = await Ws.Services.Companies.GetAsync(id);
            _company.Text = $"Organizația: {c.Name}" + (c.FiscalCode is { } f ? $", c/f {f}" : "") + (c.IsVatPayer ? $", cod TVA {c.VatCode}" : ", neplătitor de TVA");
        }
        catch { /* rămâne denumirea din sesiune */ }
    }
    private readonly bool _printable;

    public override bool Supports(string command) => command == Cmd.Print ? _printable : command is Cmd.Save;
    public override Task ExecuteAsync(string command) => command switch
    {
        Cmd.Print => GuardAsync(PrintAsync),
        Cmd.Save => SaveAsync(IsPosted),
        _ => Task.CompletedTask,
    };
    protected abstract DocumentHeader Header { get; }
    protected bool IsPosted => Header.Status == DocumentStatus.Posted;
    protected abstract string TypeTitle { get; }

    /// <summary>Asamblează conținutul: antet sus, corp, apoi eroarea și butoanele jos.</summary>
    protected void Compose(Control body, Control? footer = null)
    {
        var root = new DockPanel();
        var bottom = new StackPanel();
        if (footer is not null) bottom.Children.Add(footer);
        var comment = new DockPanel { Margin = new Thickness(4, 4, 4, 0) };
        var cl = new TextBlock { Text = "Comentariu:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(cl, Dock.Left);
        comment.Children.Add(cl);
        DockPanel.SetDock(_author, Dock.Right);
        comment.Children.Add(_author);
        comment.Children.Add(CommentBox);
        bottom.Children.Add(comment);
        bottom.Children.Add(Error);
        bottom.Children.Add(Buttons);
        DockPanel.SetDock(HeaderPanel, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(HeaderPanel);
        root.Children.Add(bottom);
        root.Children.Add(body);
        Content = root;
    }

    /// <summary>Documentul a fost salvat (ex. documentul pregătit din PDF se leagă de import).</summary>
    public event Action<DocumentHeader>? Saved;

    private readonly Button _pdf = new() { Content = "PDF original", IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private Guid? _pdfImport;
    private bool _pdfChecked;

    /// <summary>Documentele create din „Импорт из PDF” arată butonul „PDF original” (deschide importul cu previzualizarea).</summary>
    private async Task CheckPdfAsync()
    {
        try
        {
            if (Header.IsNew || !Ws.Services.Session.Can(Permissions.EditDocuments)) return;
            _pdfImport = await Ws.Services.PdfImport.FindByDocumentAsync(Header.CompanyId, Header.Id);
            _pdf.IsVisible = _pdfImport is not null;
        }
        catch { /* butonul rămâne ascuns */ }
    }

    protected void FillHeader()
    {
        if (!_pdfChecked)
        {
            _pdfChecked = true;
            HeaderPanel.Children.Add(_pdf);
            ToolTip.SetTip(_pdf, "Documentul a fost creat din PDF: deschide importul cu PDF-ul original");
            _pdf.Click += (_, _) => { if (_pdfImport is { } id) Ws.Host.Open(new PdfImportView(Ws, id), "pdf-import:" + Header.CompanyId); };
            _ = CheckPdfAsync();
        }
        NumberBox.Text = Header.Number;
        CommentBox.Text = Header.Comment;
        _docTitle.Text = TypeTitle;
        _author.Text = Header.IsNew ? $"Responsabil: {Ws.Services.Session.User?.FullName}"
            : $"Responsabil: {Header.AuthorName ?? "—"}" + (Header.CreatedAt is { } at ? $", introdus la {at.ToLocalTime():dd.MM.yyyy HH:mm}" : "");
        DateBox.SelectedDate = Header.DocDate.ToDateTime(TimeOnly.MinValue);
        Title = Header.IsNew ? $"{TypeTitle} (nou)" : $"{TypeTitle} nr. {Header.Number} din {Fmt.Date(Header.DocDate)}";
        Status.Text = Header.IsNew ? "Nou (nesalvat)" : IsPosted ? "✔ Contabilizat" : Header.IsMarkedDeleted ? "✖ Marcat pentru ștergere" : "Necontabilizat";
        _post.Content = IsPosted ? "Anulează contabilizarea" : "Contabilizează";
    }

    protected void ReadHeader()
    {
        Header.Number = NumberBox.Text?.Trim() ?? "";
        Header.DocDate = DateBox.Value() ?? Ws.Services.Session.WorkingDate;
        Header.Comment = string.IsNullOrWhiteSpace(CommentBox.Text) ? null : CommentBox.Text.Trim();
    }

    /// <summary>Starea curentă a câmpurilor (pentru detectarea modificărilor).</summary>
    protected abstract string Snapshot();
    private string FullSnapshot() => Snapshot() + "\u0001" + CommentBox.Text?.Trim();
    protected void MarkSaved() => _saved = FullSnapshot();
    protected bool IsDirty => FullSnapshot() != _saved;

    /// <summary>Citește câmpurile în document și îl salvează (cu sau fără contabilizare); întoarce documentul reîncărcat.</summary>
    protected abstract Task SaveCoreAsync(bool post);
    protected abstract Task ReloadCoreAsync();
    protected virtual Task PrintAsync() => Task.CompletedTask;

    protected async Task<bool> SaveAsync(bool post)
    {
        Error.Text = "";
        try
        {
            ReadHeader();
            await SaveCoreAsync(post);
            MarkSaved();
            Saved?.Invoke(Header);
            Ws.NotifyDocumentsChanged();
            _ = CheckPdfAsync();
            return true;
        }
        catch (ValidationException ex) { Error.Text = string.Join("\n", ex.Errors); return false; }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); return false; }
    }

    private async Task TogglePostAsync()
    {
        if (!IsPosted) { await SaveAsync(true); return; }
        await GuardAsync(async () =>
        {
            await Ws.Services.Posting.UnpostAsync(Header.CompanyId, Header.Id);
            await ReloadCoreAsync();
            MarkSaved();
            Ws.NotifyDocumentsChanged();
        });
    }

    public override async Task<bool> CanCloseAsync()
    {
        if (FullSnapshot() == _saved) return true;
        return await Dialogs.YesNoCancelAsync(OwnerWindow, "Documentul a fost modificat. Salvați modificările?") switch
        {
            DialogResult.Yes => await SaveAsync(IsPosted),
            DialogResult.No => true,
            _ => false,
        };
    }

    protected async Task GuardAsync(Func<Task> a)
    {
        try { await a(); } catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }

    protected static TextBlock L(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
}

/// <summary>Deschide formularul potrivit tipului de document.</summary>
public static class DocumentForms
{
    public static async Task OpenAsync(Workspace ws, Guid id) =>
        await OpenAsync(ws, id, await ws.Services.Documents.TypeOfAsync(ws.Services.Session.RequireCompany(), id));

    public static async Task OpenAsync(Workspace ws, Guid id, string docType)
    {
        if (ws.Host.TryActivate("doc:" + id)) return;
        ws.Host.Open(await LoadAsync(ws, id, docType, copy: false), "doc:" + id);
    }

    /// <summary>Copierea unui document (1C: „Копировать”): aceleași date, antet nou (fără număr, data de lucru, necontabilizat).</summary>
    public static async Task OpenCopyAsync(Workspace ws, Guid id, string docType) => ws.Host.Open(await LoadAsync(ws, id, docType, copy: true));

    /// <summary>Copie salvată direct (necontabilizată), fără a deschide formularul — pentru copierea mai multor documente.</summary>
    public static async Task SaveCopyAsync(Workspace ws, Guid id, string docType)
    {
        var co = ws.Services.Session.RequireCompany();
        DocumentHeader Fresh(DocumentHeader h) => CopyHeader(h, co, ws.Services.Session.WorkingDate, id);
        switch (docType)
        {
            case DocumentTypes.BankStatement:
            { var d = await ws.Services.BankCash.GetBankStatementAsync(co, id); d.Header = Fresh(d.Header); await ws.Services.BankCash.SaveBankStatementAsync(d, false); break; }
            case DocumentTypes.CashReceipt or DocumentTypes.CashPayment:
            { var d = await ws.Services.BankCash.GetCashOrderAsync(co, id); d.Header = Fresh(d.Header); await ws.Services.BankCash.SaveCashOrderAsync(d, false); break; }
            case DocumentTypes.PaymentOrder:
            { var d = await ws.Services.BankCash.GetPaymentOrderAsync(co, id); d.Header = Fresh(d.Header); await ws.Services.BankCash.SavePaymentOrderAsync(d); break; }
            case var t when DocumentTypes.StockTypes.Contains(t):
            { var d = await ws.Services.Stock.GetAsync(co, id); d.Header = Fresh(d.Header); await ws.Services.Stock.SaveAsync(d, false); break; }
            case var t when DocumentTypes.AssetTypes.Contains(t):
            { var d = await ws.Services.Assets.GetAsync(co, id); d.Header = Fresh(d.Header); await ws.Services.Assets.SaveAsync(d, false); break; }
            case var t when DocumentTypes.PayrollTypes.Contains(t):
            { var d = await ws.Services.Payroll.GetAsync(co, id); d.Header = Fresh(d.Header); await ws.Services.Payroll.SaveAsync(d, false); break; }
            case var t when DocumentTypes.ClosingTypes.Contains(t):
            { var d = await ws.Services.Closing.GetAsync(co, id); d.Header = Fresh(d.Header); await ws.Services.Closing.SaveAsync(d, false); break; }
            default:
            {
                var d = await ws.Services.ManualOperations.GetAsync(co, id);
                await ws.Services.ManualOperations.SaveAsync(new ManualOperation { Header = Fresh(d.Header), Lines = d.Lines.Select(l => l.Clone()).ToList() });
                break;
            }
        }
    }

    /// <summary>
    /// Antetul copiei: același tip (o achiziție rămâne achiziție), aceeași firmă, data de lucru, număr nou (atribuit la salvare),
    /// necontabilizat, cu trimitere la original. Copia nu preia înregistrările, mișcările de stoc sau de bani ale originalului.
    /// </summary>
    public static DocumentHeader CopyHeader(DocumentHeader h, Guid companyId, DateOnly workingDate, Guid sourceId) => new()
    {
        // un document importat din 1C se copiază ca operație (rândurile Dt/Ct), păstrând tipul 1C de origine
        CompanyId = companyId, DocType = h.DocType == DocumentTypes.Import1C ? DocumentTypes.ManualOperation : h.DocType, DocDate = workingDate, Comment = h.Comment,
        CopiedFromId = sourceId, SourceType = h.SourceType,
    };

    private static async Task<MdiView> LoadAsync(Workspace ws, Guid id, string docType, bool copy)
    {
        var co = ws.Services.Session.RequireCompany();
        DocumentHeader Fresh(DocumentHeader h) => copy ? CopyHeader(h, co, ws.Services.Session.WorkingDate, id) : h;
        switch (docType)
        {
            case DocumentTypes.BankStatement:
            { var d = await ws.Services.BankCash.GetBankStatementAsync(co, id); d.Header = Fresh(d.Header); return new BankStatementView(ws, d); }
            case DocumentTypes.CashReceipt or DocumentTypes.CashPayment:
            { var d = await ws.Services.BankCash.GetCashOrderAsync(co, id); d.Header = Fresh(d.Header); return new CashOrderView(ws, d); }
            case DocumentTypes.PaymentOrder:
            { var d = await ws.Services.BankCash.GetPaymentOrderAsync(co, id); d.Header = Fresh(d.Header); return new PaymentOrderView(ws, d); }
            case var t when DocumentTypes.StockTypes.Contains(t):
            { var d = await ws.Services.Stock.GetAsync(co, id); d.Header = Fresh(d.Header); return new StockDocView(ws, d); }
            case var t when DocumentTypes.AssetTypes.Contains(t):
            { var d = await ws.Services.Assets.GetAsync(co, id); d.Header = Fresh(d.Header); return new AssetDocView(ws, d); }
            case var t when DocumentTypes.PayrollTypes.Contains(t):
            { var d = await ws.Services.Payroll.GetAsync(co, id); d.Header = Fresh(d.Header); return new PayrollDocView(ws, d); }
            case var t when DocumentTypes.ClosingTypes.Contains(t):
            { var d = await ws.Services.Closing.GetAsync(co, id); d.Header = Fresh(d.Header); return new ClosingDocView(ws, d); }
            default:
            {
                var d = await ws.Services.ManualOperations.GetAsync(co, id);
                if (copy) d = new ManualOperation { Header = Fresh(d.Header), Lines = d.Lines.Select(l => l.Clone()).ToList() };
                return new ManualOperationView(ws, d);
            }
        }
    }

    public static MdiView New(Workspace ws, string docType)
    {
        var co = ws.Services.Session.RequireCompany();
        var date = ws.Services.Session.WorkingDate;
        DocumentHeader H() => new() { CompanyId = co, DocType = docType, DocDate = date };
        return docType switch
        {
            DocumentTypes.BankStatement => new BankStatementView(ws, new BankStatement { Header = H(), Lines = [new BankLine()] }),
            DocumentTypes.CashReceipt or DocumentTypes.CashPayment => new CashOrderView(ws, new CashOrder { Header = H() }),
            DocumentTypes.PaymentOrder => new PaymentOrderView(ws, new PaymentOrder { Header = H() }),
            _ when DocumentTypes.StockTypes.Contains(docType) => new StockDocView(ws, new StockDocument { Header = H() }),
            DocumentTypes.Depreciation => new AssetDocView(ws, new AssetDocument { Header = new DocumentHeader { CompanyId = co, DocType = docType, DocDate = new DateOnly(date.Year, date.Month, 1).AddMonths(1).AddDays(-1) } }),
            _ when DocumentTypes.AssetTypes.Contains(docType) => new AssetDocView(ws, new AssetDocument { Header = H() }),
            DocumentTypes.Payroll => new PayrollDocView(ws, new PayrollDocument
            {
                Header = new DocumentHeader { CompanyId = co, DocType = docType, DocDate = new DateOnly(date.Year, date.Month, 1).AddMonths(1).AddDays(-1) },
                Month = new DateOnly(date.Year, date.Month, 1),
            }),
            DocumentTypes.PayrollPayment => new PayrollDocView(ws, new PayrollDocument { Header = H(), Month = new DateOnly(date.Year, date.Month, 1) }),
            DocumentTypes.PeriodClosing => new ClosingDocView(ws, new ClosingDocument { Header = new DocumentHeader { CompanyId = co, DocType = docType, DocDate = new DateOnly(date.Year, 12, 31) } }),
            DocumentTypes.ResultTransfer => new ClosingDocView(ws, new ClosingDocument { Header = new DocumentHeader { CompanyId = co, DocType = docType, DocDate = new DateOnly(date.Year, 1, 1) } }),
            DocumentTypes.FxRevaluation => new ClosingDocView(ws, new ClosingDocument { Header = new DocumentHeader { CompanyId = co, DocType = docType, DocDate = new DateOnly(date.Year, date.Month, 1).AddMonths(1).AddDays(-1) } }),
            _ => new ManualOperationView(ws, ManualOperationView.New(ws)),
        };
    }
}
