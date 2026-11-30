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
    private readonly Button _post = new() { Content = "Contabilizează" };
    private string _saved = "";
    protected bool Filling;

    protected DocFormBase(Workspace ws, DateOnly date, bool postable, bool printable)
    {
        Ws = ws;
        DateBox = Pickers.DateBox(date);
        HeaderPanel.Children.Add(new TextBlock { Text = "Nr.:", VerticalAlignment = VerticalAlignment.Center });
        HeaderPanel.Children.Add(NumberBox);
        HeaderPanel.Children.Add(new TextBlock { Text = "din", VerticalAlignment = VerticalAlignment.Center });
        HeaderPanel.Children.Add(DateBox);
        HeaderPanel.Children.Add(Status);
        var s = ws.Services.Session;
        var buttons = new List<Button>();
        if (postable)
        {
            var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = s.Can(Permissions.EditDocuments) && s.Can(Permissions.PostDocuments) };
            ToolTip.SetTip(ok, "Salvează, contabilizează și închide");
            ok.Click += async (_, _) => { if (await SaveAsync(true)) Close(); };
            buttons.Add(ok);
        }
        else
        {
            var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = s.Can(Permissions.EditDocuments) };
            ok.Click += async (_, _) => { if (await SaveAsync(false)) Close(); };
            buttons.Add(ok);
        }
        var save = new Button { Content = "Salvează", IsEnabled = s.Can(Permissions.EditDocuments) };
        save.Click += async (_, _) => await SaveAsync(IsPosted);
        buttons.Add(save);
        if (postable)
        {
            _post.IsEnabled = s.Can(Permissions.PostDocuments);
            _post.Click += async (_, _) => await TogglePostAsync();
            buttons.Add(_post);
        }
        if (printable)
        {
            var print = new Button { Content = "Tipărește" };
            print.Click += async (_, _) => await GuardAsync(PrintAsync);
            buttons.Add(print);
        }
        var close = new Button { Content = "Închide" };
        close.Click += (_, _) => Close();
        buttons.Add(close);
        Buttons = FormBuilder.Buttons([.. buttons]);
    }

    protected Control Buttons { get; }
    protected abstract DocumentHeader Header { get; }
    protected bool IsPosted => Header.Status == DocumentStatus.Posted;
    protected abstract string TypeTitle { get; }

    /// <summary>Asamblează conținutul: antet sus, corp, apoi eroarea și butoanele jos.</summary>
    protected void Compose(Control body, Control? footer = null)
    {
        var root = new DockPanel();
        var bottom = new StackPanel();
        if (footer is not null) bottom.Children.Add(footer);
        bottom.Children.Add(Error);
        bottom.Children.Add(Buttons);
        DockPanel.SetDock(HeaderPanel, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(HeaderPanel);
        root.Children.Add(bottom);
        root.Children.Add(body);
        Content = root;
    }

    protected void FillHeader()
    {
        NumberBox.Text = Header.Number;
        DateBox.SelectedDate = Header.DocDate.ToDateTime(TimeOnly.MinValue);
        Title = Header.IsNew ? $"{TypeTitle} (nou)" : $"{TypeTitle} nr. {Header.Number} din {Fmt.Date(Header.DocDate)}";
        Status.Text = Header.IsNew ? "" : IsPosted ? "✔ Contabilizat" : Header.IsMarkedDeleted ? "✖ Marcat pentru ștergere" : "Necontabilizat";
        _post.Content = IsPosted ? "Anulează contabilizarea" : "Contabilizează";
    }

    protected void ReadHeader()
    {
        Header.Number = NumberBox.Text?.Trim() ?? "";
        Header.DocDate = DateBox.Value() ?? Ws.Services.Session.WorkingDate;
    }

    /// <summary>Starea curentă a câmpurilor (pentru detectarea modificărilor).</summary>
    protected abstract string Snapshot();
    protected void MarkSaved() => _saved = Snapshot();
    protected bool IsDirty => Snapshot() != _saved;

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
            Ws.NotifyDocumentsChanged();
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
        if (Snapshot() == _saved) return true;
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
        var co = ws.Services.Session.RequireCompany();
        MdiView view = docType switch
        {
            DocumentTypes.BankStatement => new BankStatementView(ws, await ws.Services.BankCash.GetBankStatementAsync(co, id)),
            DocumentTypes.CashReceipt or DocumentTypes.CashPayment => new CashOrderView(ws, await ws.Services.BankCash.GetCashOrderAsync(co, id)),
            DocumentTypes.PaymentOrder => new PaymentOrderView(ws, await ws.Services.BankCash.GetPaymentOrderAsync(co, id)),
            _ when DocumentTypes.StockTypes.Contains(docType) => new StockDocView(ws, await ws.Services.Stock.GetAsync(co, id)),
            _ when DocumentTypes.AssetTypes.Contains(docType) => new AssetDocView(ws, await ws.Services.Assets.GetAsync(co, id)),
            _ when DocumentTypes.PayrollTypes.Contains(docType) => new PayrollDocView(ws, await ws.Services.Payroll.GetAsync(co, id)),
            _ when DocumentTypes.ClosingTypes.Contains(docType) => new ClosingDocView(ws, await ws.Services.Closing.GetAsync(co, id)),
            _ => new ManualOperationView(ws, await ws.Services.ManualOperations.GetAsync(co, id)),
        };
        ws.Host.Open(view, "doc:" + id);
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
