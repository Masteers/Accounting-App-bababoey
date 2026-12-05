using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Common;

namespace CE.Desktop.Views;

/// <summary>Formular de listă generic pentru orice nomenclator descris în CatalogRegistry.</summary>
public sealed class CatalogListView : ListViewBase<CatalogListView.Row>
{
    public sealed class Row(CatalogItem item, string[] cells)
    {
        public CatalogItem Item { get; } = item;
        public Guid Id => Item.Base.Id;
        public string Code => Item.Base.Code;
        public string Name => Item.Base.Name;
        public string C0 => cells.ElementAtOrDefault(0) ?? "";
        public string C1 => cells.ElementAtOrDefault(1) ?? "";
        public string C2 => cells.ElementAtOrDefault(2) ?? "";
        public string C3 => cells.ElementAtOrDefault(3) ?? "";
        public string C4 => cells.ElementAtOrDefault(4) ?? "";
    }

    private readonly Workspace _ws;
    private readonly CatalogDef _def;
    private readonly List<FieldDef> _listFields;
    private readonly TextBox _search = new() { Watermark = "Caută…", Width = 200 };
    private readonly CheckBox _showDeleted = new() { Content = "Afișează marcate", Margin = new Thickness(8, 0) };

    public CatalogListView(Workspace ws, string kind)
    {
        _ws = ws;
        _def = CatalogRegistry.Get(kind);
        Title = $"{_def.Title} — {ws.Services.Session.CompanyName}";
        AddStandardButtons(CanEdit);
        Toolbar.Children.Add(_search);
        Toolbar.Children.Add(_showDeleted);
        SearchBox = _search;
        BottomBar(kind);
        _search.TextChanged += async (_, _) => await RunAsync(ReloadAsync);
        _showDeleted.IsCheckedChanged += async (_, _) => await RunAsync(ReloadAsync);
        // prima coloană: pictograma elementului (ca în nomenclatoarele 1C); marcat pentru ștergere = cruce roșie
        Grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "", Width = new DataGridLength(24), CanUserSort = false,
            CellTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Row>((r, _) => r is null ? null
                : new Border { Padding = new Thickness(2, 0), Child = Icons.Get(r.Item.Base.IsMarkedDeleted ? "delete" : "element") }),
        });
        Grid.Columns.Add(Col("Cod", nameof(Row.Code), 80));
        Grid.Columns.Add(Col("Denumire", nameof(Row.Name), 0, minWidth: 200));
        _listFields = _def.Fields.Where(f => f.InList).Take(5).ToList();
        for (var i = 0; i < _listFields.Count; i++)
            Grid.Columns.Add(Col(_listFields[i].Label, "C" + i, _listFields[i].Type == FieldType.Bool ? 70 : 140, _listFields[i].Type == FieldType.Decimal));
        ws.AnalyticsChanged += async (_, k) => { if (k == kind) await RunAsync(ReloadAsync); };
    }

    public override Size DefaultSize => new(Math.Min(1150, 520 + 140 * _listFields.Count), 480);
    protected override bool CanEdit => _ws.Services.Session.Can(Permissions.EditAnalytics);
    protected override bool SupportsCopy => true;
    protected override string? PrintSubtitle => _ws.Services.Session.CompanyName;

    /// <summary>Butoanele de jos ale formei de listă (ca „Остатки / Закрыть” din 1C): soldurile elementului selectat și închiderea.</summary>
    private void BottomBar(string kind)
    {
        var buttons = new List<Button>();
        if (kind is "accountable" or "item" or "material")
        {
            var bal = new Button { Content = "Solduri" };
            ToolTip.SetTip(bal, kind == "accountable" ? "Stocurile gestiunii selectate" : "Soldul articolului selectat pe gestiuni");
            bal.Click += (_, _) => _ = RunAsync(BalancesAsync);
            buttons.Add(bal);
        }
        else if (kind == "counterparty")
        {
            var act = new Button { Content = "Act de verificare" };
            act.Click += (_, _) => { if (Selected is { } r) _ws.Host.Open(new ReconciliationActView(_ws, r.Id)); };
            buttons.Add(act);
        }
        var close = new Button { Content = "Închide" };
        close.Click += (_, _) => Close();
        buttons.Add(close);
        SetBottom(FormBuilder.Buttons([.. buttons]));
    }

    private async Task BalancesAsync()
    {
        if (!_ws.Services.Session.Can(Permissions.ViewReports)) { await Dialogs.InfoAsync(OwnerWindow, "Nu aveți dreptul de a vedea rapoartele."); return; }
        if (Selected is not { } r) { await Dialogs.InfoAsync(OwnerWindow, "Selectați un element din listă."); return; }
        _ws.Host.Open(_def.Kind == "accountable"
            ? new StockBalanceView(_ws, warehouse: r.Id)
            : new StockBalanceView(_ws, item: r.Id, account: _def.Kind == "material" ? "211" : "217"));
    }

    /// <summary>
    /// Copiere (F9): element nou cu aceleași atribute (unitate, tip, cotă TVA, preț, conturi...); codul intern se atribuie la salvare.
    /// Identificatorii care trebuie să rămână unici (cod fiscal, IBAN, IDNP, cod de bare, număr de inventar) nu se copiază.
    /// </summary>
    protected override Task CopyAsync(Row r)
    {
        var copy = CopyOf(_def, r.Item);
        _ws.Host.Open(new CatalogFormView(_ws, _def, copy));
        return Task.CompletedTask;
    }

    public static CatalogItem CopyOf(CatalogDef def, CatalogItem src)
    {
        var copy = new CatalogItem
        {
            Base = new AnalyticItem { KindCode = def.Kind, Name = src.Base.Name },
            Values = new Dictionary<string, object?>(src.Values),
        };
        foreach (var f in def.Fields.Where(f => f.Unique)) copy.Values.Remove(f.Column);
        return copy;
    }

    protected override Func<Row, object>? KeyOf => r => r.Id;
    protected override string? RowClass(Row r) => r.Item.Base.IsMarkedDeleted ? "deleted" : null;

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        var items = await _ws.Services.Catalogs.ListAsync(_ws.Services.Session.RequireCompany(), _def.Kind, _showDeleted.IsChecked == true);
        var refs = new Dictionary<string, IReadOnlyList<AnalyticItem>>();
        foreach (var f in _listFields.Where(f => f.Type == FieldType.Reference))
            refs[f.RefKind!] = await _ws.AnalyticsAsync(f.RefKind!);
        if (_listFields.Any(f => f.Type == FieldType.Account))
            refs["@accounts"] = (await _ws.AccountsAsync()).Select(a => new AnalyticItem { Id = a.Id, Code = a.Code, Name = a.NameRo }).ToList();
        var q = _search.Text?.Trim();
        return items
            .Where(i => string.IsNullOrEmpty(q) || i.Base.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Base.Code.Contains(q)
                        || _listFields.Any(f => i[f.Column]?.ToString()?.Contains(q, StringComparison.OrdinalIgnoreCase) == true))
            .Select(i => new Row(i, _listFields.Select(f => CatalogFormView.Display(f, i[f.Column], refs)).ToArray())).ToList();
    }

    protected override Task AddAsync()
    {
        _ws.Host.Open(new CatalogFormView(_ws, _def, new CatalogItem { Base = new AnalyticItem { KindCode = _def.Kind } }));
        return Task.CompletedTask;
    }

    protected override Task EditAsync(Row r)
    {
        if (!_ws.Host.TryActivate("catalog:" + r.Id))
            _ws.Host.Open(new CatalogFormView(_ws, _def, r.Item), "catalog:" + r.Id);
        return Task.CompletedTask;
    }

    protected override async Task ToggleDeleteAsync(Row r)
    {
        var b = r.Item.Base;
        if (!await Dialogs.ConfirmAsync(OwnerWindow, b.IsMarkedDeleted ? $"Demarcați „{b.Name}”?" : $"Marcați „{b.Name}” pentru ștergere?")) return;
        await _ws.Services.Analytics.SetMarkedDeletedAsync(_ws.Services.Session.RequireCompany(), b.Id, !b.IsMarkedDeleted);
        _ws.NotifyAnalyticsChanged(_def.Kind);
    }
}

/// <summary>Formularul unui element de nomenclator, construit din descrierea atributelor.</summary>
public sealed class CatalogFormView : MdiView
{
    private readonly Workspace _ws;
    private readonly CatalogDef _def;
    private CatalogItem _item;
    private readonly TextBox _code = new() { Width = 140, HorizontalAlignment = HorizontalAlignment.Left, Watermark = "(automat)" };
    private readonly TextBox _name = new();
    private readonly Dictionary<string, Control> _fields = [];
    private readonly TextBlock _error = new() { Classes = { "error" }, Margin = new Thickness(6, 0) };
    private string _saved = "";

    /// <summary>După salvare (ex. „Creează nou” dintr-o factură: elementul nou se pune direct în document).</summary>
    public event EventHandler<CatalogItem>? Saved;

    public CatalogFormView(Workspace ws, CatalogDef def, CatalogItem item)
    {
        _ws = ws;
        _def = def;
        _item = item;
        var form = new FormBuilder().Row("Cod:", _code).Row("Denumire:", _name);
        foreach (var f in def.Fields) form.Row(f.Label + ":", _fields[f.Column] = MakeControl(f));
        var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = ws.Services.Session.Can(Permissions.EditAnalytics) };
        var save = new Button { Content = "Salvează", IsEnabled = ok.IsEnabled };
        var close = new Button { Content = "Închide" };
        ok.Click += async (_, _) => { if (await SaveAsync()) Close(); };
        save.Click += async (_, _) => await SaveAsync();
        close.Click += (_, _) => Close();
        var dock = new DockPanel();
        var bottom = new StackPanel { Children = { _error, FormBuilder.Buttons(ok, save, close) } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { Content = form.Build() });
        Content = dock;
        UpdateTitle();
    }

    public override Size DefaultSize => new(600, Math.Min(640, 170 + 34 * _def.Fields.Count));

    private void UpdateTitle() => Title = _item.Base.IsNew ? $"{_def.ItemTitle} (nou)" : $"{_def.ItemTitle}: {_item.Base.Name}";

    private static Control MakeControl(FieldDef f) => f.Type switch
    {
        FieldType.Bool => new CheckBox(),
        FieldType.Date => new CalendarDatePicker { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", Width = 170, HorizontalAlignment = HorizontalAlignment.Left },
        FieldType.Decimal => new TextBox { Width = 160, HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Right },
        FieldType.Currency => new ComboBox { Width = 110, ItemsSource = new[] { "", "MDL", "EUR", "USD", "RON", "RUB", "UAH" }, HorizontalAlignment = HorizontalAlignment.Left },
        FieldType.Choice => new ComboBox { Width = 330, ItemsSource = f.Choices.Select(c => c.Label).ToList(), HorizontalAlignment = HorizontalAlignment.Left },
        FieldType.Reference => new ComboBox { Width = 360, IsTextSearchEnabled = true, MaxDropDownHeight = 400, HorizontalAlignment = HorizontalAlignment.Left },
        FieldType.Account => new ComboBox { Width = 360, IsTextSearchEnabled = true, MaxDropDownHeight = 400, HorizontalAlignment = HorizontalAlignment.Left },
        _ => new TextBox { MaxLength = f.MaxLength },
    };

    public static string Display(FieldDef f, object? v, IReadOnlyDictionary<string, IReadOnlyList<AnalyticItem>> refs) => v switch
    {
        null => "",
        bool b => b ? "✓" : "",
        DateOnly d => Fmt.Date(d),
        decimal m => f.Scale == 2 ? Fmt.Money(m) : m.ToString("0.######", System.Globalization.CultureInfo.GetCultureInfo("ro-RO")),
        Guid g when f.RefKind is { } k && refs.TryGetValue(k, out var list) => list.FirstOrDefault(x => x.Id == g)?.Name ?? "?",
        Guid g when f.Type == FieldType.Account && refs.TryGetValue("@accounts", out var accs) => accs.FirstOrDefault(x => x.Id == g)?.Code ?? "?",
        string s when f.Type == FieldType.Choice => f.Choices.FirstOrDefault(c => c.Value == s).Label ?? s,
        _ => v.ToString() ?? "",
    };

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        foreach (var f in _def.Fields.Where(f => f.Type == FieldType.Reference))
        {
            var items = new List<AnalyticChoice> { new(null) };
            items.AddRange((await _ws.AnalyticsAsync(f.RefKind!)).Select(x => new AnalyticChoice(x)));
            ((ComboBox)_fields[f.Column]).ItemsSource = items;
        }
        var accounts = await _ws.AccountsAsync();
        foreach (var f in _def.Fields.Where(f => f.Type == FieldType.Account))
        {
            var list = accounts.Where(a => !a.IsGroup && (f.AccountRoots.Length == 0 || f.AccountRoots.Any(r => a.Code == r || a.Code.StartsWith(r + "."))));
            ((ComboBox)_fields[f.Column]).ItemsSource = new[] { new AccountChoice(null) }.Concat(list.Select(a => new AccountChoice(a))).ToList();
        }
        Fill();
    });

    private void Fill()
    {
        _code.Text = _item.Base.Code;
        _name.Text = _item.Base.Name;
        foreach (var f in _def.Fields)
        {
            var v = _item[f.Column] ?? (_item.Base.IsNew ? f.Default : null);
            switch (_fields[f.Column])
            {
                case CheckBox cb: cb.IsChecked = v is true; break;
                case CalendarDatePicker dp: dp.SelectedDate = v is DateOnly d ? d.ToDateTime(TimeOnly.MinValue) : null; break;
                case ComboBox cmb when f.Type == FieldType.Reference:
                    cmb.SelectedItem = cmb.ItemsSource?.Cast<AnalyticChoice>().FirstOrDefault(c => c.Item?.Id == v as Guid?)
                                       ?? cmb.ItemsSource?.Cast<AnalyticChoice>().FirstOrDefault();
                    break;
                case ComboBox cmb when f.Type == FieldType.Choice:
                    cmb.SelectedIndex = Array.FindIndex(f.Choices, c => c.Value == v as string); break;
                case ComboBox cmb when f.Type == FieldType.Account:
                    cmb.SelectAccount(v as Guid?); break;
                case ComboBox cmb: cmb.SelectedItem = v as string ?? ""; break;
                case TextBox tb: tb.Text = v is decimal m ? m.ToString(f.Scale == 2 ? "0.00" : "0.######", System.Globalization.CultureInfo.GetCultureInfo("ro-RO")) : v?.ToString(); break;
            }
        }
        UpdateTitle();
        _saved = Snapshot();
    }

    private (CatalogItem Item, List<string> Errors) Read()
    {
        var errors = new List<string>();
        var x = new CatalogItem
        {
            Base = new AnalyticItem { Id = _item.Base.Id, KindCode = _def.Kind, Code = _code.Text ?? "", Name = _name.Text ?? "", RowVersion = _item.Base.RowVersion },
        };
        foreach (var f in _def.Fields)
        {
            x[f.Column] = _fields[f.Column] switch
            {
                CheckBox cb => cb.IsChecked == true,
                CalendarDatePicker dp => dp.SelectedDate is { } d ? DateOnly.FromDateTime(d) : null,
                ComboBox cmb when f.Type == FieldType.Reference => (cmb.SelectedItem as AnalyticChoice)?.Item?.Id,
                ComboBox cmb when f.Type == FieldType.Choice => cmb.SelectedIndex >= 0 ? f.Choices[cmb.SelectedIndex].Value : null,
                ComboBox cmb when f.Type == FieldType.Account => cmb.SelectedAccount()?.Id,
                ComboBox cmb => string.IsNullOrEmpty(cmb.SelectedItem as string) ? null : cmb.SelectedItem,
                TextBox tb when f.Type == FieldType.Decimal => string.IsNullOrWhiteSpace(tb.Text) ? null
                    : Fmt.Parse(tb.Text) is { } m ? m : (object?)AddError(errors, $"{f.Label}: număr incorect."),
                TextBox tb => tb.Text,
                _ => null,
            };
            if (f.Type == FieldType.Decimal && f.Scale == 0 && x[f.Column] is decimal dd) x[f.Column] = decimal.Round(dd, 0);
        }
        return (x, errors);
    }

    private static object? AddError(List<string> errors, string e) { errors.Add(e); return null; }

    private string Snapshot() => System.Text.Json.JsonSerializer.Serialize(new { _code.Text, n = _name.Text, Read().Item.Values });

    private async Task<bool> SaveAsync()
    {
        _error.Text = "";
        var (x, errors) = Read();
        if (errors.Count > 0) { _error.Text = string.Join("\n", errors); return false; }
        try
        {
            _item = await _ws.Services.Catalogs.SaveAsync(_ws.Services.Session.RequireCompany(), _def.Kind, x);
            _ws.NotifyAnalyticsChanged(_def.Kind);
            Saved?.Invoke(this, _item);
            Fill();
            return true;
        }
        catch (ValidationException ex) { _error.Text = string.Join("\n", ex.Errors); return false; }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); return false; }
    }

    public override async Task<bool> CanCloseAsync()
    {
        if (Snapshot() == _saved) return true;
        return await Dialogs.YesNoCancelAsync(OwnerWindow, "Datele au fost modificate. Salvați modificările?") switch
        {
            DialogResult.Yes => await SaveAsync(),
            DialogResult.No => true,
            _ => false,
        };
    }

    private async Task RunAsync(Func<Task> a)
    {
        try { await a(); } catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }
}

/// <summary>Valute și cursuri: lista cursurilor pentru valuta aleasă, adăugare manuală, import BNM.</summary>
public sealed class CurrencyView : ListViewBase<CurrencyView.Row>
{
    public sealed record Row(string Date, string Rate, int Multiplier, string Source);

    private readonly Workspace _ws;
    private readonly ComboBox _currency = new() { Width = 220 };

    public CurrencyView(Workspace ws)
    {
        _ws = ws;
        Title = "Valute și cursuri valutare";
        Toolbar.Children.Add(new TextBlock { Text = "Valuta:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        Toolbar.Children.Add(_currency);
        if (ws.Services.Session.Can(Permissions.EditCurrencyRates))
        {
            Toolbar.Children.Add(FormBuilder.ToolButton("➕ Curs", "Adaugă cursul la data de lucru (Ins)", () => _ = RunAsync(AddAsync)));
            Toolbar.Children.Add(FormBuilder.ToolButton("⬇ Curs BNM", "Descarcă cursul oficial BNM la data de lucru", () => _ = RunAsync(BnmAsync)));
        }
        _currency.SelectionChanged += async (_, _) => await RunAsync(ReloadAsync);
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 100));
        Grid.Columns.Add(Col("Curs, MDL", nameof(Row.Rate), 120, true));
        Grid.Columns.Add(Col("Unități", nameof(Row.Multiplier), 70, true));
        Grid.Columns.Add(Col("Sursa", nameof(Row.Source), 0));
    }

    public override Size DefaultSize => new(560, 460);
    protected override bool CanEdit => _ws.Services.Session.Can(Permissions.EditCurrencyRates);
    private string? Code => (_currency.SelectedItem as CE.Application.Currency)?.Code;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var list = (await _ws.Services.Currencies.ListAsync()).Where(c => c.Code != "MDL").ToList();
        _currency.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<CE.Application.Currency>((c, _) => new TextBlock { Text = c is null ? "" : $"{c.Code} — {c.NameRo}" });
        _currency.ItemsSource = list;
        _currency.SelectedIndex = 0;
    });

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        if (Code is not { } code) return [];
        var to = _ws.Services.Session.WorkingDate;
        var rates = await _ws.Services.Currencies.RatesAsync(code, to.AddYears(-3), to.AddYears(1));
        return rates.Select(r => new Row(Fmt.Date(r.Date), r.Rate.ToString("0.0000##", System.Globalization.CultureInfo.GetCultureInfo("ro-RO")), r.Multiplier, r.Source)).ToList();
    }

    protected override async Task AddAsync()
    {
        if (Code is not { } code) return;
        var d = _ws.Services.Session.WorkingDate;
        var text = await Dialogs.PromptAsync(OwnerWindow, $"Curs {code}", $"Cursul {code} la {Fmt.Date(d)} (MDL pentru 1 unitate):");
        if (text is null) return;
        if (Fmt.Parse(text) is not { } rate) { await Dialogs.ErrorAsync(OwnerWindow, "Număr incorect."); return; }
        await _ws.Services.Currencies.SetRateAsync(new CE.Application.CurrencyRate(code, d, rate, 1, "manual"));
        await ReloadAsync();
    }

    private async Task BnmAsync()
    {
        var d = _ws.Services.Session.WorkingDate;
        var n = await _ws.Services.Currencies.ImportBnmAsync(d);
        await Dialogs.InfoAsync(OwnerWindow, $"Au fost salvate {n} cursuri oficiale BNM la {Fmt.Date(d)}.");
        await ReloadAsync();
    }
}
