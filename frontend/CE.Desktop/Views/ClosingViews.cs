using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>Închiderea conturilor de venituri și cheltuieli / reevaluarea valutară / transferul rezultatului.</summary>
public sealed class ClosingDocView : DocFormBase
{
    public sealed record Row(int No, string? Dt, string? DtSub, string? Ct, string? CtSub, string Amount, string? Cur, string? Content);

    private ClosingDocument _doc;
    private readonly string _type;
    private ComboBox _result = new(), _gain = new(), _loss = new();
    private readonly CheckBox _transfer = new() { Content = "Trece și rezultatul net în 333.1 (profit) / 333.2 (pierdere)" };
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserSortColumns = false };
    private readonly TextBlock _info = new() { Margin = new Thickness(6, 2), FontWeight = Avalonia.Media.FontWeight.SemiBold };
    private readonly Grid _form;

    public ClosingDocView(Workspace ws, ClosingDocument doc) : base(ws, doc.Header.DocDate, postable: true, printable: false)
    {
        _doc = doc;
        _type = doc.Header.DocType;
        var f = new FormBuilder();
        if (_type == DocumentTypes.PeriodClosing) f.Row("Contul rezultatului:", _result).Row("", _transfer);
        if (_type == DocumentTypes.FxRevaluation) f.Row("Venituri din diferențe de curs:", _gain).Row("Cheltuieli din diferențe de curs:", _loss);
        f.Row("", new TextBlock
        {
            TextWrapping = Avalonia.Media.TextWrapping.Wrap, Foreground = Avalonia.Media.Brushes.DimGray,
            Text = _type switch
            {
                DocumentTypes.PeriodClosing => "Soldurile tuturor conturilor de venituri (6) și cheltuieli (7) la data documentului se închid pe contul rezultatului (ca documentul 1C ЗакрытиеКвартала).",
                DocumentTypes.FxRevaluation => "Soldurile conturilor valutare se reevaluează la cursul oficial valabil la data documentului (Nomenclatoare → Valute → Curs BNM).",
                _ => "Soldul 333.1 (profit) trece în 332.1, soldul 333.2 (pierdere) în 332.2 — de regulă la 1 ianuarie a anului următor.",
            },
        });
        _form = f.Build();
        foreach (var (h, p, w, num) in new[] { ("Nr", "No", 36, true), ("Dt", "Dt", 75, false), ("Subconto Dt", "DtSub", 150, false), ("Ct", "Ct", 75, false),
                     ("Subconto Ct", "CtSub", 150, false), ("Suma", "Amount", 120, true), ("Val.", "Cur", 45, false), ("Conținut", "Content", 0, false) })
        {
            var c = new DataGridTextColumn { Header = h, Binding = new Avalonia.Data.Binding(p), Width = w == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(w) };
            if (num) c.CellStyleClasses.Add("num");
            _grid.Columns.Add(c);
        }
        var preview = new Button { Content = "Previzualizează înregistrările", MinWidth = 0, Margin = new Thickness(6, 2) };
        preview.Click += async (_, _) => await GuardAsync(PreviewAsync);
        var body = new DockPanel();
        var top = new StackPanel { Children = { _form, new StackPanel { Orientation = Orientation.Horizontal, Children = { preview, _info } } } };
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        body.Children.Add(_grid);
        Compose(body);
    }

    public override Size DefaultSize => new(1050, 560);
    protected override DocumentHeader Header => _doc.Header;
    protected override string TypeTitle => DocumentTypes.NameOf(_type);

    private void Swap(ref ComboBox field, ComboBox box)
    {
        var i = _form.Children.IndexOf(field);
        if (i < 0) { field = box; return; }
        Grid.SetRow(box, Grid.GetRow(field)); Grid.SetColumn(box, 1); box.Margin = field.Margin;
        _form.Children[i] = box;
        field = box;
    }

    public override void OnOpened() => _ = GuardAsync(async () =>
    {
        var all = await Ws.AccountsAsync();
        Swap(ref _result, Pickers.AccountBox(AccountFilters.Leaves(all, "351"), false, 300));
        Swap(ref _gain, Pickers.AccountBox(AccountFilters.Leaves(all, "622", "612"), false, 300));
        Swap(ref _loss, Pickers.AccountBox(AccountFilters.Leaves(all, "722", "714"), false, 300));
        _result.SelectAccount(_doc.ResultAccountId ?? all.FirstOrDefault(a => a.Code == "351")?.Id);
        _gain.SelectAccount(_doc.FxGainAccountId ?? all.FirstOrDefault(a => a.Code == "622.1")?.Id);
        _loss.SelectAccount(_doc.FxLossAccountId ?? all.FirstOrDefault(a => a.Code == "722.1")?.Id);
        await FillAsync();
        MarkSaved();
    });

    private async Task FillAsync()
    {
        FillHeader();
        _transfer.IsChecked = _doc.TransferNet;
        if (IsPosted)
        {
            var j = await Ws.Services.Reports.EntryJournalAsync(Header.CompanyId, Header.DocDate, Header.DocDate);
            Show(j.Where(x => x.DocumentId == Header.Id).ToList(), "Înregistrările contabilizate");
        }
        else { _grid.ItemsSource = null; _info.Text = ""; }
    }

    private void Read()
    {
        ReadHeader();
        _doc.ResultAccountId = _result.SelectedAccount()?.Id;
        _doc.TransferNet = _transfer.IsChecked == true;
        _doc.FxGainAccountId = _gain.SelectedAccount()?.Id;
        _doc.FxLossAccountId = _loss.SelectedAccount()?.Id;
    }

    private void Show(IReadOnlyList<JournalRow> rows, string title)
    {
        var n = 0;
        _grid.ItemsSource = rows.Select(r => new Row(++n, r.DebitAccount, r.DebitSubconto, r.CreditAccount, r.CreditSubconto, Fmt.MoneyZero(r.Amount), r.CurrencyCode, r.Content)).ToList();
        _info.Text = $"{title}: {rows.Count}, total {Fmt.MoneyZero(rows.Sum(r => r.Amount))}";
    }

    private async Task PreviewAsync()
    {
        Read();
        Show(await Ws.Services.Closing.PreviewAsync(_doc), "Înregistrări care se vor genera");
    }

    protected override string Snapshot() => JsonSerializer.Serialize(new { n = NumberBox.Text, d = DateBox.SelectedDate, r = _result.SelectedAccount()?.Id, t = _transfer.IsChecked,
        g = _gain.SelectedAccount()?.Id, l = _loss.SelectedAccount()?.Id });

    protected override async Task SaveCoreAsync(bool post)
    {
        Read();
        _doc = await Ws.Services.Closing.SaveAsync(_doc, post);
        await FillAsync();
    }

    protected override async Task ReloadCoreAsync()
    {
        _doc = await Ws.Services.Closing.GetAsync(Header.CompanyId, Header.Id);
        await FillAsync();
    }
}

/// <summary>Bilanțul sau Situația de profit și pierdere (structură configurabilă).</summary>
public sealed class FinancialStatementView : ReportViewBase<FinancialStatementView.Row>
{
    public sealed record Row(string Code, string Name, string Previous, string Current, bool IsTotal);

    private readonly string _report;

    public FinancialStatementView(Workspace ws, string report) : base(ws, null, null)
    {
        _report = report;
        var y = ws.Services.Session.WorkingDate.Year;
        From.SelectedDate = new DateTime(y, 1, 1);
        To.SelectedDate = new DateTime(y, 12, 31);
        Title = (report == "BS" ? "Bilanțul" : "Situația de profit și pierdere") + $" — {ws.Services.Session.CompanyName}";
        AddGenerateButton();
        Toolbar.Children.Add(FormBuilder.ToolButton("⚙ Structura", "Liniile și formulele raportului", () => Ws.Host.Open(new ReportLinesView(Ws, _report), "report-lines:" + _report)));
        Grid.Columns.Add(Col("Cod", nameof(Row.Code), 60));
        Grid.Columns.Add(Col("Indicator", nameof(Row.Name), 0, minWidth: 380));
        Grid.Columns.Add(Col(report == "BS" ? "La începutul perioadei" : "Anul precedent", nameof(Row.Previous), 160, true));
        Grid.Columns.Add(Col(report == "BS" ? "La sfârșitul perioadei" : "Perioada curentă", nameof(Row.Current), 160, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(980, 600);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        if ((await Ws.Services.Financial.LinesAsync(Ws.Services.Session.RequireCompany(), _report)).Count == 0 && Ws.Services.Session.Can(Permissions.EditChart))
            await Ws.Services.Financial.EnsureDefaultsAsync(Ws.Services.Session.RequireCompany());
        await ReloadAsync();
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var s = await Ws.Services.Financial.ComputeAsync(Ws.Services.Session.RequireCompany(), _report, FromDate, ToDate);
        ReportFooter = string.Join("  ", s.Notes.Select(n => "⚠ " + n));
        return s.Rows.Where(r => r.IsTotal || r.Previous != 0 || r.Current != 0)
            .Select(r => new Row(r.Code, r.Name, r.IsTotal ? Fmt.MoneyZero(r.Previous) : Fmt.Money(r.Previous), r.IsTotal ? Fmt.MoneyZero(r.Current) : Fmt.Money(r.Current), r.IsTotal)).ToList();
    }
}

public sealed class ReportLinesView : ListViewBase<ReportLine>
{
    private readonly Workspace _ws;
    private readonly string _report;

    public ReportLinesView(Workspace ws, string report)
    {
        _ws = ws;
        _report = report;
        Title = $"Structura: {(report == "BS" ? "Bilanțul" : "Situația de profit și pierdere")}";
        AddStandardButtons(CanEdit);
        if (CanEdit) Toolbar.Children.Add(FormBuilder.ToolButton("⇩ Structura implicită", "Generează liniile din planul de conturi (doar dacă lipsesc)", () => _ = RunAsync(async () =>
        {
            var n = await _ws.Services.Financial.EnsureDefaultsAsync(_ws.Services.Session.RequireCompany());
            await Dialogs.InfoAsync(OwnerWindow, n == 0 ? "Structura există deja." : $"Au fost create {n} linii.");
            await ReloadAsync();
        })));
        Grid.Columns.Add(Col("Ordine", nameof(ReportLine.Sort), 60, true));
        Grid.Columns.Add(Col("Cod", nameof(ReportLine.Code), 70));
        Grid.Columns.Add(Col("Denumire", nameof(ReportLine.Name), 0, minWidth: 300));
        Grid.Columns.Add(Col("Formula", nameof(ReportLine.Formula), 320));
        Footer.Text = "Formula: BAL:211 (sold), -BAL:311, CT:611 (rulaj creditor), DT:711 (rulaj debitor), L:A (altă linie). Del = ștergere.";
    }

    public override Size DefaultSize => new(1000, 520);
    protected override bool CanEdit => _ws.Services.Session.Can(Permissions.EditChart);
    protected override Func<ReportLine, object>? KeyOf => l => l.Id;
    protected override string? RowClass(ReportLine l) => l.IsTotal ? "group" : null;
    protected override string FooterText(IReadOnlyList<ReportLine> items) => Footer.Text ?? "";
    protected override Task<IReadOnlyList<ReportLine>> LoadAsync() => _ws.Services.Financial.LinesAsync(_ws.Services.Session.RequireCompany(), _report);

    protected override async Task AddAsync() => await EditAsync(new ReportLine { Report = _report, Sort = (Selected?.Sort ?? 0) + 5 });

    protected override async Task EditAsync(ReportLine l)
    {
        var code = await Dialogs.PromptAsync(OwnerWindow, "Linie de raport", "Cod:", l.Code);
        if (code is null) return;
        var name = await Dialogs.PromptAsync(OwnerWindow, "Linie de raport", "Denumire:", l.Name);
        if (name is null) return;
        var formula = await Dialogs.PromptAsync(OwnerWindow, "Linie de raport", "Formula (ex. BAL:211 BAL:217 sau L:A L:B):", l.Formula);
        if (formula is null) return;
        await _ws.Services.Financial.SaveLineAsync(_ws.Services.Session.RequireCompany(),
            new ReportLine { Id = l.Id, Report = _report, Sort = l.Sort, Code = code, Name = name, Formula = formula, IsTotal = formula.Contains("L:") });
        await ReloadAsync();
    }

    protected override async Task ToggleDeleteAsync(ReportLine l)
    {
        if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Ștergeți linia „{l.Code} {l.Name}”?")) return;
        await _ws.Services.Financial.DeleteLineAsync(_ws.Services.Session.RequireCompany(), l.Id);
        await ReloadAsync();
    }
}

public sealed class GeneralLedgerView : ReportViewBase<GeneralLedgerView.Row>
{
    public sealed record Row(string Month, string Od, string Oc, string Td, string Tc, string Cd, string Cc, bool IsTotal);

    private ComboBox _account = new();
    private readonly NumericUpDown _year = new() { Minimum = 1990, Maximum = 2999, FormatString = "0", Width = 110 };

    public GeneralLedgerView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Cartea mare — {ws.Services.Session.CompanyName}";
        Toolbar.Children.Clear();
        Toolbar.Children.Add(Label("Cont:"));
        Toolbar.Children.Add(_account);
        Toolbar.Children.Add(Label("Anul:"));
        Toolbar.Children.Add(_year);
        _year.Value = ws.Services.Session.WorkingDate.Year;
        AddGenerateButton();
        Grid.Columns.Add(Col("Luna", nameof(Row.Month), 0, minWidth: 140));
        foreach (var (h, p) in new[] { ("Sold inițial Dt", "Od"), ("Sold inițial Ct", "Oc"), ("Rulaj Dt", "Td"), ("Rulaj Ct", "Tc"), ("Sold final Dt", "Cd"), ("Sold final Ct", "Cc") })
            Grid.Columns.Add(Col(h, p, 120, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(1000, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var all = await Ws.AccountsAsync();
        Toolbar.Children[1] = _account = Pickers.AccountBox(all, false, 300);
        _account.SelectAccount(all.FirstOrDefault(a => a.Code == "221")?.Id);
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_account.SelectedAccount() is not { } a) return [];
        var y = (int)(_year.Value ?? DateTime.Today.Year);
        var rows = await Ws.Services.Financial.GeneralLedgerAsync(Ws.Services.Session.RequireCompany(), a.Id, y);
        Title = $"Cartea mare — {a.Code} {a.NameRo}, {y}";
        ReportFooter = "";
        static string M(decimal v) => Fmt.Money(v);
        var list = rows.Select(r => new Row(CE.Platform.Periods.PeriodMath.MonthName(r.Month), M(r.OpeningDt), M(r.OpeningCt), M(r.TurnoverDt), M(r.TurnoverCt), M(r.ClosingDt), M(r.ClosingCt), false)).ToList();
        list.Add(new Row("Total an", M(rows[0].OpeningDt), M(rows[0].OpeningCt), Fmt.MoneyZero(rows.Sum(r => r.TurnoverDt)), Fmt.MoneyZero(rows.Sum(r => r.TurnoverCt)), M(rows[^1].ClosingDt), M(rows[^1].ClosingCt), true));
        return list;
    }
}

/// <summary>Șahmatka: rulajele între conturile sintetice (lista perechilor; tipărirea o arată ca matrice Dt × Ct).</summary>
public sealed class CorrespondenceView : ReportViewBase<CorrespondenceView.Row>
{
    public sealed record Row(string Debit, string Credit, string Amount, bool IsTotal);

    private IReadOnlyList<CorrespondenceRow> _data = [];

    public CorrespondenceView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Șahmatka (rulaje între conturi) — {ws.Services.Session.CompanyName}";
        AddGenerateButton();
        Grid.Columns.Add(Col("Debit", nameof(Row.Debit), 100));
        Grid.Columns.Add(Col("Credit", nameof(Row.Credit), 100));
        Grid.Columns.Add(Col("Suma", nameof(Row.Amount), 160, true));
    }

    public override Size DefaultSize => new(520, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        _data = await Ws.Services.Financial.CorrespondenceAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate);
        ReportFooter = "„Tipărește” afișează matricea Dt × Ct.";
        return _data.Select(r => new Row(r.Debit, r.Credit, Fmt.MoneyZero(r.Amount), false))
            .Append(new Row("", "Total", Fmt.MoneyZero(_data.Sum(r => r.Amount)), true)).ToList();
    }

    protected override Task PrintAsync()
    {
        var dts = _data.Select(r => r.Debit).Distinct().Order(StringComparer.Ordinal).ToList();
        var cts = _data.Select(r => r.Credit).Distinct().Order(StringComparer.Ordinal).ToList();
        var map = _data.ToDictionary(r => (r.Debit, r.Credit), r => r.Amount);
        var sb = new StringBuilder($"<h1>Șahmatka</h1><p style='text-align:center'>{Print.H(Ws.Services.Session.CompanyName)}, {Fmt.Date(FromDate)} – {Fmt.Date(ToDate)}</p>");
        sb.Append("<table style='font-size:8pt'><tr><th>Dt \\ Ct</th>").Append(string.Concat(cts.Select(c => $"<th>{Print.H(c)}</th>"))).Append("<th>Total Dt</th></tr>");
        foreach (var d in dts)
        {
            sb.Append($"<tr><th>{Print.H(d)}</th>");
            foreach (var c in cts) sb.Append($"<td class='num'>{(map.TryGetValue((d, c), out var v) ? Fmt.Money(v) : "")}</td>");
            sb.Append($"<td class='num'><b>{Fmt.MoneyZero(_data.Where(r => r.Debit == d).Sum(r => r.Amount))}</b></td></tr>");
        }
        sb.Append("<tr class='total'><th>Total Ct</th>").Append(string.Concat(cts.Select(c => $"<td class='num'>{Fmt.MoneyZero(_data.Where(r => r.Credit == c).Sum(r => r.Amount))}</td>")))
          .Append($"<td class='num'>{Fmt.MoneyZero(_data.Sum(r => r.Amount))}</td></tr></table>");
        Print.Open("Sahmatka", sb.ToString());
        return Task.CompletedTask;
    }
}
