using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>Bază pentru rapoarte: perioadă + „Generează”, tabel cu rânduri de total, drill-down cu Enter / dublu-clic.</summary>
public abstract class ReportViewBase<T> : ListViewBase<T> where T : class
{
    protected readonly Workspace Ws;
    protected readonly CalendarDatePicker From;
    protected readonly CalendarDatePicker To;
    protected readonly TextBlock Summary = new() { Margin = new Thickness(4, 2), FontWeight = Avalonia.Media.FontWeight.SemiBold };
    private bool _generated;

    protected ReportViewBase(Workspace ws, DateOnly? from, DateOnly? to)
    {
        Ws = ws;
        var wd = ws.Services.Session.WorkingDate;
        From = Pickers.DateBox(from ?? new DateOnly(wd.Year, wd.Month, 1));
        To = Pickers.DateBox(to ?? new DateOnly(wd.Year, wd.Month, 1).AddMonths(1).AddDays(-1));
        Toolbar.Children.Add(Label("Perioada:"));
        Toolbar.Children.Add(From);
        Toolbar.Children.Add(Label("–"));
        Toolbar.Children.Add(To);
        ws.DocumentsChanged += async (_, _) => { if (_generated) await RunAsync(ReloadAsync); };
    }

    protected void AddGenerateButton()
    {
        var b = new Button { Content = "Generează", Margin = new Thickness(8, 0, 0, 0), MinWidth = 0 };
        b.Click += async (_, _) => await RunAsync(ReloadAsync);
        Toolbar.Children.Add(b);
        Toolbar.Children.Add(FormBuilder.ToolButton("📋 Copiază", "Copiază tabelul în clipboard (pentru Excel)", () => _ = RunAsync(CopyAsync)));
        Toolbar.Children.Add(FormBuilder.ToolButton("🖨 Tipărește", "Forma de tipar a raportului (tipărire / PDF)", () => _ = ExecuteAsync(Cmd.Print)));
        AddExportAndColumns();
    }

    protected static TextBlock Label(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };

    protected override bool CanEdit => false;
    protected DateOnly FromDate => From.Value() ?? Ws.Services.Session.WorkingDate;
    protected DateOnly ToDate => To.Value() ?? Ws.Services.Session.WorkingDate;

    protected sealed override async Task<IReadOnlyList<T>> LoadAsync()
    {
        var rows = await GenerateAsync();
        _generated = true;
        return rows;
    }

    protected abstract Task<IReadOnlyList<T>> GenerateAsync();
    protected string ReportFooter { get; set; } = "";
    protected override string FooterText(IReadOnlyList<T> items) => ReportFooter;

    protected override string? PrintSubtitle => $"{Ws.Services.Session.CompanyName}, perioada {Fmt.Date(FromDate)} – {Fmt.Date(ToDate)}";
    protected override bool SupportsAdd => false;

    /// <summary>Copiază rândurile ca text separat prin tab (se lipește direct în Excel/LibreOffice).</summary>
    private async Task CopyAsync()
    {
        if (Grid.ItemsSource is not IEnumerable<T> rows || TopLevel.GetTopLevel(this)?.Clipboard is not { } cb) return;
        var cols = Grid.Columns.OfType<DataGridTextColumn>().ToList();
        var props = cols.Select(c => typeof(T).GetProperty(((Avalonia.Data.Binding)c.Binding!).Path)).ToList();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join('\t', cols.Select(c => c.Header)));
        foreach (var r in rows) sb.AppendLine(string.Join('\t', props.Select(p => p?.GetValue(r)?.ToString())));
        await cb.SetTextAsync(sb.ToString());
    }

    protected void OpenDocument(Guid id) => _ = RunAsync(() => DocumentForms.OpenAsync(Ws, id));
}

// ------------------------------------------------------------------ Balanța de verificare
public sealed class TrialBalanceView : ReportViewBase<TrialBalanceView.Row>
{
    public sealed record Row(Guid AccountId, string Code, string Name, string OpeningDt, string OpeningCt, string TurnoverDt, string TurnoverCt,
        string ClosingDt, string ClosingCt, bool IsTotal, bool IsGroup);

    private readonly ComboBox _level = new() { ItemsSource = new[] { "Conturi sintetice (nivel 1)", "Nivel 2", "Nivel 3" }, SelectedIndex = 0, Width = 190 };
    private readonly CheckBox _off = new() { Content = "Extrabilanțiere", IsChecked = true, Margin = new Thickness(6, 0) };

    public TrialBalanceView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Balanța de verificare — {ws.Services.Session.CompanyName}";
        Toolbar.Children.Add(_level);
        Toolbar.Children.Add(_off);
        AddGenerateButton();
        Grid.Columns.Add(Col("Cont", nameof(Row.Code), 80));
        Grid.Columns.Add(Col("Denumire", nameof(Row.Name), 0, minWidth: 180));
        Grid.Columns.Add(Col("Sold inițial Dt", nameof(Row.OpeningDt), 115, true));
        Grid.Columns.Add(Col("Sold inițial Ct", nameof(Row.OpeningCt), 115, true));
        Grid.Columns.Add(Col("Rulaj Dt", nameof(Row.TurnoverDt), 115, true));
        Grid.Columns.Add(Col("Rulaj Ct", nameof(Row.TurnoverCt), 115, true));
        Grid.Columns.Add(Col("Sold final Dt", nameof(Row.ClosingDt), 115, true));
        Grid.Columns.Add(Col("Sold final Ct", nameof(Row.ClosingCt), 115, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(1060, 560);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : r.IsGroup && r.Code.Contains('.') ? "group" : null;

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var tb = await Ws.Services.Reports.TrialBalanceAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate, _level.SelectedIndex + 1, _off.IsChecked == true);
        var rows = tb.Rows.Select(r => new Row(r.AccountId, r.Code, new string(' ', (r.Level - 1) * 3) + r.Name,
            Fmt.Money(r.OpeningDt), Fmt.Money(r.OpeningCt), Fmt.Money(r.TurnoverDt), Fmt.Money(r.TurnoverCt),
            Fmt.Money(r.ClosingDt), Fmt.Money(r.ClosingCt), false, r.IsGroup)).ToList();
        var t = tb.Total;
        rows.Add(new Row(Guid.Empty, "", "Total (bilanțier)", Fmt.MoneyZero(t.OpeningDt), Fmt.MoneyZero(t.OpeningCt), Fmt.MoneyZero(t.TurnoverDt),
            Fmt.MoneyZero(t.TurnoverCt), Fmt.MoneyZero(t.ClosingDt), Fmt.MoneyZero(t.ClosingCt), true, false));
        var balanced = t.OpeningDt == t.OpeningCt && t.TurnoverDt == t.TurnoverCt && t.ClosingDt == t.ClosingCt;
        ReportFooter = balanced ? $"Conturi: {rows.Count - 1}" : "⚠ Totalurile Dt și Ct nu coincid — rulați Service → Recalculare rulaje.";
        return rows;
    }

    /// <summary>Ca în 1C: din balanță, contul cu analitică se deschide în balanța pe cont (pe subconto), celelalte în fișa contului.</summary>
    protected override async Task EditAsync(Row item)
    {
        if (item.IsTotal) return;
        var acc = (await Ws.AccountsAsync()).First(a => a.Id == item.AccountId);
        if (acc.Subconto[0] is not null) Ws.Host.Open(new AccountSheetView(Ws, acc, FromDate, ToDate));
        else Ws.Host.Open(new AccountCardView(Ws, acc, FromDate, ToDate));
    }
}

// ------------------------------------------------------------------ Balanța pe cont (Оборотно-сальдовая ведомость по счету)
/// <summary>
/// Balanța unui cont desfășurată pe subconto (ex. 221.1: parteneri → contracte), ca „Оборотно-сальдовая ведомость по счету” din 1C:
/// sold inițial, rulaje și sold final pe fiecare valoare, cu „Total desfășurat” (Итого развернутое) și „Total” (Итого).
/// </summary>
public sealed class AccountSheetView : ReportViewBase<AccountSheetView.Row>
{
    public sealed record Row(int Level, Guid?[] Path, string Name, string OpeningDt, string OpeningCt, string TurnoverDt, string TurnoverCt,
        string ClosingDt, string ClosingCt, bool IsTotal);

    private ComboBox _account = new();
    private readonly ComboBox _depth = new() { ItemsSource = new[] { "Fără subconto", "Subconto 1", "Subconto 1 + 2", "Subconto 1 + 2 + 3" }, SelectedIndex = 2, Width = 150 };
    private readonly Account? _initial;

    public AccountSheetView(Workspace ws, Account? account = null, DateOnly? from = null, DateOnly? to = null) : base(ws, from, to)
    {
        _initial = account;
        Title = "Balanța pe cont (Оборотно-сальдовая ведомость по счету)";
        Toolbar.Children.Insert(0, Label("Cont:"));
        Toolbar.Children.Insert(1, _account);
        Toolbar.Children.Insert(2, _depth);
        AddGenerateButton();
        Grid.Columns.Add(Col("Subconto", nameof(Row.Name), 0, minWidth: 260));
        Grid.Columns.Add(Col("Sold inițial Dt", nameof(Row.OpeningDt), 112, true));
        Grid.Columns.Add(Col("Sold inițial Ct", nameof(Row.OpeningCt), 112, true));
        Grid.Columns.Add(Col("Rulaj Dt", nameof(Row.TurnoverDt), 112, true));
        Grid.Columns.Add(Col("Rulaj Ct", nameof(Row.TurnoverCt), 112, true));
        Grid.Columns.Add(Col("Sold final Dt", nameof(Row.ClosingDt), 112, true));
        Grid.Columns.Add(Col("Sold final Ct", nameof(Row.ClosingCt), 112, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(1100, 580);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : r.Level == 1 && _depth.SelectedIndex > 1 ? "group" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        if (Ws.SubcontoKinds.Count == 0) Ws.SubcontoKinds = await Ws.Services.Chart.SubcontoKindsAsync();
        var all = await Ws.AccountsAsync();
        var box = Pickers.AccountBox(all, false, 300);
        Toolbar.Children[1] = _account = box;
        box.SelectAccount(_initial?.Id ?? all.FirstOrDefault(a => a.Code == "221.1")?.Id ?? all.FirstOrDefault(a => a.Code == "221")?.Id);
        await ReloadAsync();
    });

    /// <summary>Suma ca în 1C: zero nu se afișează; negativul se afișează cu minus.</summary>
    private static string M(decimal v) => v == 0 ? "" : Fmt.MoneyZero(v);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_account.SelectedAccount() is not { } acc) return [];
        var sheet = await Ws.Services.BankCashReports.AccountSheetAsync(Ws.Services.Session.RequireCompany(), acc.Id, _depth.SelectedIndex, FromDate, ToDate);
        var kinds = sheet.Kinds.Count == 0 ? "" : " / " + string.Join(" / ", sheet.Kinds.Select(Ws.KindName));
        Title = $"Balanța pe cont: {acc.Code}{kinds}";
        Row R(AccountSheetRow x, bool total) => new(x.Level, x.Path, (x.Level > 1 ? new string(' ', (x.Level - 1) * 4) : "") + x.Name,
            M(x.OpeningDt), M(x.OpeningCt), M(x.TurnoverDt), M(x.TurnoverCt), M(x.ClosingDt), M(x.ClosingCt), total);
        var rows = sheet.Rows.Select(x => R(x, false)).ToList();
        if (sheet.Kinds.Count > 0) rows.Add(R(sheet.ExpandedTotal, true));
        rows.Add(R(sheet.Total, true));
        ReportFooter = $"{sheet.Account}; poziții pe primul nivel: {sheet.Rows.Count(r => r.Level == 1)}. Dublu-clic: fișa contului pentru valoarea aleasă.";
        return rows;
    }

    protected override async Task EditAsync(Row item)
    {
        if (item.IsTotal || _account.SelectedAccount() is not { } acc) return;
        // fișa contului filtrată pe valoarea subconto de pe nivelul rândului
        var value = item.Path.LastOrDefault();
        Ws.Host.Open(new AccountCardView(Ws, acc, FromDate, ToDate, value is { } v ? new SubcontoFilter(item.Level, v) : null));
        await Task.CompletedTask;
    }
}

// ------------------------------------------------------------------ Fișa contului
public sealed class AccountCardView : ReportViewBase<AccountCardView.Row>
{
    public sealed record Row(string Date, Guid? DocumentId, string Document, string? Content, string Corr, string? Subconto,
        string Dt, string Ct, string BalanceDt, string BalanceCt, bool IsTotal);

    private ComboBox _account = new();

    private readonly SubcontoFilter? _filter;

    public AccountCardView(Workspace ws, Account? account = null, DateOnly? from = null, DateOnly? to = null, SubcontoFilter? filter = null) : base(ws, from, to)
    {
        Title = "Fișa contului";
        _filter = filter;
        Toolbar.Children.Insert(0, Label("Cont:"));
        Toolbar.Children.Insert(1, _account);
        AddGenerateButton();
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 80));
        Grid.Columns.Add(Col("Document", nameof(Row.Document), 220));
        Grid.Columns.Add(Col("Conținut", nameof(Row.Content), 0, minWidth: 120));
        Grid.Columns.Add(Col("Cont coresp.", nameof(Row.Corr), 90));
        Grid.Columns.Add(Col("Subconto", nameof(Row.Subconto), 150));
        Grid.Columns.Add(Col("Debit", nameof(Row.Dt), 105, true));
        Grid.Columns.Add(Col("Credit", nameof(Row.Ct), 105, true));
        Grid.Columns.Add(Col("Sold Dt", nameof(Row.BalanceDt), 105, true));
        Grid.Columns.Add(Col("Sold Ct", nameof(Row.BalanceCt), 105, true));
        Grid.CanUserSortColumns = false;
        _initial = account;
    }

    private readonly Account? _initial;
    public override Size DefaultSize => new(1150, 560);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var accounts = await Ws.AccountsAsync();
        var box = Pickers.AccountBox(accounts, false);
        Toolbar.Children[1] = _account = box;
        if (_initial is not null) { box.SelectAccount(_initial.Id); await ReloadAsync(); }
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_account.SelectedAccount() is not { } acc) return [];
        // filtrul pe subconto se aplică doar contului pentru care a fost deschisă fișa (din balanța pe cont)
        var filter = _filter is not null && acc.Id == _initial?.Id ? _filter : null;
        var card = await Ws.Services.Reports.AccountCardAsync(Ws.Services.Session.RequireCompany(), acc.Id, FromDate, ToDate, filter);
        Title = $"Fișa contului {acc.Code}" + (filter is null ? "" : " — " + (card.Rows.FirstOrDefault()?.Subconto ?? "subconto selectat"));
        var rows = new List<Row>
        {
            new(Fmt.Date(card.From), null, "Sold inițial", null, "", null, "", "", Fmt.Money(card.OpeningDt), Fmt.Money(card.OpeningCt), true),
        };
        rows.AddRange(card.Rows.Select(r => new Row(Fmt.Date(r.Date), r.DocumentId, r.Document, r.Content, r.CorrAccount, r.Subconto,
            Fmt.Money(r.Dt), Fmt.Money(r.Ct), Fmt.Money(r.BalanceDt), Fmt.Money(r.BalanceCt), false)));
        rows.Add(new(Fmt.Date(card.To), null, "Rulaje și sold final", null, "", null, Fmt.MoneyZero(card.TurnoverDt), Fmt.MoneyZero(card.TurnoverCt),
            Fmt.Money(card.ClosingDt), Fmt.Money(card.ClosingCt), true));
        return rows;
    }

    protected override Task EditAsync(Row item)
    {
        if (item.DocumentId is { } id) OpenDocument(id);
        return Task.CompletedTask;
    }
}

// ------------------------------------------------------------------ Analiza contului
public sealed class AccountAnalysisView : ReportViewBase<AccountAnalysisView.Row>
{
    public sealed record Row(string Corr, string Name, string Dt, string Ct, bool IsTotal);

    private ComboBox _account = new();
    private readonly Account? _initial;

    public AccountAnalysisView(Workspace ws, Account? account = null) : base(ws, null, null)
    {
        Title = "Analiza contului";
        _initial = account;
        Toolbar.Children.Insert(0, Label("Cont:"));
        Toolbar.Children.Insert(1, _account);
        AddGenerateButton();
        Grid.Columns.Add(Col("Cont coresp.", nameof(Row.Corr), 100));
        Grid.Columns.Add(Col("Denumire", nameof(Row.Name), 0, minWidth: 200));
        Grid.Columns.Add(Col("Debit", nameof(Row.Dt), 130, true));
        Grid.Columns.Add(Col("Credit", nameof(Row.Ct), 130, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(800, 480);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var box = Pickers.AccountBox(await Ws.AccountsAsync(), false);
        Toolbar.Children[1] = _account = box;
        if (_initial is not null) { box.SelectAccount(_initial.Id); await ReloadAsync(); }
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_account.SelectedAccount() is not { } acc) return [];
        Title = $"Analiza contului {acc.Code}";
        var an = await Ws.Services.Reports.AccountAnalysisAsync(Ws.Services.Session.RequireCompany(), acc.Id, FromDate, ToDate);
        var rows = new List<Row> { new("", "Sold inițial", Fmt.Money(an.OpeningDt), Fmt.Money(an.OpeningCt), true) };
        rows.AddRange(an.Rows.Select(r => new Row(r.CorrAccount, r.CorrName, Fmt.Money(r.Dt), Fmt.Money(r.Ct), false)));
        rows.Add(new("", "Rulaje", Fmt.MoneyZero(an.TurnoverDt), Fmt.MoneyZero(an.TurnoverCt), true));
        rows.Add(new("", "Sold final", Fmt.Money(an.ClosingDt), Fmt.Money(an.ClosingCt), true));
        return rows;
    }
}

// ------------------------------------------------------------------ Registrul jurnal (înregistrări)
public sealed class EntryJournalView : ReportViewBase<EntryJournalView.Row>
{
    public sealed record Row(string Date, Guid DocumentId, string Document, int LineNo, string? Dt, string? DtSub, string? Ct, string? CtSub,
        string Amount, string Qty, string? Cur, string CurAmount, string? Content);

    private ComboBox _dt = new(), _ct = new();

    public EntryJournalView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Registrul jurnal al înregistrărilor — {ws.Services.Session.CompanyName}";
        Toolbar.Children.Add(Label("Dt:"));
        Toolbar.Children.Add(_dt);
        Toolbar.Children.Add(Label("Ct:"));
        Toolbar.Children.Add(_ct);
        AddGenerateButton();
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 80));
        Grid.Columns.Add(Col("Document", nameof(Row.Document), 200));
        Grid.Columns.Add(Col("Nr.", nameof(Row.LineNo), 40, true));
        Grid.Columns.Add(Col("Dt", nameof(Row.Dt), 70));
        Grid.Columns.Add(Col("Subconto Dt", nameof(Row.DtSub), 140));
        Grid.Columns.Add(Col("Ct", nameof(Row.Ct), 70));
        Grid.Columns.Add(Col("Subconto Ct", nameof(Row.CtSub), 140));
        Grid.Columns.Add(Col("Suma", nameof(Row.Amount), 105, true));
        Grid.Columns.Add(Col("Cant.", nameof(Row.Qty), 70, true));
        Grid.Columns.Add(Col("Val.", nameof(Row.Cur), 45));
        Grid.Columns.Add(Col("Suma val.", nameof(Row.CurAmount), 95, true));
        Grid.Columns.Add(Col("Conținut", nameof(Row.Content), 0, minWidth: 120));
    }

    public override Size DefaultSize => new(1250, 560);

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var acc = await Ws.AccountsAsync();
        var i = Toolbar.Children.IndexOf(_dt);
        Toolbar.Children[i] = _dt = Pickers.AccountBox(acc, true, 160);
        Toolbar.Children[i + 2] = _ct = Pickers.AccountBox(acc, true, 160);
        _dt.SelectedIndex = _ct.SelectedIndex = 0;
        await ReloadAsync();
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var rows = await Ws.Services.Reports.EntryJournalAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate,
            _dt.SelectedAccount()?.Id, _ct.SelectedAccount()?.Id);
        var list = rows.Select(r => new Row(Fmt.Date(r.Date), r.DocumentId, r.Document, r.LineNo, r.DebitAccount, r.DebitSubconto, r.CreditAccount,
            r.CreditSubconto, Fmt.Money(r.Amount), Fmt.Qty(r.Quantity), r.CurrencyCode, Fmt.Money(r.CurrencyAmount), r.Content)).ToList();
        ReportFooter = $"Înregistrări: {list.Count}   Total: {Fmt.MoneyZero(rows.Sum(r => r.Amount))}";
        return list;
    }

    protected override Task EditAsync(Row item) { OpenDocument(item.DocumentId); return Task.CompletedTask; }
}
