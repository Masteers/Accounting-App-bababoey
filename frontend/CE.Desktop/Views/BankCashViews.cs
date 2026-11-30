using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>Conturile dintr-o grupă (ex. „242”, „243”), fără conturile-grup.</summary>
internal static class AccountFilters
{
    public static IReadOnlyList<Account> Leaves(IEnumerable<Account> all, params string[] roots) =>
        all.Where(a => !a.IsGroup && a.IsActive && roots.Any(r => a.Code == r || a.Code.StartsWith(r + ".", StringComparison.Ordinal))).ToList();

    public static IReadOnlyList<Account> Postable(IEnumerable<Account> all) => all.Where(a => !a.IsGroup && a.IsActive).ToList();

    public static ComboBox AnalyticBox(IEnumerable<AnalyticItem> items, double width = 300)
    {
        var list = new List<AnalyticChoice> { new(null) };
        list.AddRange(items.Select(x => new AnalyticChoice(x)));
        return new ComboBox { ItemsSource = list, Width = width, IsTextSearchEnabled = true, SelectedIndex = 0, MaxDropDownHeight = 400, HorizontalAlignment = HorizontalAlignment.Left };
    }

    public static Guid? AnalyticId(this ComboBox b) => (b.SelectedItem as AnalyticChoice)?.Item?.Id;

    public static void SelectAnalytic(this ComboBox b, Guid? id) =>
        b.SelectedItem = b.ItemsSource?.Cast<AnalyticChoice>().FirstOrDefault(c => c.Item?.Id == id) ?? b.ItemsSource?.Cast<AnalyticChoice>().FirstOrDefault();
}

// ====================================================================== Extras bancar
public sealed class BankStatementView : DocFormBase
{
    public sealed record LineRow(int No, string Kind, string? Corr, string? Sub, string Amount, string CurAmount, string? PaymentNo, string? Content);

    private BankStatement _doc;
    private IReadOnlyList<Account> _accounts = [];
    private ComboBox _bankAccount = new();
    private ComboBox _bankItem = new();
    private readonly TextBox _currency = new() { Width = 60, IsReadOnly = true };
    private readonly TextBox _rate = new() { Width = 100, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly StackPanel _curPanel = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly TextBlock _totals = new() { Margin = new Thickness(6, 2), FontWeight = Avalonia.Media.FontWeight.SemiBold };
    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, CanUserSortColumns = false, MinHeight = 140 };
    private readonly ComboBox _dir = new() { ItemsSource = new[] { "Încasare", "Plată" }, Width = 110, SelectedIndex = 0 };
    private readonly AccountSubcontoPicker _corr;
    private readonly TextBox _amount = new() { Width = 130, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _paymentNo = new() { Width = 90 };
    private readonly TextBox _content = new();
    private readonly Control _editor;

    public BankStatementView(Workspace ws, BankStatement doc) : base(ws, doc.Header.DocDate, postable: true, printable: false)
    {
        _doc = doc;
        _corr = new AccountSubcontoPicker(ws, "Cont corespondent", () => Filling, Apply, () => OwnerWindow);
        HeaderPanel.Children.Add(L("Cont:"));
        HeaderPanel.Children.Add(_bankAccount);
        HeaderPanel.Children.Add(L("Cont bancar:"));
        HeaderPanel.Children.Add(_bankItem);
        _curPanel.Children.Add(L("Valuta:"));
        _curPanel.Children.Add(_currency);
        _curPanel.Children.Add(L("Curs:"));
        _curPanel.Children.Add(_rate);
        var bnm = new Button { Content = "Curs BNM", MinWidth = 0 };
        bnm.Click += async (_, _) => await GuardAsync(RateFromBnmAsync);
        _curPanel.Children.Add(bnm);
        HeaderPanel.Children.Add(_curPanel);

        foreach (var (h, p, w, num) in new[] { ("Nr", "No", 36, true), ("Tip", "Kind", 80, false), ("Cont coresp.", "Corr", 90, false),
                     ("Subconto", "Sub", 200, false), ("Suma, lei", "Amount", 110, true), ("Suma val.", "CurAmount", 100, true), ("Nr. OP", "PaymentNo", 70, false), ("Conținut", "Content", 0, false) })
        {
            var c = new DataGridTextColumn { Header = h, Binding = new Avalonia.Data.Binding(p), Width = w == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(w) };
            if (num) c.CellStyleClasses.Add("num");
            _grid.Columns.Add(c);
        }
        _grid.SelectionChanged += async (_, _) => await FillEditorAsync();
        _grid.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Insert) { AddLine(); e.Handled = true; }
            else if (e.Key == Key.Delete) { DeleteLine(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);

        var lineBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        lineBar.Children.Add(FormBuilder.ToolButton("➕ Rând", "Rând nou (Ins)", AddLine));
        lineBar.Children.Add(FormBuilder.ToolButton("✖ Șterge rândul", "Șterge rândul (Del)", DeleteLine));
        lineBar.Children.Add(_totals);

        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { L("Operația:"), _dir, L("Suma:"), _amount, L("Nr. ordin de plată:"), _paymentNo } };
        var contentRow = new DockPanel { Margin = new Thickness(0, 4) };
        var cl = L("Conținut / destinația:");
        DockPanel.SetDock(cl, Dock.Left);
        contentRow.Children.Add(cl);
        contentRow.Children.Add(_content);
        _editor = new Border
        {
            BorderBrush = Avalonia.Media.Brushes.Silver, BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(0, 4),
            Child = new StackPanel { Children = { row1, _corr.Panel, contentRow } },
        };
        _dir.SelectionChanged += (_, _) => Apply();
        foreach (var tb in new[] { _amount, _paymentNo, _content, _rate }) tb.TextChanged += (_, _) => Apply();

        var body = new DockPanel();
        DockPanel.SetDock(lineBar, Dock.Top);
        DockPanel.SetDock(_editor, Dock.Bottom);
        body.Children.Add(lineBar);
        body.Children.Add(_editor);
        body.Children.Add(_grid);
        Compose(body);
    }

    public override Size DefaultSize => new(1100, 660);
    protected override DocumentHeader Header => _doc.Header;
    protected override string TypeTitle => "Extras bancar";
    private bool IsCurrency => _bankAccount.SelectedAccount()?.IsCurrency == true;

    public override void OnOpened() => _ = GuardAsync(async () =>
    {
        if (Ws.SubcontoKinds.Count == 0) Ws.SubcontoKinds = await Ws.Services.Chart.SubcontoKindsAsync();
        var all = await Ws.AccountsAsync();
        _accounts = AccountFilters.Postable(all);
        foreach (var k in _accounts.SelectMany(a => a.Subconto.OfType<string>()).Distinct()) await Ws.AnalyticsAsync(k);
        var i = HeaderPanel.Children.IndexOf(_bankAccount);
        HeaderPanel.Children[i] = _bankAccount = Pickers.AccountBox(AccountFilters.Leaves(all, "242", "243", "244"), false, 230);
        var j = HeaderPanel.Children.IndexOf(_bankItem);
        HeaderPanel.Children[j] = _bankItem = AccountFilters.AnalyticBox(Ws.CachedAnalytics("bank_account"), 220);
        _bankAccount.SelectionChanged += async (_, _) => { UpdateCurrency(); Apply(); await UpdateTotalsAsync(); };
        _bankItem.SelectionChanged += async (_, _) => await UpdateTotalsAsync();
        _corr.SetAccounts(_accounts, 330);
        if (_doc.Header.IsNew)
        {
            _doc.BankAccountId ??= all.FirstOrDefault(a => a.Code == "242.1")?.Id;
            var banks = Ws.CachedAnalytics("bank_account");
            if (banks.Count == 1) _doc.BankItemId ??= banks[0].Id;
            foreach (var l in _doc.Lines.Where(l => l.CorrAccountId is null)) l.CorrAccountId = all.FirstOrDefault(a => a.Code == "221.1")?.Id;
        }
        Fill();
        MarkSaved();
    });

    private void Fill()
    {
        Filling = true;
        try
        {
            FillHeader();
            _bankAccount.SelectAccount(_doc.BankAccountId);
            _bankItem.SelectAnalytic(_doc.BankItemId);
            _currency.Text = _doc.CurrencyCode;
            _rate.Text = _doc.Rate?.ToString("0.0000##", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"));
            UpdateCurrency();
            Refresh(0);
        }
        finally { Filling = false; }
        _ = FillEditorAsync();
        _ = UpdateTotalsAsync();
    }

    private void UpdateCurrency()
    {
        _curPanel.IsVisible = IsCurrency;
        if (IsCurrency && string.IsNullOrEmpty(_currency.Text)) _currency.Text = _doc.CurrencyCode ?? "EUR";
        _currency.IsReadOnly = false;
    }

    private async Task RateFromBnmAsync()
    {
        var code = _currency.Text?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code)) return;
        var date = DateBox.Value() ?? Ws.Services.Session.WorkingDate;
        var r = await Ws.Services.Currencies.RateAtAsync(code, date);
        if (r is null || r.Date != date)
        {
            await Ws.Services.Currencies.ImportBnmAsync(date);
            r = await Ws.Services.Currencies.RateAtAsync(code, date);
        }
        if (r is null) { await Dialogs.ErrorAsync(OwnerWindow, $"Nu există curs {code} la {Fmt.Date(date)}."); return; }
        _rate.Text = (r.Rate / r.Multiplier).ToString("0.0000##", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"));
    }

    private string Code(Guid? id) => id is { } x ? _accounts.FirstOrDefault(a => a.Id == x)?.Code ?? "?" : "";

    private string? Sub(BankLine l)
    {
        var kinds = _accounts.FirstOrDefault(a => a.Id == l.CorrAccountId)?.Subconto ?? new string?[3];
        var parts = new List<string>();
        for (var i = 0; i < 3; i++)
            if (kinds[i] is { } k && l.Subconto[i] is { } v)
                parts.Add(Ws.CachedAnalytics(k).FirstOrDefault(x => x.Id == v)?.Name ?? "?");
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private void Refresh(int select)
    {
        var n = 0;
        _grid.ItemsSource = _doc.Lines.Select(l => new LineRow(++n, l.Direction > 0 ? "Încasare" : "Plată", Code(l.CorrAccountId), Sub(l),
            Fmt.Money(l.Amount), Fmt.Money(l.CurrencyAmount), l.PaymentNo, l.Content)).ToList();
        _grid.SelectedIndex = _doc.Lines.Count == 0 ? -1 : Math.Clamp(select, 0, _doc.Lines.Count - 1);
        _editor.IsEnabled = _doc.Lines.Count > 0;
    }

    private BankLine? Current => _grid.SelectedIndex >= 0 && _grid.SelectedIndex < _doc.Lines.Count ? _doc.Lines[_grid.SelectedIndex] : null;

    private async Task FillEditorAsync()
    {
        if (Current is not { } l) return;
        var was = Filling;
        Filling = true;
        try
        {
            _dir.SelectedIndex = l.Direction > 0 ? 0 : 1;
            await _corr.FillAsync(l.CorrAccountId, l.Subconto);
            var v = IsCurrency ? l.CurrencyAmount : l.Amount;
            _amount.Text = v == 0 ? "" : Fmt.MoneyZero(v);
            _paymentNo.Text = l.PaymentNo;
            _content.Text = l.Content;
        }
        finally { Filling = was; }
    }

    private void Apply()
    {
        if (Filling) return;
        if (Current is { } l)
        {
            l.Direction = _dir.SelectedIndex == 1 ? -1 : 1;
            l.CorrAccountId = _corr.Account?.Id;
            l.Subconto = _corr.Values;
            var v = Fmt.Parse(_amount.Text);
            Error.Text = v is null ? "Sumă incorectă." : "";
            var rate = Fmt.Parse(_rate.Text) ?? 0;
            if (IsCurrency) { l.CurrencyAmount = v ?? 0; l.Amount = decimal.Round(l.CurrencyAmount * rate, 2, MidpointRounding.AwayFromZero); }
            else { l.Amount = v ?? 0; l.CurrencyAmount = 0; }
            l.PaymentNo = string.IsNullOrWhiteSpace(_paymentNo.Text) ? null : _paymentNo.Text.Trim();
            l.Content = string.IsNullOrWhiteSpace(_content.Text) ? null : _content.Text;
        }
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
        _ = UpdateTotalsAsync();
    }

    private async Task UpdateTotalsAsync()
    {
        var acc = _bankAccount.SelectedAccount();
        var opening = 0m;
        if (acc is not null)
            try { opening = await Ws.Services.BankCash.BalanceAtAsync(Header.CompanyId, acc.Id, _bankItem.AnalyticId(), DateBox.Value() ?? Header.DocDate); }
            catch { /* afișare informativă */ }
        var inn = _doc.Lines.Where(l => l.Direction > 0).Sum(l => l.Amount);
        var outt = _doc.Lines.Where(l => l.Direction < 0).Sum(l => l.Amount);
        // dacă documentul e deja contabilizat, soldul la începutul zilei nu îl include (e din aceeași zi)
        _totals.Text = $"   Sold inițial: {Fmt.MoneyZero(opening)}   Încasări: {Fmt.MoneyZero(inn)}   Plăți: {Fmt.MoneyZero(outt)}   Sold final: {Fmt.MoneyZero(opening + inn - outt)}";
    }

    private void AddLine()
    {
        var prev = Current;
        _doc.Lines.Add(new BankLine { Direction = prev?.Direction ?? 1, CorrAccountId = prev?.CorrAccountId });
        Refresh(_doc.Lines.Count - 1);
    }

    private void DeleteLine()
    {
        if (Current is null) return;
        var i = _grid.SelectedIndex;
        _doc.Lines.RemoveAt(i);
        Refresh(i);
        _ = UpdateTotalsAsync();
    }

    protected override string Snapshot()
    {
        return JsonSerializer.Serialize(new { n = NumberBox.Text, d = DateBox.SelectedDate, a = _bankAccount.SelectedAccount()?.Id, b = _bankItem.AnalyticId(), _currency.Text, r = _rate.Text, _doc.Lines });
    }

    protected override async Task SaveCoreAsync(bool post)
    {
        _doc.BankAccountId = _bankAccount.SelectedAccount()?.Id;
        _doc.BankItemId = _bankItem.AnalyticId();
        _doc.CurrencyCode = IsCurrency ? _currency.Text?.Trim().ToUpperInvariant() : null;
        _doc.Rate = IsCurrency ? Fmt.Parse(_rate.Text) : null;
        _doc = await Ws.Services.BankCash.SaveBankStatementAsync(_doc, post);
        Fill();
    }

    protected override async Task ReloadCoreAsync()
    {
        _doc = await Ws.Services.BankCash.GetBankStatementAsync(Header.CompanyId, Header.Id);
        Fill();
    }
}

// ====================================================================== Dispoziție de încasare / plată
public sealed class CashOrderView : DocFormBase
{
    private CashOrder _doc;
    private ComboBox _cash = new();
    private readonly AccountSubcontoPicker _corr;
    private readonly TextBox _amount = new() { Width = 140, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _vat = new() { Width = 140, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _currency = new() { Width = 60 };
    private readonly TextBox _rate = new() { Width = 100, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _curAmount = new() { Width = 120, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly StackPanel _curRow = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly TextBox _person = new();
    private readonly TextBox _basis = new();
    private readonly TextBox _attachment = new();
    private readonly TextBlock _words = new() { FontStyle = Avalonia.Media.FontStyle.Italic, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _balance = new() { Foreground = Avalonia.Media.Brushes.DimGray };
    private readonly Grid _form;

    public CashOrderView(Workspace ws, CashOrder doc) : base(ws, doc.Header.DocDate, postable: true, printable: true)
    {
        _doc = doc;
        _corr = new AccountSubcontoPicker(ws, "Cont corespondent", () => Filling, () => { }, () => OwnerWindow);
        _curRow.Children.Add(new TextBlock { Text = "Valuta:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        _curRow.Children.Add(_currency);
        _curRow.Children.Add(L("Curs:"));
        _curRow.Children.Add(_rate);
        _curRow.Children.Add(L("Suma în valută:"));
        _curRow.Children.Add(_curAmount);
        _form = new FormBuilder()
            .Row("Contul casei:", _cash)
            .Row("", _balance)
            .Row("", _corr.Panel)
            .Row("Suma, lei:", _amount)
            .Row("", _curRow)
            .Row("", _words)
            .Row(doc.IsReceipt ? "Primit de la:" : "Eliberat (cui):", _person)
            .Row("Temei:", _basis)
            .Row("Anexă:", _attachment)
            .Row("inclusiv TVA:", _vat)
            .Build();
        _amount.TextChanged += (_, _) => UpdateWords();
        _curAmount.TextChanged += (_, _) => Recalc();
        _rate.TextChanged += (_, _) => Recalc();
        Compose(new ScrollViewer { Content = _form });
    }

    public override Size DefaultSize => new(720, 600);
    protected override DocumentHeader Header => _doc.Header;
    protected override string TypeTitle => _doc.IsReceipt ? "Dispoziție de încasare" : "Dispoziție de plată";
    private bool IsCurrency => _cash.SelectedAccount()?.IsCurrency == true;

    public override void OnOpened() => _ = GuardAsync(async () =>
    {
        if (Ws.SubcontoKinds.Count == 0) Ws.SubcontoKinds = await Ws.Services.Chart.SubcontoKindsAsync();
        var all = await Ws.AccountsAsync();
        var accounts = AccountFilters.Postable(all);
        foreach (var k in accounts.SelectMany(a => a.Subconto.OfType<string>()).Distinct()) await Ws.AnalyticsAsync(k);
        var box = Pickers.AccountBox(AccountFilters.Leaves(all, "241"), false, 300);
        _form.Children.Remove(_cash);
        Grid.SetColumn(box, 1);
        box.Margin = _cash.Margin;
        _form.Children.Add(box);
        _cash = box;
        _cash.SelectionChanged += async (_, _) => { _curRow.IsVisible = IsCurrency; await UpdateBalanceAsync(); };
        _corr.SetAccounts(accounts, 330);
        if (_doc.Header.IsNew)
        {
            _doc.CashAccountId ??= all.FirstOrDefault(a => a.Code == "241.1")?.Id;
            _doc.CorrAccountId ??= all.FirstOrDefault(a => a.Code == (_doc.IsReceipt ? "221.1" : "521.1"))?.Id;
        }
        await FillAsync();
        MarkSaved();
    });

    private async Task FillAsync()
    {
        Filling = true;
        try
        {
            FillHeader();
            _cash.SelectAccount(_doc.CashAccountId);
            _curRow.IsVisible = IsCurrency;
            await _corr.FillAsync(_doc.CorrAccountId, _doc.Subconto);
            _amount.Text = _doc.Amount == 0 ? "" : Fmt.MoneyZero(_doc.Amount);
            _vat.Text = _doc.VatAmount == 0 ? "" : Fmt.MoneyZero(_doc.VatAmount);
            _currency.Text = _doc.CurrencyCode;
            _rate.Text = _doc.Rate?.ToString("0.0000##", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"));
            _curAmount.Text = _doc.CurrencyAmount == 0 ? "" : Fmt.MoneyZero(_doc.CurrencyAmount);
            _person.Text = _doc.Person;
            _basis.Text = _doc.Basis;
            _attachment.Text = _doc.Attachment;
            UpdateWords();
        }
        finally { Filling = false; }
        await UpdateBalanceAsync();
    }

    private void Recalc()
    {
        if (Filling || !IsCurrency) return;
        if (Fmt.Parse(_curAmount.Text) is { } c && Fmt.Parse(_rate.Text) is { } r)
            _amount.Text = Fmt.MoneyZero(decimal.Round(c * r, 2, MidpointRounding.AwayFromZero));
    }

    private void UpdateWords() => _words.Text = Fmt.Parse(_amount.Text) is { } v and > 0 ? CE.Platform.Common.AmountInWords.Lei(v) : "";

    private async Task UpdateBalanceAsync()
    {
        if (_cash.SelectedAccount() is not { } a) { _balance.Text = ""; return; }
        try
        {
            var date = DateBox.Value() ?? Header.DocDate;
            var b = await Ws.Services.BankCash.BalanceAtAsync(Header.CompanyId, a.Id, null, date);
            _balance.Text = $"Sold în casă la începutul zilei {Fmt.Date(date)}: {Fmt.MoneyZero(b)} lei";
        }
        catch { _balance.Text = ""; }
    }

    protected override string Snapshot() => JsonSerializer.Serialize(new
    {
        n = NumberBox.Text, d = DateBox.SelectedDate, c = _cash.SelectedAccount()?.Id, a = _corr.Account?.Id, s = _corr.Values, _amount.Text,
        v = _vat.Text, cu = _currency.Text, r = _rate.Text, ca = _curAmount.Text, p = _person.Text, b = _basis.Text, at = _attachment.Text,
    });

    private void Read()
    {
        _doc.CashAccountId = _cash.SelectedAccount()?.Id;
        _doc.CorrAccountId = _corr.Account?.Id;
        _doc.Subconto = _corr.Values;
        var errors = new List<string>();
        _doc.Amount = Fmt.Parse(_amount.Text) ?? Add(errors, "Suma");
        _doc.VatAmount = Fmt.Parse(_vat.Text) ?? Add(errors, "TVA");
        _doc.CurrencyCode = IsCurrency ? _currency.Text?.Trim().ToUpperInvariant() : null;
        _doc.Rate = IsCurrency ? Fmt.Parse(_rate.Text) : null;
        _doc.CurrencyAmount = IsCurrency ? Fmt.Parse(_curAmount.Text) ?? Add(errors, "Suma în valută") : 0;
        _doc.Person = _person.Text;
        _doc.Basis = _basis.Text;
        _doc.Attachment = _attachment.Text;
        if (errors.Count > 0) throw new CE.Platform.Common.ValidationException(errors);
    }

    private static decimal Add(List<string> e, string field) { e.Add($"{field}: număr incorect."); return 0; }

    protected override async Task SaveCoreAsync(bool post)
    {
        Read();
        _doc = await Ws.Services.BankCash.SaveCashOrderAsync(_doc, post);
        await FillAsync();
    }

    protected override async Task ReloadCoreAsync()
    {
        _doc = await Ws.Services.BankCash.GetCashOrderAsync(Header.CompanyId, Header.Id);
        await FillAsync();
    }

    protected override async Task PrintAsync()
    {
        if ((Header.IsNew || IsDirty) && !await SaveAsync(IsPosted)) return;
        await Print.CashOrderAsync(Ws, _doc);
    }
}

// ====================================================================== Ordin de plată
public sealed class PaymentOrderView : DocFormBase
{
    private PaymentOrder _doc;
    private ComboBox _payer = new();
    private ComboBox _beneficiary = new();
    private readonly TextBox _name = new(), _fiscal = new(), _iban = new(), _bank = new(), _bankCode = new();
    private readonly TextBox _amount = new() { Width = 140, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _vat = new() { Width = 140, HorizontalContentAlignment = HorizontalAlignment.Right };
    private readonly TextBox _purpose = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 60, MaxLength = 210 };
    private readonly CheckBox _urgent = new() { Content = "Urgent" };
    private readonly TextBlock _words = new() { FontStyle = Avalonia.Media.FontStyle.Italic };
    private readonly Grid _form;

    public PaymentOrderView(Workspace ws, PaymentOrder doc) : base(ws, doc.Header.DocDate, postable: false, printable: true)
    {
        _doc = doc;
        _form = new FormBuilder()
            .Row("Contul plătitorului:", _payer)
            .Section("Beneficiar")
            .Row("Partener:", _beneficiary)
            .Row("Denumirea:", _name).Row("Cod fiscal:", _fiscal).Row("IBAN:", _iban).Row("Banca:", _bank).Row("Codul băncii:", _bankCode)
            .Section("Plata")
            .Row("Suma, lei:", _amount).Row("", _words).Row("inclusiv TVA:", _vat).Row("Destinația plății:", _purpose).Row("", _urgent)
            .Build();
        _amount.TextChanged += (_, _) => _words.Text = Fmt.Parse(_amount.Text) is { } v and > 0 ? CE.Platform.Common.AmountInWords.Lei(v) : "";
        Status.Text = "";
        Compose(new ScrollViewer { Content = _form }, new TextBlock
        {
            Text = "Ordinul de plată se tipărește și se transmite băncii; plata se contabilizează din extrasul bancar.",
            Foreground = Avalonia.Media.Brushes.DimGray, Margin = new Thickness(6, 0),
        });
    }

    public override Size DefaultSize => new(680, 620);
    protected override DocumentHeader Header => _doc.Header;
    protected override string TypeTitle => "Ordin de plată";

    private void Replace(ref ComboBox field, ComboBox box)
    {
        var row = Grid.GetRow(field);
        _form.Children.Remove(field);
        Grid.SetRow(box, row); Grid.SetColumn(box, 1); box.Margin = field.Margin;
        _form.Children.Add(box);
        field = box;
    }

    public override void OnOpened() => _ = GuardAsync(async () =>
    {
        Replace(ref _payer, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("bank_account"), 320));
        Replace(ref _beneficiary, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("counterparty"), 360));
        _beneficiary.SelectionChanged += async (_, _) => { if (!Filling) await GuardAsync(FromPartnerAsync); };
        if (_doc.Header.IsNew && Ws.CachedAnalytics("bank_account") is { Count: 1 } b) _doc.PayerBankItemId = b[0].Id;
        Fill();
        MarkSaved();
    });

    private async Task FromPartnerAsync()
    {
        if (_beneficiary.AnalyticId() is not { } id) return;
        var p = await Ws.Services.Catalogs.GetAsync(Header.CompanyId, "counterparty", id);
        _name.Text = p["full_name"] as string ?? p.Base.Name;
        _fiscal.Text = p["fiscal_code"] as string;
        _iban.Text = p["iban"] as string;
        _bank.Text = p["bank_name"] as string;
        _bankCode.Text = p["bank_code"] as string;
    }

    private void Fill()
    {
        Filling = true;
        try
        {
            FillHeader();
            Status.Text = Header.IsNew ? "" : "Salvat";
            _payer.SelectAnalytic(_doc.PayerBankItemId);
            _beneficiary.SelectAnalytic(_doc.BeneficiaryId);
            _name.Text = _doc.BeneficiaryName; _fiscal.Text = _doc.BeneficiaryFiscalCode; _iban.Text = _doc.BeneficiaryIban;
            _bank.Text = _doc.BeneficiaryBank; _bankCode.Text = _doc.BeneficiaryBankCode;
            _amount.Text = _doc.Amount == 0 ? "" : Fmt.MoneyZero(_doc.Amount);
            _vat.Text = _doc.VatAmount == 0 ? "" : Fmt.MoneyZero(_doc.VatAmount);
            _purpose.Text = _doc.Purpose;
            _urgent.IsChecked = _doc.Urgent;
        }
        finally { Filling = false; }
    }

    protected override string Snapshot() => JsonSerializer.Serialize(new
    {
        n = NumberBox.Text, d = DateBox.SelectedDate, p = _payer.AnalyticId(), b = _beneficiary.AnalyticId(), _name.Text, f = _fiscal.Text, i = _iban.Text,
        bk = _bank.Text, bc = _bankCode.Text, a = _amount.Text, v = _vat.Text, pu = _purpose.Text, u = _urgent.IsChecked,
    });

    protected override async Task SaveCoreAsync(bool post)
    {
        var errors = new List<string>();
        _doc.PayerBankItemId = _payer.AnalyticId();
        _doc.BeneficiaryId = _beneficiary.AnalyticId();
        _doc.BeneficiaryName = _name.Text; _doc.BeneficiaryFiscalCode = _fiscal.Text; _doc.BeneficiaryIban = _iban.Text;
        _doc.BeneficiaryBank = _bank.Text; _doc.BeneficiaryBankCode = _bankCode.Text;
        if (Fmt.Parse(_amount.Text) is { } a) _doc.Amount = a; else errors.Add("Suma: număr incorect.");
        if (Fmt.Parse(_vat.Text) is { } v) _doc.VatAmount = v; else errors.Add("TVA: număr incorect.");
        _doc.Purpose = _purpose.Text ?? "";
        _doc.Urgent = _urgent.IsChecked == true;
        if (errors.Count > 0) throw new CE.Platform.Common.ValidationException(errors);
        _doc = await Ws.Services.BankCash.SavePaymentOrderAsync(_doc);
        Fill();
    }

    protected override async Task ReloadCoreAsync()
    {
        _doc = await Ws.Services.BankCash.GetPaymentOrderAsync(Header.CompanyId, Header.Id);
        Fill();
    }

    protected override async Task PrintAsync()
    {
        if ((Header.IsNew || IsDirty) && !await SaveAsync(false)) return;
        await Print.PaymentOrderAsync(Ws, _doc);
    }
}

// ====================================================================== Rapoarte
public sealed class CashBookView : ReportViewBase<CashBookView.Row>
{
    public sealed record Row(string Date, Guid? DocumentId, string DocType, string Number, string? Person, string? Corr, string Receipt, string Payment, string? Basis, bool IsTotal);

    private ComboBox _cash = new();

    public CashBookView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Registrul de casă — {ws.Services.Session.CompanyName}";
        Toolbar.Children.Insert(0, Label("Casa:"));
        Toolbar.Children.Insert(1, _cash);
        AddGenerateButton();
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 85));
        Grid.Columns.Add(Col("Document", nameof(Row.Number), 100));
        Grid.Columns.Add(Col("De la cine / cui", nameof(Row.Person), 0, minWidth: 180));
        Grid.Columns.Add(Col("Cont coresp.", nameof(Row.Corr), 90));
        Grid.Columns.Add(Col("Încasare", nameof(Row.Receipt), 115, true));
        Grid.Columns.Add(Col("Plată", nameof(Row.Payment), 115, true));
        Grid.Columns.Add(Col("Temei / sold", nameof(Row.Basis), 180));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(1000, 540);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var all = await Ws.AccountsAsync();
        var box = Pickers.AccountBox(all.Where(a => a.Code == "241" || a.Code.StartsWith("241.")), false, 230);
        Toolbar.Children[1] = _cash = box;
        box.SelectAccount(all.FirstOrDefault(a => a.Code == "241")?.Id);
        await ReloadAsync();
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_cash.SelectedAccount() is not { } acc) return [];
        var rows = await Ws.Services.BankCashReports.CashBookAsync(Ws.Services.Session.RequireCompany(), acc.Id, FromDate, ToDate);
        ReportFooter = $"Casa {acc.Code}, perioada {Fmt.Date(FromDate)} – {Fmt.Date(ToDate)}";
        return rows.Select(r => new Row(Fmt.Date(r.Date), r.DocumentId, r.Number.StartsWith("DI") ? DocumentTypes.CashReceipt : r.Number.StartsWith("DP") ? DocumentTypes.CashPayment : "",
            r.Number, r.Person, r.CorrAccount, r.IsTotal && r.Person!.StartsWith("Sold") ? Fmt.MoneyZero(r.Receipt) : Fmt.Money(r.Receipt),
            Fmt.Money(r.Payment), r.Basis, r.IsTotal)).ToList();
    }

    protected override Task EditAsync(Row item) =>
        item.DocumentId is { } id ? DocumentForms.OpenAsync(Ws, id, item.DocType.Length > 0 ? item.DocType : DocumentTypes.ManualOperation) : Task.CompletedTask;
}

public sealed class SubcontoBalanceView : ReportViewBase<SubcontoBalanceView.Row>
{
    public sealed record Row(Guid? Value, string Name, string OpeningDt, string OpeningCt, string TurnoverDt, string TurnoverCt, string ClosingDt, string ClosingCt, bool IsTotal);

    private ComboBox _account = new();
    private readonly ComboBox _position = new() { ItemsSource = new[] { "Subconto 1", "Subconto 2", "Subconto 3" }, SelectedIndex = 0, Width = 110 };
    private readonly string _initialCode;

    public SubcontoBalanceView(Workspace ws, string initialCode = "221") : base(ws, null, null)
    {
        _initialCode = initialCode;
        Title = $"Solduri pe analitică — {ws.Services.Session.CompanyName}";
        Toolbar.Children.Insert(0, Label("Cont:"));
        Toolbar.Children.Insert(1, _account);
        Toolbar.Children.Insert(2, _position);
        AddGenerateButton();
        Grid.Columns.Add(Col("Analitică", nameof(Row.Name), 0, minWidth: 200));
        Grid.Columns.Add(Col("Sold inițial Dt", nameof(Row.OpeningDt), 110, true));
        Grid.Columns.Add(Col("Sold inițial Ct", nameof(Row.OpeningCt), 110, true));
        Grid.Columns.Add(Col("Rulaj Dt", nameof(Row.TurnoverDt), 110, true));
        Grid.Columns.Add(Col("Rulaj Ct", nameof(Row.TurnoverCt), 110, true));
        Grid.Columns.Add(Col("Sold final Dt", nameof(Row.ClosingDt), 110, true));
        Grid.Columns.Add(Col("Sold final Ct", nameof(Row.ClosingCt), 110, true));
    }

    public override Size DefaultSize => new(1000, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var all = await Ws.AccountsAsync();
        var box = Pickers.AccountBox(all.Where(a => a.Subconto[0] is not null), false, 300);
        Toolbar.Children[1] = _account = box;
        box.SelectAccount(all.FirstOrDefault(a => a.Code == _initialCode)?.Id);
        await ReloadAsync();
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_account.SelectedAccount() is not { } acc) return [];
        var r = await Ws.Services.BankCashReports.SubcontoBalanceAsync(Ws.Services.Session.RequireCompany(), acc.Id, _position.SelectedIndex + 1, FromDate, ToDate);
        Title = $"Solduri pe analitică: {acc.Code} — {Ws.KindName(r.KindName)}";
        ReportFooter = $"Poziții: {r.Rows.Count}";
        Row M(SubcontoBalanceRow x, bool t) => new(x.Value, x.Name, Fmt.Money(x.OpeningDt), Fmt.Money(x.OpeningCt), Fmt.Money(x.TurnoverDt),
            Fmt.Money(x.TurnoverCt), Fmt.Money(x.ClosingDt), Fmt.Money(x.ClosingCt), t);
        return r.Rows.Select(x => M(x, false)).Append(M(r.Total, true)).ToList();
    }

    protected override async Task EditAsync(Row item)
    {
        if (item.Value is not { } v || _account.SelectedAccount() is not { } acc) return;
        if (acc.Subconto[_position.SelectedIndex] == "counterparty")
            Ws.Host.Open(new ReconciliationActView(Ws, v, FromDate, ToDate));
        else
            Ws.Host.Open(new AccountCardView(Ws, acc, FromDate, ToDate));
        await Task.CompletedTask;
    }
}

public sealed class ReconciliationActView : ReportViewBase<ReconciliationActView.Row>
{
    public sealed record Row(string Date, string Document, string? Content, string Account, string Dt, string Ct, bool IsTotal);

    private ComboBox _partner = new();
    private readonly Guid? _initial;
    private ReconciliationAct? _act;

    public ReconciliationActView(Workspace ws, Guid? counterparty = null, DateOnly? from = null, DateOnly? to = null) : base(ws, from, to)
    {
        _initial = counterparty;
        Title = "Act de verificare";
        Toolbar.Children.Insert(0, Label("Partener:"));
        Toolbar.Children.Insert(1, _partner);
        AddGenerateButton();
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 85));
        Grid.Columns.Add(Col("Document", nameof(Row.Document), 220));
        Grid.Columns.Add(Col("Conținut", nameof(Row.Content), 0, minWidth: 150));
        Grid.Columns.Add(Col("Cont", nameof(Row.Account), 70));
        Grid.Columns.Add(Col("Debit", nameof(Row.Dt), 115, true));
        Grid.Columns.Add(Col("Credit", nameof(Row.Ct), 115, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(1000, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var box = AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("counterparty"), 320);
        Toolbar.Children[1] = _partner = box;
        if (_initial is { } id) { box.SelectAnalytic(id); await ReloadAsync(); }
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_partner.AnalyticId() is not { } id) return [];
        var a = _act = await Ws.Services.BankCashReports.ReconciliationActAsync(Ws.Services.Session.RequireCompany(), id, FromDate, ToDate);
        Title = $"Act de verificare — {a.Counterparty}";
        ReportFooter = a.Closing > 0 ? $"Sold final: partenerul datorează {Fmt.MoneyZero(a.Closing)} lei"
                     : a.Closing < 0 ? $"Sold final: datorăm partenerului {Fmt.MoneyZero(-a.Closing)} lei" : "Sold final: zero";
        var rows = new List<Row> { new(Fmt.Date(a.From), "Sold inițial", null, "", a.Opening > 0 ? Fmt.Money(a.Opening) : "", a.Opening < 0 ? Fmt.Money(-a.Opening) : "", true) };
        rows.AddRange(a.Rows.Select(r => new Row(Fmt.Date(r.Date), r.Document, r.Content, r.Account, Fmt.Money(r.Dt), Fmt.Money(r.Ct), false)));
        rows.Add(new(Fmt.Date(a.To), "Rulaje", null, "", Fmt.MoneyZero(a.TurnoverDt), Fmt.MoneyZero(a.TurnoverCt), true));
        rows.Add(new(Fmt.Date(a.To), "Sold final", null, "", a.Closing > 0 ? Fmt.Money(a.Closing) : "", a.Closing < 0 ? Fmt.Money(-a.Closing) : "", true));
        return rows;
    }

    protected override Task PrintAsync() => _act is null ? Task.CompletedTask : Print.ReconciliationActAsync(Ws, _act);
}
