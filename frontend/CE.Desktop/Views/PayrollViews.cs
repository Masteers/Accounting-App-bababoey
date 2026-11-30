using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>Service → Parametrii de salarizare: cotele și scutirile cu data de la care sunt valabile și sursa lor.</summary>
public sealed class PayrollParamsView : ListViewBase<PayrollParamsView.Row>
{
    public sealed record Row(PayrollParam Param, string Name, string ValidFrom, string Value, string? Source);

    private readonly Workspace _ws;

    public PayrollParamsView(Workspace ws)
    {
        _ws = ws;
        Title = $"Parametrii de salarizare — {ws.Services.Session.CompanyName}";
        if (CanEdit)
        {
            Toolbar.Children.Add(FormBuilder.ToolButton("➕ Valoare nouă", "Adaugă o valoare valabilă de la o dată (Ins)", () => _ = RunAsync(AddAsync)));
            Toolbar.Children.Add(FormBuilder.ToolButton("⇩ Valori implicite", "Completează parametrii lipsă cu valorile implicite (de verificat)", () => _ = RunAsync(DefaultsAsync)));
        }
        Toolbar.Children.Add(FormBuilder.ToolButton("⟳ Actualizează", "F5", () => _ = RunAsync(ReloadAsync)));
        Grid.Columns.Add(Col("Parametru", nameof(Row.Name), 0, minWidth: 260));
        Grid.Columns.Add(Col("Valabil de la", nameof(Row.ValidFrom), 100));
        Grid.Columns.Add(Col("Valoarea", nameof(Row.Value), 110, true));
        Grid.Columns.Add(Col("Sursa", nameof(Row.Source), 360));
        Footer.Text = "Cotele legale se schimbă: verificați valorile cu Codul fiscal și legile anuale ale bugetelor CNAS/CNAM.";
    }

    public override Size DefaultSize => new(980, 460);
    protected override bool CanEdit => _ws.Services.Session.Can(Permissions.EditCompanies);
    protected override string? RowClass(Row r) => r.Source?.Contains("DE VERIFICAT") == true ? "deleted" : null;
    protected override string FooterText(IReadOnlyList<Row> items) =>
        items.Any(i => i.Source?.Contains("DE VERIFICAT") == true)
            ? "⚠ Unele valori sunt implicite (gri) și trebuie verificate cu legislația în vigoare; adăugați valoarea confirmată cu sursa ei."
            : $"Înregistrări: {items.Count}";

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        var order = CE.Infrastructure.Payroll.PayrollService.Defaults.Select(d => d.Key).ToList();
        return (await _ws.Services.Payroll.ParamsAsync(_ws.Services.Session.RequireCompany()))
            .OrderBy(p => order.IndexOf(p.Key)).ThenByDescending(p => p.ValidFrom)
            .Select(p => new Row(p, p.Name, Fmt.Date(p.ValidFrom), p.Value.ToString("#,##0.####", System.Globalization.CultureInfo.GetCultureInfo("ro-RO")), p.Source)).ToList();
    }

    protected override Task AddAsync()
    {
        _ws.Host.Open(new PayrollParamFormView(_ws, Selected?.Param));
        return Task.CompletedTask;
    }

    protected override Task EditAsync(Row item) => AddAsync();

    private async Task DefaultsAsync()
    {
        var n = await _ws.Services.Payroll.EnsureDefaultsAsync(_ws.Services.Session.RequireCompany());
        await Dialogs.InfoAsync(OwnerWindow, n == 0 ? "Toți parametrii sunt deja completați."
            : $"Au fost adăugați {n} parametri cu valori implicite, valabili de la 01.01.2026. Verificați-i cu legislația în vigoare înainte de calculul salariilor.");
        await ReloadAsync();
    }
}

public sealed class PayrollParamFormView : MdiView
{
    private readonly Workspace _ws;
    private readonly ComboBox _key = new() { Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CalendarDatePicker _from;
    private readonly TextBox _value = new() { Width = 140, HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _source = new() { Watermark = "ex. Legea nr. … / Codul fiscal art. 33, în vigoare din …" };
    private readonly TextBlock _error = new() { Classes = { "error" } };

    public PayrollParamFormView(Workspace ws, PayrollParam? from)
    {
        _ws = ws;
        Title = "Parametru de salarizare";
        _from = Pickers.DateBox(from?.ValidFrom ?? new DateOnly(ws.Services.Session.WorkingDate.Year, 1, 1));
        var defs = CE.Infrastructure.Payroll.PayrollService.Defaults;
        _key.ItemsSource = defs.Select(d => d.Name).ToList();
        _key.SelectedIndex = Math.Max(0, Array.FindIndex(defs, d => d.Key == from?.Key));
        _value.Text = from?.Value.ToString("0.####", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"));
        var ok = new Button { Content = "Salvează", IsDefault = true };
        var close = new Button { Content = "Închide" };
        ok.Click += async (_, _) =>
        {
            _error.Text = "";
            if (Fmt.Parse(_value.Text) is not { } v) { _error.Text = "Valoare incorectă."; return; }
            try
            {
                await ws.Services.Payroll.SetParamAsync(ws.Services.Session.RequireCompany(), defs[_key.SelectedIndex].Key, _from.Value() ?? ws.Services.Session.WorkingDate, v, _source.Text);
                if (ws.Host.Windows.FirstOrDefault(w => w.View is PayrollParamsView)?.View is PayrollParamsView list) await list.ReloadAsync();
                Close();
            }
            catch (ValidationException ex) { _error.Text = string.Join("\n", ex.Errors); }
            catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
        };
        close.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Children =
            {
                new FormBuilder().Row("Parametrul:", _key).Row("Valabil de la:", _from).Row("Valoarea:", _value).Row("Sursa:", _source).Build(),
                _error, FormBuilder.Buttons(ok, close),
            },
        };
    }

    public override Size DefaultSize => new(620, 280);
}

/// <summary>Calculul salariului pe lună / plata salariului.</summary>
public sealed class PayrollDocView : DocFormBase
{
    public sealed record LineRow(int No, string Employee, string Norm, string Worked, string Base, string Bonus, string Gross, string Cnam, string Exemption,
        string Tax, string Net, string Cnas);

    private PayrollDocument _doc;
    private readonly bool _calc;
    private PayrollRates? _rates;
    private Dictionary<Guid, CatalogItem> _emps = [];
    private IReadOnlyList<Account> _all = [];
    private readonly CalendarDatePicker _month = new() { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "MM.yyyy", Width = 150 };
    private ComboBox _payAcc = new();
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, CanUserSortColumns = false, MinHeight = 160 };
    private ComboBox _emp = new(), _exp = new();
    private readonly TextBox _norm = N(70), _worked = N(70), _base = N(110), _bonus = N(110), _net = N(120);
    private readonly WrapPanel _editor = new();
    private readonly TextBlock _total = new() { FontWeight = Avalonia.Media.FontWeight.Bold, Margin = new Thickness(6, 2) };
    private static TextBox N(double w) => new() { Width = w, HorizontalContentAlignment = HorizontalAlignment.Right };

    public PayrollDocView(Workspace ws, PayrollDocument doc) : base(ws, doc.Header.DocDate, postable: true, printable: doc.Header.DocType == DocumentTypes.Payroll)
    {
        _doc = doc;
        _calc = doc.Header.DocType == DocumentTypes.Payroll;
        HeaderPanel.Children.Add(L("Luna:"));
        HeaderPanel.Children.Add(_month);
        if (!_calc) { HeaderPanel.Children.Add(L("Plătit din contul:")); HeaderPanel.Children.Add(_payAcc); }
        var cols = _calc
            ? new (string, string, double)[] { ("Nr", "No", 36), ("Angajat", "Employee", 0), ("Zile normă", "Norm", 70), ("Lucrate", "Worked", 65), ("Salariu bază", "Base", 100),
                ("Premii", "Bonus", 90), ("Brut", "Gross", 100), ("CNAM", "Cnam", 85), ("Scutiri", "Exemption", 85), ("Impozit", "Tax", 85), ("Net", "Net", 100), ("CNAS", "Cnas", 90) }
            : [("Nr", "No", 36), ("Angajat", "Employee", 0), ("Suma plătită", "Net", 140)];
        foreach (var (h, p, w) in cols)
        {
            var c = new DataGridTextColumn { Header = h, Binding = new Avalonia.Data.Binding(p), Width = w == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(w) };
            if (p != "Employee") c.CellStyleClasses.Add("num");
            if (w == 0) c.MinWidth = 180;
            _grid.Columns.Add(c);
        }
        _grid.SelectionChanged += (_, _) => FillEditor();
        _grid.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Insert) { AddLine(); e.Handled = true; }
            else if (e.Key == Key.Delete) { DeleteLine(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        bar.Children.Add(FormBuilder.ToolButton(_calc ? "⚙ Completează" : "⇩ Completează datoriile",
            _calc ? "Toți angajații activi, cu salariul din fișă și zilele lucrătoare ale lunii" : "Suma datorată fiecărui angajat (sold 531.1) la data documentului",
            () => _ = GuardAsync(FillAsync)));
        bar.Children.Add(FormBuilder.ToolButton("➕ Rând", "Ins", AddLine));
        bar.Children.Add(FormBuilder.ToolButton("✖ Șterge rândul", "Del", DeleteLine));
        foreach (var tb in new[] { _norm, _worked, _base, _bonus, _net }) tb.TextChanged += (_, _) => Apply();
        var body = new DockPanel();
        var bottom = new StackPanel
        {
            Children =
            {
                new Border { BorderBrush = Avalonia.Media.Brushes.Silver, BorderThickness = new Thickness(1), Padding = new Thickness(4), Child = _editor }, _total,
                new TextBlock
                {
                    Margin = new Thickness(6, 0), Foreground = Avalonia.Media.Brushes.DimGray, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Text = _calc ? "Brut = salariu × zile lucrate / zile normă + premii; CNAM și impozitul se rețin; CNAS se calculează pentru angajator. Cotele: Service → Parametrii de salarizare."
                                 : "Plata: Dt 531.1 / Ct contul ales (card 244.2, casă 241.1, bancă 242.1).",
                },
            },
        };
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        body.Children.Add(bar);
        body.Children.Add(bottom);
        body.Children.Add(_grid);
        Compose(body);
    }

    public override Size DefaultSize => new(1200, 620);
    protected override DocumentHeader Header => _doc.Header;
    protected override string TypeTitle => DocumentTypes.NameOf(_doc.Header.DocType);
    private DateOnly Month => _month.Value() is { } m ? new DateOnly(m.Year, m.Month, 1) : new DateOnly(Header.DocDate.Year, Header.DocDate.Month, 1);

    public override void OnOpened() => _ = GuardAsync(async () =>
    {
        var co = Header.CompanyId;
        _all = await Ws.AccountsAsync();
        _emps = (await Ws.Services.Catalogs.ListAsync(co, "employee", false)).ToDictionary(e => e.Base.Id);
        var choices = new List<AnalyticChoice> { new(null) };
        choices.AddRange(_emps.Values.OrderBy(e => e.Base.Name).Select(e => new AnalyticChoice(e.Base)));
        _emp = new ComboBox { ItemsSource = choices, Width = 260, IsTextSearchEnabled = true };
        _emp.SelectionChanged += (_, _) => { if (!Filling) OnEmployee(); };
        _exp = Pickers.AccountBox(AccountFilters.Leaves(_all, "711", "712", "713", "811", "821"), true, 230);
        _exp.SelectionChanged += (_, _) => Apply();
        var i = HeaderPanel.Children.IndexOf(_payAcc);
        if (i >= 0)
        {
            HeaderPanel.Children[i] = _payAcc = Pickers.AccountBox(AccountFilters.Leaves(_all, "241", "242", "244"), false, 260);
            _payAcc.SelectAccount(_doc.PaymentAccountId ?? _all.FirstOrDefault(a => a.Code == "244.2")?.Id);
        }
        void Add(string l, Control c) { _editor.Children.Add(L(l)); _editor.Children.Add(c); }
        Add("Angajat:", _emp);
        if (_calc) { Add("Cont cheltuieli:", _exp); Add("Zile normă:", _norm); Add("Lucrate:", _worked); Add("Salariu bază:", _base); Add("Premii:", _bonus); }
        else Add("Suma:", _net);
        if (_doc.Month == default) _doc.Month = new DateOnly(Header.DocDate.Year, Header.DocDate.Month, 1);
        _month.SelectedDate = _doc.Month.ToDateTime(TimeOnly.MinValue);
        _month.SelectedDateChanged += async (_, _) => await GuardAsync(LoadRatesAsync);
        await LoadRatesAsync();
        Fill();
        MarkSaved();
    });

    private async Task LoadRatesAsync()
    {
        if (!_calc) return;
        try { _rates = await Ws.Services.Payroll.RatesAtAsync(Header.CompanyId, Month.AddMonths(1).AddDays(-1)); Error.Text = ""; }
        catch (CE.Platform.Common.DomainException ex) { _rates = null; Error.Text = ex.Message; }
        Recompute();
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
    }

    private EmployeeExemptions Ex(Guid? id) => id is { } x && _emps.TryGetValue(x, out var e)
        ? new(e["personal_exemption"] as bool? ?? true, e["increased_exemption"] as bool? ?? false, e["spouse_exemption"] as bool? ?? false, (int)(e["dependents"] as decimal? ?? 0))
        : new(true, false, false, 0);

    private void Recompute()
    {
        if (!_calc || _rates is null) return;
        foreach (var l in _doc.Lines) PayrollCalc.Compute(l, _rates, Ex(l.EmployeeId));
    }

    private async Task FillAsync()
    {
        ReadHeader();
        var lines = _calc ? await Ws.Services.Payroll.FillAsync(Header.CompanyId, Month) : await Ws.Services.Payroll.FillPaymentAsync(Header.CompanyId, Header.DocDate);
        _doc.Lines = lines.ToList();
        if (lines.Count == 0) await Dialogs.InfoAsync(OwnerWindow, _calc ? "Nu există angajați activi în această lună." : "Nu există salarii datorate la această dată.");
        Filling = true;
        try { Refresh(0); } finally { Filling = false; }
        FillEditor();
    }

    private void OnEmployee()
    {
        if (Current is not { } l || _emp.AnalyticId() is not { } id) { Apply(); return; }
        l.EmployeeId = id;
        var e = _emps[id];
        if (_calc)
        {
            l.BaseSalary = e["base_salary"] as decimal? ?? l.BaseSalary;
            l.ExpenseAccountId = e["expense_account_id"] as Guid? ?? l.ExpenseAccountId ?? _all.FirstOrDefault(a => a.Code == "713.1.1")?.Id;
            if (l.NormDays == 0) l.NormDays = l.WorkedDays = PayrollCalc.WeekdaysIn(Month);
        }
        Recompute();
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
        FillEditor();
    }

    private void Fill()
    {
        Filling = true;
        try { FillHeader(); Recompute(); Refresh(0); } finally { Filling = false; }
        FillEditor();
    }

    private string Name(Guid? id) => id is { } x && _emps.TryGetValue(x, out var e) ? e.Base.Name : "";

    private void Refresh(int select)
    {
        var n = 0;
        static string M(decimal v) => Fmt.Money(v);
        _grid.ItemsSource = _doc.Lines.Select(l => new LineRow(++n, Name(l.EmployeeId), l.NormDays.ToString("0.#"), l.WorkedDays.ToString("0.#"), M(l.BaseSalary),
            M(l.Bonus), M(l.Gross), M(l.Cnam), M(l.Exemption), M(l.IncomeTax), Fmt.MoneyZero(l.Net), M(l.Cnas))).ToList();
        _grid.SelectedIndex = _doc.Lines.Count == 0 ? -1 : Math.Clamp(select, 0, _doc.Lines.Count - 1);
        _editor.IsEnabled = _doc.Lines.Count > 0;
        _total.Text = _calc
            ? $"Brut: {Fmt.MoneyZero(_doc.Lines.Sum(l => l.Gross))}   CNAM: {Fmt.MoneyZero(_doc.Lines.Sum(l => l.Cnam))}   Impozit: {Fmt.MoneyZero(_doc.Lines.Sum(l => l.IncomeTax))}   " +
              $"Net de plată: {Fmt.MoneyZero(_doc.Lines.Sum(l => l.Net))}   CNAS angajator: {Fmt.MoneyZero(_doc.Lines.Sum(l => l.Cnas))}"
            : $"Total de plată: {Fmt.MoneyZero(_doc.Lines.Sum(l => l.Net))}";
    }

    private PayrollLine? Current => _grid.SelectedIndex >= 0 && _grid.SelectedIndex < _doc.Lines.Count ? _doc.Lines[_grid.SelectedIndex] : null;

    private void FillEditor()
    {
        if (Current is not { } l) return;
        var was = Filling;
        Filling = true;
        try
        {
            _emp.SelectAnalytic(l.EmployeeId);
            _exp.SelectAccount(l.ExpenseAccountId);
            _norm.Text = l.NormDays.ToString("0.#"); _worked.Text = l.WorkedDays.ToString("0.#");
            _base.Text = Fmt.MoneyZero(l.BaseSalary); _bonus.Text = l.Bonus == 0 ? "" : Fmt.MoneyZero(l.Bonus);
            _net.Text = Fmt.MoneyZero(l.Net);
        }
        finally { Filling = was; }
    }

    private void Apply()
    {
        if (Filling) return;
        if (Current is { } l)
        {
            l.EmployeeId = _emp.AnalyticId();
            var errors = false;
            decimal P(TextBox t) { var v = Fmt.Parse(t.Text); if (v is null) errors = true; return v ?? 0; }
            if (_calc)
            {
                l.ExpenseAccountId = _exp.SelectedAccount()?.Id;
                l.NormDays = P(_norm); l.WorkedDays = P(_worked); l.BaseSalary = P(_base); l.Bonus = P(_bonus);
                Recompute();
            }
            else l.Net = P(_net);
            Error.Text = errors ? "Număr incorect." : _rates is null && _calc ? Error.Text : "";
        }
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
    }

    private void AddLine()
    {
        _doc.Lines.Add(new PayrollLine());
        Refresh(_doc.Lines.Count - 1);
        FillEditor();
        _emp.Focus();
    }

    private void DeleteLine()
    {
        if (Current is null) return;
        var i = _grid.SelectedIndex;
        _doc.Lines.RemoveAt(i);
        Refresh(i);
        FillEditor();
    }

    protected override string Snapshot() => JsonSerializer.Serialize(new { n = NumberBox.Text, d = DateBox.SelectedDate, m = _month.SelectedDate, p = _payAcc.SelectedAccount()?.Id, _doc.Lines });

    protected override async Task SaveCoreAsync(bool post)
    {
        _doc.Month = Month;
        _doc.PaymentAccountId = _calc ? null : _payAcc.SelectedAccount()?.Id;
        _doc = await Ws.Services.Payroll.SaveAsync(_doc, post);
        Fill();
    }

    protected override async Task ReloadCoreAsync()
    {
        _doc = await Ws.Services.Payroll.GetAsync(Header.CompanyId, Header.Id);
        Fill();
    }

    protected override async Task PrintAsync()
    {
        if ((Header.IsNew || IsDirty) && !await SaveAsync(IsPosted)) return;
        var company = await Ws.Services.Companies.GetAsync(Header.CompanyId);
        var r = await Print.ResponsiblesAsync(Ws, Header.DocDate);
        string H(string? s) => Print.H(s);
        string M(decimal v) => Fmt.MoneyZero(v);
        var sb = new StringBuilder($"<p><b>{H(company.Name)}</b>, cod fiscal {H(company.FiscalCode)}</p><h1>STATUL DE PLATĂ nr. {H(Header.Number)}</h1>");
        sb.Append($"<p style=\"text-align:center\">pentru luna {Fmt.Date(_doc.Month)[3..]}</p><table><tr><th>Nr</th><th>Angajat</th><th>Zile</th><th>Brut</th><th>CNAM</th><th>Scutiri</th><th>Impozit</th><th>Net</th><th>Semnătura</th></tr>");
        var n = 0;
        foreach (var l in _doc.Lines)
            sb.Append($"<tr><td class='num'>{++n}</td><td>{H(Name(l.EmployeeId))}</td><td class='num'>{l.WorkedDays:0.#}/{l.NormDays:0.#}</td><td class='num'>{M(l.Gross)}</td>" +
                      $"<td class='num'>{M(l.Cnam)}</td><td class='num'>{M(l.Exemption)}</td><td class='num'>{M(l.IncomeTax)}</td><td class='num'>{M(l.Net)}</td><td style='width:90px'></td></tr>");
        sb.Append($"<tr class='total'><td colspan='3'>Total</td><td class='num'>{M(_doc.Lines.Sum(l => l.Gross))}</td><td class='num'>{M(_doc.Lines.Sum(l => l.Cnam))}</td>" +
                  $"<td class='num'>{M(_doc.Lines.Sum(l => l.Exemption))}</td><td class='num'>{M(_doc.Lines.Sum(l => l.IncomeTax))}</td><td class='num'>{M(_doc.Lines.Sum(l => l.Net))}</td><td></td></tr></table>");
        sb.Append($"<p>Contribuția CNAS a angajatorului: <b>{M(_doc.Lines.Sum(l => l.Cnas))} lei</b>. Net de plată: <b>{H(AmountInWords.Lei(_doc.Lines.Sum(l => l.Net)))}</b>.</p>");
        sb.Append($"<table class='sign'><tr><td>Conducător: <span class='line'>{H(r.Director)}</span></td><td>Contabil-șef: <span class='line'>{H(r.ChiefAccountant)}</span></td></tr></table>");
        foreach (var l in _doc.Lines)   // fluturașii
            sb.Append($"<div class='cut'></div><h2>Fluturaș — {H(Name(l.EmployeeId))}, {Fmt.Date(_doc.Month)[3..]}</h2><table>" +
                      $"<tr><td>Zile lucrate / normă</td><td class='num'>{l.WorkedDays:0.#} / {l.NormDays:0.#}</td></tr><tr><td>Salariu de bază</td><td class='num'>{M(l.BaseSalary)}</td></tr>" +
                      $"<tr><td>Premii</td><td class='num'>{M(l.Bonus)}</td></tr><tr><td><b>Calculat (brut)</b></td><td class='num'><b>{M(l.Gross)}</b></td></tr>" +
                      $"<tr><td>Prima CNAM reținută</td><td class='num'>{M(l.Cnam)}</td></tr><tr><td>Scutiri aplicate</td><td class='num'>{M(l.Exemption)}</td></tr>" +
                      $"<tr><td>Impozit pe venit reținut</td><td class='num'>{M(l.IncomeTax)}</td></tr><tr class='total'><td>De plată (net)</td><td class='num'>{M(l.Net)}</td></tr></table>");
        Print.Open($"Stat de plata {Header.Number}", sb.ToString());
    }
}

public sealed class PayrollSummaryView : ReportViewBase<PayrollSummaryView.Row>
{
    public sealed record Row(string Employee, string Gross, string Cnam, string Tax, string Net, string Cnas, string Paid, string Owed, bool IsTotal);

    public PayrollSummaryView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Situația salariilor — {ws.Services.Session.CompanyName}";
        From.IsVisible = false;
        Toolbar.Children[0] = Label("Luna:");
        Toolbar.Children.Remove(Toolbar.Children[2]);
        To.CustomDateFormatString = "MM.yyyy";
        AddGenerateButton();
        Grid.Columns.Add(Col("Angajat", nameof(Row.Employee), 0, minWidth: 200));
        foreach (var (h, p) in new[] { ("Brut", "Gross"), ("CNAM", "Cnam"), ("Impozit", "Tax"), ("Net calculat", "Net"), ("CNAS angajator", "Cnas"), ("Plătit în lună", "Paid"), ("Datorat la sfârșit", "Owed") })
            Grid.Columns.Add(Col(h, p, 115, true));
    }

    public override Size DefaultSize => new(1100, 480);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var rows = await Ws.Services.Payroll.SummaryAsync(Ws.Services.Session.RequireCompany(), ToDate);
        ReportFooter = "„Datorat” = soldul creditor al contului 531.1 pe angajat la sfârșitul lunii.";
        static string M(decimal v) => Fmt.MoneyZero(v);
        var list = rows.Select(r => new Row(r.Employee, M(r.Gross), M(r.Cnam), M(r.IncomeTax), M(r.Net), M(r.Cnas), M(r.Paid), M(r.Owed), false)).ToList();
        list.Add(new Row("Total", M(rows.Sum(r => r.Gross)), M(rows.Sum(r => r.Cnam)), M(rows.Sum(r => r.IncomeTax)), M(rows.Sum(r => r.Net)), M(rows.Sum(r => r.Cnas)),
            M(rows.Sum(r => r.Paid)), M(rows.Sum(r => r.Owed)), true));
        return list;
    }
}
