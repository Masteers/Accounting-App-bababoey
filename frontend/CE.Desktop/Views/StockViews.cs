using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Platform.Common;
using CE.Desktop.Ui;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Documents;

namespace CE.Desktop.Views;

/// <summary>Formular comun pentru recepție, factură, transfer, casare și inventariere (câmpurile depind de tip).</summary>
public sealed class StockDocView : DocFormBase
{
    /// <summary>Rândul tabelului; cantitatea, prețul și cota TVA se editează direct în celulă (ca în tabelele documentelor 1C).</summary>
    public sealed class LineRow(int no, string item, string unit, string? account, string qty, string book, string price, string amount, string rate, string vat, string total)
    {
        public int No { get; } = no;
        public string Item { get; } = item;
        public string Unit { get; } = unit;
        public string? Account { get; } = account;
        public string Qty { get; set; } = qty;
        public string Book { get; } = book;
        public string Price { get; set; } = price;
        public string Amount { get; } = amount;
        public string Rate { get; set; } = rate;
        public string Vat { get; } = vat;
        public string Total { get; } = total;
    }

    private StockDocument _doc;
    private readonly string _type;
    private IReadOnlyList<Account> _all = [];
    private Dictionary<Guid, CatalogItem> _items = [];
    private Dictionary<Guid, string> _itemKind = [];   // id → "item"/"material"

    private ComboBox _partner = new(), _contract = new(), _wh = new(), _whTo = new(), _settle = new(), _vatAcc = new(), _corr = new(), _shortage = new();
    private readonly TextBox _partnerNo = new() { Width = 120 };
    private readonly CalendarDatePicker _partnerDate = new() { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", Width = 170 };
    private readonly CheckBox _withVat = new() { Content = "Prețurile includ TVA" };
    private readonly TextBox _fiscalNo = new() { Width = 160, Watermark = "ex. EAA1234567" };
    private readonly CheckBox _exempt = new() { Content = "Scutit de TVA" };
    private readonly Grid _head;   // două coloane

    private readonly DataGrid _grid = new() { AutoGenerateColumns = false, IsReadOnly = false, SelectionMode = DataGridSelectionMode.Single, CanUserSortColumns = false, MinHeight = 140 };
    private readonly TextBlock _partnerInfo = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Avalonia.Media.Brushes.DimGray };
    private ComboBox _item = new(), _account = new(), _revenue = new(), _cost = new();
    private readonly TextBox _qty = Num(), _price = Num(), _rate = Num(90);
    private readonly TextBlock _book = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 90 };
    private readonly WrapPanel _editor = new();
    private readonly TextBlock _totals = new() { FontWeight = Avalonia.Media.FontWeight.Bold, Margin = new Thickness(6, 2) };
    private readonly TextBlock _words = new() { FontStyle = Avalonia.Media.FontStyle.Italic, Margin = new Thickness(6, 0) };

    private static TextBox Num(double w = 110) => new() { Width = w, HorizontalContentAlignment = HorizontalAlignment.Right };

    private bool Is(params string[] t) => t.Contains(_type);

    public StockDocView(Workspace ws, StockDocument doc) : base(ws, doc.Header.DocDate, postable: true, printable: true)
    {
        _doc = doc;
        _type = doc.Header.DocType;
        // antet pe două coloane, ca în formularele de document 1C: părțile și conturile în stânga, gestiunea și actele în dreapta
        var f = new FormBuilder();
        var g = new FormBuilder();
        if (Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice))
        {
            f.Row(Is(DocumentTypes.GoodsReceipt) ? "Furnizor:" : "Cumpărător:", _partner).Row("", _partnerInfo).Row("Contract:", _contract);
            f.Row("Cont de decontări:", _settle).Row("Cont TVA:", _vatAcc);
        }
        else f.Row(Is(DocumentTypes.GoodsReceipt) ? "Gestiunea (primitor):" : "Gestiunea:", _wh);
        if (Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice))
            g.Row(Is(DocumentTypes.GoodsReceipt) ? "Gestiunea (primitor):" : "Gestiunea:", _wh);
        if (Is(DocumentTypes.StockTransfer)) f.Row("Gestiunea de destinație:", _whTo);
        if (Is(DocumentTypes.StockWriteOff)) g.Row("Contul de cheltuieli:", _corr);
        if (Is(DocumentTypes.InventoryCount)) g.Row("Cont venituri din plusuri:", _corr).Row("Cont cheltuieli din lipsuri:", _shortage);
        if (Is(DocumentTypes.GoodsReceipt))
            g.Row("Factura furnizorului:", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _partnerNo, L("din"), _partnerDate } });
        if (Is(DocumentTypes.SalesInvoice)) g.Row("Factura fiscală (seria, nr.):", _fiscalNo);
        if (Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice)) g.Row("Valuta:", new TextBlock { Text = "MDL (moneda națională)", VerticalAlignment = VerticalAlignment.Center }).Row("", _withVat);
        var twoCols = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        var left = f.Build();
        var right = g.Build();
        Grid.SetColumn(right, 1);
        twoCols.Children.Add(left);
        twoCols.Children.Add(right);
        _head = twoCols;

        var cols = new List<(string, string, double, bool)> { ("Nr", "No", 36, true), ("Articol", "Item", 0, false), ("UM", "Unit", 45, false), ("Cont", "Account", 70, false), ("Cantitatea", "Qty", 90, true) };
        if (Is(DocumentTypes.InventoryCount)) cols.Add(("Scriptic", "Book", 90, true));
        if (!Is(DocumentTypes.StockTransfer, DocumentTypes.StockWriteOff)) cols.AddRange([("Prețul", "Price", 95, true), ("Suma", "Amount", 105, true)]);
        if (Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice)) cols.AddRange([("TVA %", "Rate", 55, true), ("TVA", "Vat", 90, true), ("Total", "Total", 105, true)]);
        foreach (var (h, p, w, num) in cols)
        {
            var c = new DataGridTextColumn
            {
                Header = h, Binding = new Avalonia.Data.Binding(p) { Mode = Avalonia.Data.BindingMode.TwoWay },
                Width = w == 0 ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(w),
                IsReadOnly = p is not ("Qty" or "Price" or "Rate"),   // celule editabile: cantitatea, prețul, cota TVA
            };
            if (num) c.CellStyleClasses.Add("num");
            if (w == 0) c.MinWidth = 180;
            _grid.Columns.Add(c);
        }
        _grid.SelectionChanged += (_, _) => FillEditor();
        _grid.CellEditEnded += (_, e) =>
        {
            if (e.EditAction != DataGridEditAction.Commit || e.Row.DataContext is not LineRow r || r.No - 1 >= _doc.Lines.Count) return;
            var l = _doc.Lines[r.No - 1];
            var q = Fmt.Parse(r.Qty); var pr = Fmt.Parse(r.Price); var rt = r.Rate.Trim().Equals("scutit", StringComparison.OrdinalIgnoreCase) ? 0m : Fmt.Parse(r.Rate);
            if (q is null || pr is null || rt is null) { Error.Text = "Număr incorect în tabel."; }
            else
            {
                Error.Text = "";
                l.Quantity = q.Value; l.Price = pr.Value;
                if (!r.Rate.Trim().Equals("scutit", StringComparison.OrdinalIgnoreCase)) { l.VatRate = rt.Value; l.VatExempt = false; }
            }
            var idx = r.No - 1;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                Filling = true;
                try { Refresh(idx); } finally { Filling = false; }
                FillEditor();
            });
        };
        _grid.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Insert) { AddLine(); e.Handled = true; }
            else if (e.Key == Key.Delete) { DeleteLine(); e.Handled = true; }
        }, RoutingStrategies.Tunnel);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        bar.Children.Add(FormBuilder.ToolButton("➕ Rând", "Rând nou (Ins)", AddLine));
        bar.Children.Add(FormBuilder.ToolButton("✖ Șterge rândul", "Șterge rândul (Del)", DeleteLine));
        if (ws.Services.Session.Can(Permissions.EditAnalytics))
        {
            // „Создать новый”: elementul nou se creează fără a închide documentul și se pune direct în el
            var create = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { Icons.Get("newGroup"), new TextBlock { Text = "Creează nou ▾", VerticalAlignment = VerticalAlignment.Center } } },
                Classes = { "tool" }, Focusable = false };
            var menu = new MenuFlyout();
            void M(string text, string kind) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => CreateNew(kind); menu.Items.Add(mi); }
            M("Marfă / serviciu (în rândul curent)", "item");
            M("Material (în rândul curent)", "material");
            if (Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice)) { M(Is(DocumentTypes.GoodsReceipt) ? "Furnizor" : "Client", "counterparty"); M("Contract", "contract"); }
            M("Depozit (gestiune)", "accountable");
            M("Unitate de măsură", "unit");
            create.Flyout = menu;
            ToolTip.SetTip(create, "Creează un element nou în nomenclator, fără a închide documentul");
            bar.Children.Add(FormBuilder.ToolSeparator());
            bar.Children.Add(create);
        }
        if (Is(DocumentTypes.InventoryCount))
            bar.Children.Add(FormBuilder.ToolButton("⇩ Completează din sold", "Toate articolele cu sold în gestiune; cantitatea faptică = scriptică", () => _ = GuardAsync(FillFromBalanceAsync)));

        foreach (var tb in new[] { _qty, _price, _rate }) tb.TextChanged += (_, _) => Apply();
        _withVat.IsCheckedChanged += (_, _) => Apply();
        _exempt.IsCheckedChanged += (_, _) => Apply();

        var body = new DockPanel();
        var top = new StackPanel { Children = { new Border { Child = _head }, bar } };
        var bottom = new StackPanel { Children = { new Border { BorderBrush = Avalonia.Media.Brushes.Silver, BorderThickness = new Thickness(1), Padding = new Thickness(4), Child = _editor }, _totals, _words } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        body.Children.Add(top);
        body.Children.Add(bottom);
        body.Children.Add(_grid);
        Compose(body);
    }

    public override Size DefaultSize => new(1120, 700);
    protected override DocumentHeader Header => _doc.Header;
    protected override string TypeTitle => DocumentTypes.NameOf(_type);

    private void Swap(Panel _, ref ComboBox field, ComboBox box)
    {
        if (field.Parent is not Panel parent) { field = box; return; }
        var i = parent.Children.IndexOf(field);
        if (i < 0) { field = box; return; }
        box.Margin = new Thickness(field.Margin.Left, field.Margin.Top, 12, field.Margin.Bottom);
        if (_head.Children.Count == 2)   // antetul pe două coloane: câmpul ocupă lățimea coloanei, fără să intre în cealaltă
        {
            box.MaxWidth = box.Width;
            box.Width = double.NaN;
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        Grid.SetRow(box, Grid.GetRow(field)); Grid.SetColumn(box, Grid.GetColumn(field));
        parent.Children[i] = box;
        field = box;
    }

    private Guid? Acc(string code) => _all.FirstOrDefault(a => a.Code == code)?.Id;

    public override void OnOpened() => _ = GuardAsync(async () =>
    {
        var co = Header.CompanyId;
        _all = await Ws.AccountsAsync();
        var postable = AccountFilters.Postable(_all);
        var items = await Ws.Services.Catalogs.ListAsync(co, "item", false);
        var mats = await Ws.Services.Catalogs.ListAsync(co, "material", false);
        _items = items.Concat(mats).ToDictionary(i => i.Base.Id);
        _itemKind = items.ToDictionary(i => i.Base.Id, _ => "item").Concat(mats.ToDictionary(i => i.Base.Id, _ => "material")).ToDictionary(k => k.Key, k => k.Value);

        Swap(_head, ref _partner, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("counterparty"), 360));
        Swap(_head, ref _contract, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("contract"), 360));
        Swap(_head, ref _wh, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("accountable"), 300));
        Swap(_head, ref _whTo, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("accountable"), 300));
        var settleRoots = Is(DocumentTypes.GoodsReceipt) ? new[] { "521", "522", "523", "544" } : ["221", "234", "225"];
        Swap(_head, ref _settle, Pickers.AccountBox(AccountFilters.Leaves(_all, settleRoots), false, 330));
        Swap(_head, ref _vatAcc, Pickers.AccountBox(AccountFilters.Leaves(_all, "534"), false, 330));
        Swap(_head, ref _corr, Pickers.AccountBox(Is(DocumentTypes.InventoryCount) ? AccountFilters.Leaves(_all, "612", "622") : postable, false, 330));
        Swap(_head, ref _shortage, Pickers.AccountBox(AccountFilters.Leaves(_all, "714", "713", "712"), false, 330));
        _wh.SelectionChanged += (_, _) => UpdateBook();
        _partner.SelectionChanged += (_, _) => _ = ShowPartnerInfoAsync();

        var itemChoices = new List<AnalyticChoice> { new(null) };
        itemChoices.AddRange(_items.Values.OrderBy(i => i.Base.Name).Select(i => new AnalyticChoice(i.Base)));
        _item = new ComboBox { ItemsSource = itemChoices, Width = 300, IsTextSearchEnabled = true, MaxDropDownHeight = 400 };
        _item.SelectionChanged += (_, _) => { if (!Filling) OnItemChosen(); };
        _account = Pickers.AccountBox(Is(DocumentTypes.GoodsReceipt) ? postable : postable.Where(a => a.IsQuantity), true, 260);
        _account.SelectionChanged += (_, _) => { Apply(); UpdateBook(); };
        _revenue = Pickers.AccountBox(AccountFilters.Leaves(_all, "611", "612", "621"), true, 230);
        _cost = Pickers.AccountBox(AccountFilters.Leaves(_all, "711", "714", "721"), true, 230);
        _revenue.SelectionChanged += (_, _) => Apply();
        _cost.SelectionChanged += (_, _) => Apply();
        void Add(string label, Control c) { _editor.Children.Add(L(label)); _editor.Children.Add(c); }
        Add("Articol:", _item);
        Add("Cont:", _account);
        Add(Is(DocumentTypes.InventoryCount) ? "Cantitatea faptică:" : "Cantitatea:", _qty);
        if (Is(DocumentTypes.InventoryCount)) Add("Scriptic:", _book);
        if (!Is(DocumentTypes.StockTransfer, DocumentTypes.StockWriteOff)) Add(Is(DocumentTypes.InventoryCount) ? "Preț (pentru plus):" : "Prețul:", _price);
        if (Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice)) { Add("TVA %:", _rate); _editor.Children.Add(_exempt); }
        if (Is(DocumentTypes.SalesInvoice)) { Add("Cont venit:", _revenue); Add("Cont cost:", _cost); }

        if (Header.IsNew) Defaults();
        Fill();
        MarkSaved();
    });

    private void Defaults()
    {
        var whs = Ws.CachedAnalytics("accountable");
        if (whs.Count == 1) _doc.WarehouseId ??= whs[0].Id;
        _doc.VatAccountId ??= Acc("534.4");
        if (Is(DocumentTypes.GoodsReceipt)) _doc.SettlementAccountId ??= Acc("521.1");
        if (Is(DocumentTypes.SalesInvoice)) _doc.SettlementAccountId ??= Acc("221.1");
        if (Is(DocumentTypes.StockWriteOff)) _doc.CorrAccountId ??= Acc("714.4");
        if (Is(DocumentTypes.InventoryCount)) { _doc.CorrAccountId ??= Acc("612.4"); _doc.ShortageAccountId ??= Acc("714.4"); }
        if (_doc.Lines.Count == 0) _doc.Lines.Add(new StockLine());
    }

    /// <summary>La alegerea articolului: contul, prețul, cota TVA și conturile de venit/cost implicite după tipul articolului.</summary>
    private void OnItemChosen()
    {
        if (Current is not { } l || _item.SelectedItem is not AnalyticChoice { Item: { } it }) { Apply(); return; }
        var cat = _items.GetValueOrDefault(it.Id);
        var kind = cat?["item_kind"] as string ?? (_itemKind.GetValueOrDefault(it.Id) == "material" ? "material" : "goods");
        l.ItemId = it.Id;
        l.AccountId = kind switch
        {
            "service" => Is(DocumentTypes.SalesInvoice) ? null : l.AccountId,
            "material" => Acc("211.1"),
            "product" => Acc("216.1"),
            _ => Acc("217.1"),
        } ?? l.AccountId;
        if (cat?["price"] is decimal p && p > 0 && l.Price == 0) l.Price = p;
        if (cat?["vat_rate"] is decimal r) l.VatRate = r;
        if (Is(DocumentTypes.SalesInvoice))
        {
            l.RevenueAccountId = Acc(kind switch { "service" => "611.3", "product" => "611.1", _ => "611.2" });
            l.CostAccountId = kind == "service" ? null : Acc(kind == "product" ? "711.1" : "711.2");
        }
        Recalc();
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
        FillEditor();
    }

    private void Fill()
    {
        Filling = true;
        try
        {
            FillHeader();
            _partner.SelectAnalytic(_doc.CounterpartyId);
            _contract.SelectAnalytic(_doc.ContractId);
            _wh.SelectAnalytic(_doc.WarehouseId);
            _whTo.SelectAnalytic(_doc.WarehouseToId);
            _settle.SelectAccount(_doc.SettlementAccountId);
            _vatAcc.SelectAccount(_doc.VatAccountId);
            _corr.SelectAccount(_doc.CorrAccountId);
            _shortage.SelectAccount(_doc.ShortageAccountId);
            _partnerNo.Text = _doc.PartnerDocNo;
            _partnerDate.SelectedDate = _doc.PartnerDocDate?.ToDateTime(TimeOnly.MinValue);
            _withVat.IsChecked = _doc.PricesIncludeVat;
            _fiscalNo.Text = _doc.FiscalInvoiceNo;
            Refresh(0);
        }
        finally { Filling = false; }
        FillEditor();
    }

    private string Code(Guid? id) => id is { } x ? _all.FirstOrDefault(a => a.Id == x)?.Code ?? "?" : "";
    private string ItemName(Guid? id) => id is { } x && _items.TryGetValue(x, out var i) ? i.Base.Name : "";

    private void Recalc()
    {
        _doc.PricesIncludeVat = _withVat.IsChecked == true;
        _doc.Recalculate();
        _totals.Text = Is(DocumentTypes.StockTransfer, DocumentTypes.StockWriteOff) ? $"Rânduri: {_doc.Lines.Count}   (costul se calculează la contabilizare, la cost mediu ponderat)"
            : Is(DocumentTypes.InventoryCount) ? $"Diferențe evaluate: {Fmt.MoneyZero(_doc.NetTotal)} (lipsurile se evaluează la cost mediu la contabilizare)"
            : $"Suma fără TVA: {Fmt.MoneyZero(_doc.NetTotal)}   TVA: {Fmt.MoneyZero(_doc.VatTotal)}   Total: {Fmt.MoneyZero(_doc.Total)}" +
              (_doc.VatByRate() is { Count: > 0 } br
                  ? "\n" + string.Join("    ", br.Select(v => v.Exempt ? $"Scutit de TVA: {Fmt.MoneyZero(v.Base)}" : $"Bază TVA {v.Label}: {Fmt.MoneyZero(v.Base)}  TVA {v.Label}: {Fmt.MoneyZero(v.Vat)}"))
                  : "");
        _words.Text = Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice) && _doc.Total > 0 ? CE.Platform.Common.AmountInWords.Lei(_doc.Total) : "";
    }

    private void Refresh(int select)
    {
        Recalc();
        var n = 0;
        _grid.ItemsSource = _doc.Lines.Select(l => new LineRow(++n, ItemName(l.ItemId), l.ItemId is { } uid && _items.TryGetValue(uid, out var ui) ? ui["unit"] as string ?? "" : "", Code(l.AccountId), Fmt.Qty(l.Quantity), Fmt.Qty(l.QuantityBook),
            l.Price == 0 ? "" : l.Price.ToString("#,##0.00####", System.Globalization.CultureInfo.GetCultureInfo("ro-RO")),
            Fmt.Money(l.Amount), l.VatExempt ? "scutit" : l.VatRate == 0 ? "" : l.VatRate.ToString("0.##"), Fmt.Money(l.VatAmount), Fmt.Money(l.Amount + l.VatAmount))).ToList();
        _grid.SelectedIndex = _doc.Lines.Count == 0 ? -1 : Math.Clamp(select, 0, _doc.Lines.Count - 1);
        _editor.IsEnabled = _doc.Lines.Count > 0;
    }

    private StockLine? Current => _grid.SelectedIndex >= 0 && _grid.SelectedIndex < _doc.Lines.Count ? _doc.Lines[_grid.SelectedIndex] : null;

    private void FillEditor()
    {
        if (Current is not { } l) return;
        var was = Filling;
        Filling = true;
        try
        {
            _item.SelectAnalytic(l.ItemId);
            _account.SelectAccount(l.AccountId);
            _revenue.SelectAccount(l.RevenueAccountId);
            _cost.SelectAccount(l.CostAccountId);
            _qty.Text = l.Quantity == 0 ? "" : l.Quantity.ToString("0.####", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"));
            _price.Text = l.Price == 0 ? "" : l.Price.ToString("0.00####", System.Globalization.CultureInfo.GetCultureInfo("ro-RO"));
            _rate.Text = l.VatRate == 0 ? "" : l.VatRate.ToString("0.##");
            _exempt.IsChecked = l.VatExempt;
            _book.Text = Fmt.Qty(l.QuantityBook);
        }
        finally { Filling = was; }
    }

    private void Apply()
    {
        if (Filling) return;
        if (Current is { } l)
        {
            l.ItemId = _item.AnalyticId();
            l.AccountId = _account.SelectedAccount()?.Id;
            l.RevenueAccountId = _revenue.SelectedAccount()?.Id;
            l.CostAccountId = _cost.SelectedAccount()?.Id;
            var q = Fmt.Parse(_qty.Text); var p = Fmt.Parse(_price.Text); var r = Fmt.Parse(_rate.Text);
            Error.Text = q is null || p is null || r is null ? "Număr incorect." : "";
            l.Quantity = q ?? 0; l.Price = p ?? 0; l.VatRate = r ?? 0;
            l.VatExempt = _exempt.IsChecked == true;
        }
        Filling = true;
        try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
    }

    /// <summary>Inventariere: cantitatea scriptică a rândului curent din soldul contabil la data documentului.</summary>
    private void UpdateBook()
    {
        if (!Is(DocumentTypes.InventoryCount) || Filling) return;
        _ = GuardAsync(async () =>
        {
            foreach (var l in _doc.Lines.Where(l => l.ItemId is not null && l.AccountId is not null))
                l.QuantityBook = (await Ws.Services.Stock.BalanceAsync(Header.CompanyId, l.AccountId!.Value, l.ItemId!.Value, _wh.AnalyticId(), DateBox.Value() ?? Header.DocDate)).Quantity;
            Filling = true;
            try { Refresh(_grid.SelectedIndex); } finally { Filling = false; }
            FillEditor();
        });
    }

    private async Task FillFromBalanceAsync()
    {
        var acc = Acc("217");
        if (acc is null) return;
        var date = DateBox.Value() ?? Header.DocDate;
        var rows = await Ws.Services.Stock.StockBalanceAsync(Header.CompanyId, acc.Value, date, _wh.AnalyticId());
        _doc.Lines = rows.Where(r => r.ItemId is not null).Select(r => new StockLine
        {
            ItemId = r.ItemId, AccountId = r.AccountId, QuantityBook = r.Quantity, Quantity = r.Quantity, Price = r.AveragePrice,
        }).ToList();
        if (_doc.Lines.Count == 0) { await Dialogs.InfoAsync(OwnerWindow, "Nu există stocuri pe contul 217 în gestiunea aleasă."); _doc.Lines.Add(new StockLine()); }
        Filling = true;
        try { Refresh(0); } finally { Filling = false; }
        FillEditor();
    }

    /// <summary>Creează un element nou în nomenclator și îl pune în document (articolul — în rândul curent).</summary>
    private void CreateNew(string kind)
    {
        var def = CatalogRegistry.Get(kind);
        var form = new CatalogFormView(Ws, def, new CatalogItem { Base = new AnalyticItem { KindCode = kind } });
        form.Saved += (_, saved) => _ = GuardAsync(async () =>
        {
            var co = Header.CompanyId;
            switch (kind)
            {
                case "item" or "material":
                    var items = await Ws.Services.Catalogs.ListAsync(co, "item", false);
                    var mats = await Ws.Services.Catalogs.ListAsync(co, "material", false);
                    _items = items.Concat(mats).ToDictionary(i => i.Base.Id);
                    _itemKind = items.ToDictionary(i => i.Base.Id, _ => "item").Concat(mats.ToDictionary(i => i.Base.Id, _ => "material")).ToDictionary(k => k.Key, k => k.Value);
                    var choices = new List<AnalyticChoice> { new(null) };
                    choices.AddRange(_items.Values.OrderBy(i => i.Base.Name).Select(i => new AnalyticChoice(i.Base)));
                    Filling = true;
                    try { _item.ItemsSource = choices; } finally { Filling = false; }
                    if (Current is { ItemId: not null }) AddLine();
                    _item.SelectAnalytic(saved.Base.Id);   // declanșează completarea contului, prețului și cotei TVA
                    break;
                case "counterparty":
                    Swap(_head, ref _partner, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("counterparty"), 360));
                    _partner.SelectionChanged += (_, _) => _ = ShowPartnerInfoAsync();
                    _partner.SelectAnalytic(saved.Base.Id);
                    break;
                case "contract":
                    Swap(_head, ref _contract, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("contract"), 360));
                    _contract.SelectAnalytic(saved.Base.Id);
                    break;
                case "accountable":
                    Swap(_head, ref _wh, AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("accountable"), 300));
                    _wh.SelectionChanged += (_, _) => UpdateBook();
                    _wh.SelectAnalytic(saved.Base.Id);
                    break;
            }
        });
        Ws.Host.Open(form);
    }

    /// <summary>Codul fiscal și codul TVA ale partenerului, sub numele lui (ca în antetul facturii).</summary>
    private async Task ShowPartnerInfoAsync()
    {
        if (_partner.AnalyticId() is not { } id) { _partnerInfo.Text = ""; return; }
        try
        {
            var p = await Ws.Services.Catalogs.GetAsync(Header.CompanyId, "counterparty", id);
            _partnerInfo.Text = $"Cod fiscal: {p["fiscal_code"] as string ?? "—"}   Cod TVA: {p["vat_code"] as string ?? "—"}";
        }
        catch { _partnerInfo.Text = ""; }
    }

    private void AddLine()
    {
        var prev = Current;
        _doc.Lines.Add(new StockLine { AccountId = prev?.AccountId, RevenueAccountId = prev?.RevenueAccountId, CostAccountId = prev?.CostAccountId, VatRate = prev?.VatRate ?? 0 });
        Refresh(_doc.Lines.Count - 1);
        FillEditor();
        _item.Focus();
    }

    private void DeleteLine()
    {
        if (Current is null) return;
        var i = _grid.SelectedIndex;
        _doc.Lines.RemoveAt(i);
        Refresh(i);
        FillEditor();
    }

    private void Read()
    {
        _doc.CounterpartyId = _partner.AnalyticId();
        _doc.ContractId = _contract.AnalyticId();
        _doc.WarehouseId = _wh.AnalyticId();
        _doc.WarehouseToId = Is(DocumentTypes.StockTransfer) ? _whTo.AnalyticId() : null;
        _doc.SettlementAccountId = Is(DocumentTypes.GoodsReceipt, DocumentTypes.SalesInvoice) ? _settle.SelectedAccount()?.Id : null;
        _doc.VatAccountId = _vatAcc.SelectedAccount()?.Id;
        _doc.CorrAccountId = Is(DocumentTypes.StockWriteOff, DocumentTypes.InventoryCount) ? _corr.SelectedAccount()?.Id : null;
        _doc.ShortageAccountId = Is(DocumentTypes.InventoryCount) ? _shortage.SelectedAccount()?.Id : null;
        _doc.PartnerDocNo = _partnerNo.Text;
        _doc.PartnerDocDate = _partnerDate.Value();
        _doc.PricesIncludeVat = _withVat.IsChecked == true;
        _doc.FiscalInvoiceNo = Is(DocumentTypes.SalesInvoice) ? _fiscalNo.Text : null;
    }

    protected override string Snapshot()
    {
        return JsonSerializer.Serialize(new
        {
            n = NumberBox.Text, d = DateBox.SelectedDate, p = _partner.AnalyticId(), c = _contract.AnalyticId(), w = _wh.AnalyticId(), w2 = _whTo.AnalyticId(),
            s = _settle.SelectedAccount()?.Id, v = _vatAcc.SelectedAccount()?.Id, co = _corr.SelectedAccount()?.Id, sh = _shortage.SelectedAccount()?.Id,
            pn = _partnerNo.Text, pd = _partnerDate.SelectedDate, iv = _withVat.IsChecked, fn = _fiscalNo.Text, _doc.Lines,
        });
    }

    protected override async Task SaveCoreAsync(bool post)
    {
        Read();
        _doc = await Ws.Services.Stock.SaveAsync(_doc, post);
        Fill();
        if (await Ws.Services.Stock.SequenceBrokenFromAsync(Header.CompanyId) is { } b)
            await Dialogs.InfoAsync(OwnerWindow, $"Documentul este datat înaintea unor ieșiri deja contabilizate. Costul acestora trebuie recalculat: " +
                                                 $"Service → Restabilirea secvenței documentelor de stoc (de la {Fmt.Date(b)}).");
    }

    protected override async Task ReloadCoreAsync()
    {
        _doc = await Ws.Services.Stock.GetAsync(Header.CompanyId, Header.Id);
        Fill();
    }

    protected override async Task PrintAsync()
    {
        if ((Header.IsNew || IsDirty) && !await SaveAsync(IsPosted)) return;
        Ws.Host.Open(new PrintPreviewView(await Print.StockDocAsync(Ws, _doc, _items)));
    }
}

// ====================================================================== rapoarte de stoc
public sealed class StockBalanceView : ReportViewBase<StockBalanceView.Row>
{
    public sealed record Row(Guid AccountId, Guid? ItemId, Guid? WarehouseId, string Account, string Warehouse, string Item, string Qty, string Price, string Amount, bool IsTotal);

    private ComboBox _account = new(), _wh = new();

    private readonly Guid? _initWh, _onlyItem;
    private readonly string _initAccount;

    /// <param name="warehouse">gestiunea preselectată (butonul „Solduri” din nomenclatorul gestionarilor)</param>
    /// <param name="item">doar acest articol (butonul „Solduri” din nomenclatorul mărfurilor)</param>
    public StockBalanceView(Workspace ws, Guid? warehouse = null, Guid? item = null, string account = "217") : base(ws, null, null)
    {
        _initWh = warehouse; _onlyItem = item; _initAccount = account;
        Title = $"Situația stocurilor — {ws.Services.Session.CompanyName}";
        From.IsVisible = false;
        Toolbar.Children[0] = Label("La data:");
        Toolbar.Children.Remove(Toolbar.Children[2]);   // „–”
        Toolbar.Children.Insert(0, Label("Cont:"));
        Toolbar.Children.Insert(1, _account);
        Toolbar.Children.Insert(2, Label("Gestiunea:"));
        Toolbar.Children.Insert(3, _wh);
        AddGenerateButton();
        Grid.Columns.Add(Col("Cont", nameof(Row.Account), 70));
        Grid.Columns.Add(Col("Gestiunea", nameof(Row.Warehouse), 180));
        Grid.Columns.Add(Col("Articol", nameof(Row.Item), 0, minWidth: 200));
        Grid.Columns.Add(Col("Cantitatea", nameof(Row.Qty), 100, true));
        Grid.Columns.Add(Col("Cost mediu", nameof(Row.Price), 110, true));
        Grid.Columns.Add(Col("Valoarea", nameof(Row.Amount), 120, true));
    }

    public override Size DefaultSize => new(1000, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var all = await Ws.AccountsAsync();
        static bool Stock(Account a) => a.IsQuantity && a.Subconto.Any(k => k is "item" or "material");
        var acc = Pickers.AccountBox(all.Where(a => Stock(a) || (a.IsGroup && all.Any(c => c.Code.StartsWith(a.Code + ".") && Stock(c)))), false, 260);
        Toolbar.Children[1] = _account = acc;
        acc.SelectAccount(all.FirstOrDefault(a => a.Code == _initAccount)?.Id);
        Toolbar.Children[3] = _wh = AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("accountable"), 220);
        if (_initWh is { } w) _wh.SelectAnalytic(w);
        await ReloadAsync();
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_account.SelectedAccount() is not { } acc) return [];
        var rows = (await Ws.Services.Stock.StockBalanceAsync(Ws.Services.Session.RequireCompany(), acc.Id, ToDate, _wh.AnalyticId()))
            .Where(r => _onlyItem is null || r.ItemId == _onlyItem).ToList();
        ReportFooter = $"La {Fmt.Date(ToDate)}: {rows.Count} poziții";
        var list = rows.Select(r => new Row(r.AccountId, r.ItemId, r.WarehouseId, r.Account, r.Warehouse, r.Item, Fmt.Qty(r.Quantity),
            r.AveragePrice.ToString("#,##0.00##", System.Globalization.CultureInfo.GetCultureInfo("ro-RO")), Fmt.MoneyZero(r.Amount), false)).ToList();
        list.Add(new Row(Guid.Empty, null, null, "", "", "Total", "", "", Fmt.MoneyZero(rows.Sum(r => r.Amount)), true));
        return list;
    }

    protected override async Task EditAsync(Row r)
    {
        if (r.IsTotal || r.ItemId is null) return;
        var acc = (await Ws.AccountsAsync()).First(a => a.Id == r.AccountId);
        var d = ToDate;
        Ws.Host.Open(new ItemCardView(Ws, acc, r.ItemId.Value, r.WarehouseId, new DateOnly(d.Year, 1, 1), d));
    }
}

public sealed class ItemCardView : ReportViewBase<ItemCardView.Row>
{
    public sealed record Row(string Date, Guid? DocumentId, string Document, string? Content, string InQty, string InAmount, string OutQty, string OutAmount,
        string BalQty, string BalAmount, bool IsTotal);

    private ComboBox _account = new(), _item = new(), _wh = new();
    private readonly Account? _a;
    private readonly Guid? _i, _w;

    public ItemCardView(Workspace ws, Account? account = null, Guid? item = null, Guid? warehouse = null, DateOnly? from = null, DateOnly? to = null) : base(ws, from, to)
    {
        _a = account; _i = item; _w = warehouse;
        Title = "Fișa articolului";
        Toolbar.Children.Insert(0, Label("Cont:"));
        Toolbar.Children.Insert(1, _account);
        Toolbar.Children.Insert(2, Label("Articol:"));
        Toolbar.Children.Insert(3, _item);
        Toolbar.Children.Insert(4, Label("Gestiunea:"));
        Toolbar.Children.Insert(5, _wh);
        AddGenerateButton();
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 85));
        Grid.Columns.Add(Col("Document", nameof(Row.Document), 0, minWidth: 200));
        Grid.Columns.Add(Col("Intrare cant.", nameof(Row.InQty), 90, true));
        Grid.Columns.Add(Col("Intrare sumă", nameof(Row.InAmount), 105, true));
        Grid.Columns.Add(Col("Ieșire cant.", nameof(Row.OutQty), 90, true));
        Grid.Columns.Add(Col("Ieșire sumă", nameof(Row.OutAmount), 105, true));
        Grid.Columns.Add(Col("Sold cant.", nameof(Row.BalQty), 90, true));
        Grid.Columns.Add(Col("Sold sumă", nameof(Row.BalAmount), 110, true));
        Grid.CanUserSortColumns = false;
    }

    public override Size DefaultSize => new(1200, 520);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;

    public override void OnOpened() => _ = RunAsync(async () =>
    {
        var all = await Ws.AccountsAsync();
        Toolbar.Children[1] = _account = Pickers.AccountBox(all.Where(a => !a.IsGroup && a.IsQuantity && a.Subconto.Any(k => k is "item" or "material")), false, 200);
        _account.SelectAccount(_a?.Id ?? all.FirstOrDefault(a => a.Code == "217.1")?.Id);
        var items = (await Ws.AnalyticsAsync("item")).Concat(await Ws.AnalyticsAsync("material"));
        Toolbar.Children[3] = _item = AccountFilters.AnalyticBox(items, 220);
        _item.SelectAnalytic(_i);
        Toolbar.Children[5] = _wh = AccountFilters.AnalyticBox(await Ws.AnalyticsAsync("accountable"), 180);
        _wh.SelectAnalytic(_w);
        if (_i is not null) await ReloadAsync();
    });

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        if (_account.SelectedAccount() is not { } acc || _item.AnalyticId() is not { } item) return [];
        var rows = await Ws.Services.Stock.ItemCardAsync(Ws.Services.Session.RequireCompany(), acc.Id, item, _wh.AnalyticId(), FromDate, ToDate);
        ReportFooter = $"Mișcări: {rows.Count - 2}";
        return rows.Select(r => new Row(Fmt.Date(r.Date), r.DocumentId, r.Document, r.Content, Fmt.Qty(r.InQty), Fmt.Money(r.InAmount), Fmt.Qty(r.OutQty),
            Fmt.Money(r.OutAmount), Fmt.Qty(r.BalanceQty), Fmt.MoneyZero(r.BalanceAmount), r.IsTotal)).ToList();
    }

    protected override Task EditAsync(Row r) { if (r.DocumentId is { } id) OpenDocument(id); return Task.CompletedTask; }
}

public sealed class SalesRegisterView : ReportViewBase<SalesRegisterView.Row>
{
    public sealed record Row(string Date, Guid? DocumentId, string Number, string Customer, string Net, string Vat, string Total, string Status, bool IsTotal);

    public SalesRegisterView(Workspace ws) : base(ws, null, null)
    {
        Title = $"Registrul vânzărilor (facturi) — {ws.Services.Session.CompanyName}";
        AddGenerateButton();
        Grid.Columns.Add(Col("Data", nameof(Row.Date), 85));
        Grid.Columns.Add(Col("Numărul", nameof(Row.Number), 90));
        Grid.Columns.Add(Col("Cumpărător", nameof(Row.Customer), 0, minWidth: 200));
        Grid.Columns.Add(Col("Fără TVA", nameof(Row.Net), 115, true));
        Grid.Columns.Add(Col("TVA", nameof(Row.Vat), 100, true));
        Grid.Columns.Add(Col("Total", nameof(Row.Total), 115, true));
        Grid.Columns.Add(Col("", nameof(Row.Status), 30));
    }

    public override Size DefaultSize => new(900, 500);
    protected override string? RowClass(Row r) => r.IsTotal ? "total" : null;
    public override void OnOpened() => _ = RunAsync(ReloadAsync);

    protected override async Task<IReadOnlyList<Row>> GenerateAsync()
    {
        var rows = await Ws.Services.Stock.SalesRegisterAsync(Ws.Services.Session.RequireCompany(), FromDate, ToDate);
        ReportFooter = $"Facturi: {rows.Count} (✔ contabilizate)";
        var list = rows.Select(r => new Row(Fmt.Date(r.Date), r.DocumentId, r.Number, r.Customer, Fmt.MoneyZero(r.Net), Fmt.MoneyZero(r.Vat), Fmt.MoneyZero(r.Total),
            r.Posted ? "✔" : "", false)).ToList();
        var posted = rows.Where(r => r.Posted).ToList();
        list.Add(new Row("", null, "", "Total contabilizate", Fmt.MoneyZero(posted.Sum(r => r.Net)), Fmt.MoneyZero(posted.Sum(r => r.Vat)), Fmt.MoneyZero(posted.Sum(r => r.Total)), "", true));
        return list;
    }

    protected override Task EditAsync(Row r) { if (r.DocumentId is { } id) OpenDocument(id); return Task.CompletedTask; }
}
