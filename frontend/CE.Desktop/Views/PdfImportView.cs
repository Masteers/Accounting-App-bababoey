using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Documents;
using CE.Platform.PdfImport;

namespace CE.Desktop.Views;

/// <summary>
/// Документы → Импорт из PDF: lista PDF-urilor încărcate (stările recunoașterii, verificării și contabilizării), detaliile extrase
/// (câmpuri cu încredere, rânduri, tranzacții, verificări) și previzualizarea PDF-ului cu zona câmpului selectat evidențiată.
/// </summary>
public sealed class PdfImportView : ListViewBase<PdfImportView.ImportRow>
{
    private readonly Workspace _ws;
    private readonly Guid? _focusImport;
    private PdfImportDetail? _detail;

    // detalii
    private readonly DataGrid _fields = Grid0();
    private readonly DataGrid _lines = Grid0();
    private readonly DataGrid _tx = Grid0();
    private readonly DataGrid _checks = Grid0();
    private readonly DataGrid _docs = Grid0();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 2), FontWeight = FontWeight.SemiBold };
    private readonly TabControl _tabs = new();

    // previzualizare
    private readonly Image _page = new() { Stretch = Stretch.None };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly TextBlock _pageInfo = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
    private readonly ScrollViewer _pdfScroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    private int _pageNo = 1;
    private double _zoom = 1.3;
    private PdfPageImage? _image;
    private PdfBox? _highlight;
    private readonly Dictionary<(Guid, int, double), PdfPageImage> _cache = [];

    public sealed record ImportRow(PdfImportListItem Item, string CompanyLabel)
    {
        public Guid Id => Item.Id;
        public string FileName => Item.FileName;
        public string Category => Item.CategoryName;
        public string Kind => Item.KindName;
        public string Company => CompanyLabel;
        public string Date => Item.DocDate is { } d ? Fmt.Date(d) : "";
        public string Number => Item.DocNumber ?? "";
        public string Partner => Item.PartnerName ?? "";
        public string FiscalCode => Item.PartnerFiscalCode ?? "";
        public string Amount => Item.Amount is { } a ? Fmt.MoneyZero(a) : "";
        public string Currency => Item.Currency ?? "";
        public string Vat => Item.VatAmount is { } v ? Fmt.Money(v) : "";
        public string Recognition => Item.RecognitionState;
        public string Verification => Item.VerificationState;
        public string Accounting => Item.AccountingState;
        public string Status => Item.StatusName;
        public string Imported => Item.ImportedAt.ToString("dd.MM.yyyy HH:mm");
        public string ImportedBy => Item.ImportedBy ?? "";
    }

    public sealed record FieldRow(string Label, string Value, string Confidence, string Level, string State, string Source, string Page, string Note, PdfBox? Box);
    public sealed record LineRow(int No, string Name, string Unit, string Quantity, string Price, string Amount, string VatRate, string Vat, string Total, string Confidence, string Note, PdfBox? Box);
    public sealed record TxRow(int No, string Date, string Doc, string In, string Out, string Partner, string FiscalCode, string Iban, string Category, string Purpose, string Confidence, string Note, PdfBox? Box);
    public sealed record CheckRow(string Icon, string Group, string Message, string? Field);
    public sealed record DocRow(Guid Id, string Type, string Number, string Date, string Total, string State, string DocType);

    /// <summary>Categoria aleasă în „Импорт документов” (null = toate importurile, ex. deschis din „PDF original” al unui document).</summary>
    private readonly string? _category;

    public PdfImportView(Workspace ws, Guid? focusImport = null, string? category = null)
    {
        _ws = ws;
        _focusImport = focusImport;
        _category = category;
        Title = category is null ? "Импорт документов — toate PDF-urile importate" : "Импорт документов — " + PdfImportCategories.NameOf(category);
        var s = ws.Services.Session;
        var edit = s.Can(Permissions.EditDocuments);
        void T(string text, string tip, Func<Task> a, bool enabled = true)
        {
            var b = FormBuilder.Tool(null, text, tip, () => _ = RunAsync(a));
            b.IsEnabled = enabled;
            Toolbar.Children.Add(b);
        }
        T("Выбрать файл", category is null
            ? "Alegeți categoria din Документы → Импорт документов pentru a încărca fișiere"
            : $"Alegeți unul sau mai multe PDF-uri de oriunde din calculator pentru „{PdfImportCategories.ShortName(category)}” (originalul se păstrează nemodificat)",
            UploadAsync, edit && category is not null);
        T("Распознать", "Recunoaște (din nou) documentul selectat: text sau OCR, tipul, câmpurile", RecognizeAsync, edit);
        T("Проверить", "Verifică firma, partenerii, sumele, datele și duplicatele", VerifyAsync, edit);
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
        T("Создать документ", "Arată documentul propus (partener, rânduri, TVA, totaluri, conturi) și, după confirmare, îl creează necontabilizat", CreateAsync, edit);
        T("Открыть документ", "Deschide documentul creat sau documentul pregătit, pentru completare", OpenDocumentAsync, edit);
        T("Провести", "Contabilizează documentele create (după confirmare)", PostAsync, edit && s.Can(Permissions.PostDocuments));
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
        T("Удалить", "Șterge importul (permis doar dacă nu există documente contabile create din el)", DeleteAsync, edit);
        T("PDF", "Deschide fișierul PDF original în programul implicit", OpenPdfAsync, edit);
        Toolbar.Children.Add(FormBuilder.ToolSeparator());
        Toolbar.Children.Add(FormBuilder.IconButton("refresh", "Actualizează (F5)", () => _ = RunAsync(ReloadAsync)));
        AddExportAndColumns();

        if (category is null) Grid.Columns.Add(Col("Categorie", nameof(ImportRow.Category), 90));
        Grid.Columns.Add(Col("Fișier", nameof(ImportRow.FileName), 170));
        Grid.Columns.Add(Col("Tip document", nameof(ImportRow.Kind), 170));
        Grid.Columns.Add(Col("Firma", nameof(ImportRow.Company), 120));
        Grid.Columns.Add(Col("Data", nameof(ImportRow.Date), 80));
        Grid.Columns.Add(Col("Număr", nameof(ImportRow.Number), 110));
        Grid.Columns.Add(Col("Partener", nameof(ImportRow.Partner), 170));
        Grid.Columns.Add(Col("IDNO", nameof(ImportRow.FiscalCode), 105));
        Grid.Columns.Add(Col("Suma", nameof(ImportRow.Amount), 95, numeric: true));
        Grid.Columns.Add(Col("Val.", nameof(ImportRow.Currency), 40));
        Grid.Columns.Add(Col("TVA", nameof(ImportRow.Vat), 80, numeric: true));
        Grid.Columns.Add(Col("Recunoaștere", nameof(ImportRow.Recognition), 110));
        Grid.Columns.Add(Col("Verificare", nameof(ImportRow.Verification), 160));
        Grid.Columns.Add(Col("Contabilitate", nameof(ImportRow.Accounting), 100));
        Grid.Columns.Add(Col("Încărcat", nameof(ImportRow.Imported), 110));
        Grid.Columns.Add(Col("De către", nameof(ImportRow.ImportedBy), 110));
        Grid.SelectionChanged += (_, _) => _ = RunAsync(LoadDetailAsync);

        // ---- detalii
        AddCols(_fields, ("Câmp", "Label", 150), ("Valoare", "Value", 220), ("Încredere", "Confidence", 70), ("Nivel", "Level", 70), ("Stare", "State", 110),
            ("Sursa", "Source", 60), ("Pag.", "Page", 40), ("Notă", "Note", 0));
        AddCols(_lines, ("Nr", "No", 35), ("Denumire", "Name", 230), ("U.m.", "Unit", 45), ("Cantitate", "Quantity", 70), ("Preț", "Price", 80), ("Valoare", "Amount", 85),
            ("TVA %", "VatRate", 50), ("TVA", "Vat", 75), ("Total", "Total", 85), ("Încredere", "Confidence", 70), ("Notă", "Note", 0));
        AddCols(_tx, ("Nr", "No", 35), ("Data", "Date", 75), ("Doc.", "Doc", 80), ("Încasare", "In", 85), ("Plată", "Out", 85), ("Partener", "Partner", 170),
            ("IDNO", "FiscalCode", 100), ("IBAN", "Iban", 170), ("Categorie", "Category", 80), ("Destinația", "Purpose", 260), ("Încredere", "Confidence", 70), ("Notă", "Note", 0));
        AddCols(_checks, ("", "Icon", 26), ("Grup", "Group", 110), ("Mesaj", "Message", 0));
        AddCols(_docs, ("Document", "Type", 170), ("Nr.", "Number", 80), ("Data", "Date", 80), ("Suma", "Total", 90), ("Stare", "State", 0));
        foreach (var g in new[] { _fields, _lines, _tx })
            g.SelectionChanged += (_, _) => Highlight(g.SelectedItem switch { FieldRow f => f.Box, LineRow l => l.Box, TxRow t => t.Box, _ => null });
        _checks.SelectionChanged += (_, _) =>
        {
            if (_checks.SelectedItem is CheckRow { Field: { } key } && _detail?.Recognition?.Field(key) is { } f) Highlight(f.Box);
        };
        _docs.DoubleTapped += async (_, _) => { if (_docs.SelectedItem is DocRow d) await RunAsync(() => DocumentForms.OpenAsync(_ws, d.Id, d.DocType)); };
        _tabs.ItemsSource = new[]
        {
            new TabItem { Header = "Câmpuri", Content = _fields },
            new TabItem { Header = "Rânduri", Content = _lines },
            new TabItem { Header = "Tranzacții", Content = _tx },
            new TabItem { Header = "Verificări", Content = _checks },
            new TabItem { Header = "Documente create", Content = _docs },
        };

        // ---- previzualizare
        var pageBox = new Grid();
        pageBox.Children.Add(_page);
        pageBox.Children.Add(_overlay);
        _pdfScroll.Content = new Border { Background = Brushes.Gray, Padding = new Thickness(6), Child = pageBox, HorizontalAlignment = HorizontalAlignment.Left };
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(0, 0, 0, 2) };
        nav.Children.Add(FormBuilder.Tool(null, "◀", "Pagina anterioară", () => _ = RunAsync(() => ShowPageAsync(_pageNo - 1))));
        nav.Children.Add(FormBuilder.Tool(null, "▶", "Pagina următoare", () => _ = RunAsync(() => ShowPageAsync(_pageNo + 1))));
        nav.Children.Add(FormBuilder.Tool(null, "−", "Micșorează", () => { _zoom = Math.Max(0.5, _zoom - 0.25); _ = RunAsync(() => ShowPageAsync(_pageNo)); }));
        nav.Children.Add(FormBuilder.Tool(null, "+", "Mărește", () => { _zoom = Math.Min(3, _zoom + 0.25); _ = RunAsync(() => ShowPageAsync(_pageNo)); }));
        nav.Children.Add(_pageInfo);
        var preview = new DockPanel();
        DockPanel.SetDock(nav, Dock.Top);
        preview.Children.Add(nav);
        preview.Children.Add(_pdfScroll);

        var lower = new Grid { ColumnDefinitions = new ColumnDefinitions("3*,4,2*"), MinHeight = 260 };
        var left = new DockPanel();
        DockPanel.SetDock(_summary, Dock.Top);
        left.Children.Add(_summary);
        left.Children.Add(_tabs);
        Avalonia.Controls.Grid.SetColumn(left, 0);
        var split = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Background = Brushes.LightGray };
        Avalonia.Controls.Grid.SetColumn(split, 1);
        Avalonia.Controls.Grid.SetColumn(preview, 2);
        lower.Children.Add(left); lower.Children.Add(split); lower.Children.Add(preview);

        // lista sus, detaliile și PDF-ul jos (separator reglabil)
        var dock = (DockPanel)Content!;
        dock.Children.Remove(Grid);
        var body = new Grid { RowDefinitions = new RowDefinitions("2*,4,3*") };
        Avalonia.Controls.Grid.SetRow(Grid, 0);
        var hsplit = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brushes.LightGray };
        Avalonia.Controls.Grid.SetRow(hsplit, 1);
        Avalonia.Controls.Grid.SetRow(lower, 2);
        body.Children.Add(Grid); body.Children.Add(hsplit); body.Children.Add(lower);
        dock.Children.Add(body);

        var ocrNote = new TextBlock
        {
            Margin = new Thickness(4, 0, 4, 2), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap,
            Text = (category is null ? "" : $"Se creează în: {PdfImportCategories.TargetOf(category)}. Acceptă: {string.Join(", ", PdfImportCategories.KindsOf(category).Select(PdfDocKinds.NameOf))}.\n") +
                   "Procesare locală: documentele nu se trimit la servicii externe. " + ws.Services.PdfImport.OcrDescription,
        };
        SetSecondToolbar(ocrNote);
        ws.DocumentsChanged += (_, _) => { if (IsAttachedToVisualTree()) _ = RunAsync(ReloadAsync); };
    }

    private bool IsAttachedToVisualTree() => TopLevel.GetTopLevel(this) is not null;

    public override Size DefaultSize => new(1250, 760);
    protected override bool CanEdit => false;
    protected override Func<ImportRow, object>? KeyOf => r => r.Id;
    protected override string? RowClass(ImportRow r) => r.Item.Status == PdfImportStatus.Error ? "deleted" : null;
    protected override string FooterText(IReadOnlyList<ImportRow> items) =>
        $"Documente: {items.Count}; de verificat: {items.Count(i => i.Item.Status is PdfImportStatus.NeedsReview or PdfImportStatus.Error)}; " +
        $"create: {items.Count(i => i.Item.Documents > 0)}; contabilizate: {items.Count(i => i.Item.Status == PdfImportStatus.Posted)}";

    private static DataGrid Grid0() => new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, CanUserResizeColumns = true, CanUserSortColumns = true, SelectionMode = DataGridSelectionMode.Single,
    };

    private static void AddCols(DataGrid g, params (string Header, string Path, double Width)[] cols)
    {
        foreach (var (h, p, w) in cols)
        {
            var c = Col(h, p, w);
            if (p is "Quantity" or "Price" or "Amount" or "Vat" or "Total" or "In" or "Out" or "Confidence" or "VatRate") c.CellStyleClasses.Add("num");
            g.Columns.Add(c);
        }
    }

    private Guid Company => _ws.Services.Session.RequireCompany();
    private IPdfImportService Svc => _ws.Services.PdfImport;

    protected override async Task<IReadOnlyList<ImportRow>> LoadAsync()
    {
        var list = _category is null ? await Svc.ListAsync(Company) : await Svc.ListAsync(Company, _category);
        var name = _ws.Services.Session.CompanyName ?? "";
        var rows = list.Select(i => new ImportRow(i, i.DocKind switch
        {
            PdfDocKinds.Foreign => "altă firmă",
            null or PdfDocKinds.Unknown => "—",
            _ => name,
        })).ToList();
        if (_focusImport is { } f && rows.FirstOrDefault(r => r.Id == f) is { } hit)
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { Grid.SelectedItem = hit; Grid.ScrollIntoView(hit, null); });
        return rows;
    }

    // ------------------------------------------------------------------ detalii

    private async Task LoadDetailAsync()
    {
        if (Selected is not { } row) { Show(null); return; }
        var d = await Svc.GetAsync(Company, row.Id);
        if (Selected?.Id != row.Id) return;
        Show(d);
        _pageNo = 1;
        _highlight = null;
        await ShowPageAsync(1);
    }

    private static string Pct(double c) => c <= 0 ? "" : $"{c * 100:0}%";

    private void Show(PdfImportDetail? d)
    {
        _detail = d;
        var r = d?.Recognition;
        if (d is null) { _summary.Text = ""; _fields.ItemsSource = _lines.ItemsSource = _tx.ItemsSource = _checks.ItemsSource = _docs.ItemsSource = null; return; }
        _summary.Text = d.Error is not null ? "Eroare: " + d.Error
            : r is null ? "Documentul nu a fost încă recunoscut („Распознать”)."
            : $"{PdfDocKinds.NameOf(r.Kind)} — {r.Format ?? "format necunoscut"}; text: {(r.TextSource == "ocr" ? "OCR (scanat)" : r.TextSource == "mixed" ? "text + OCR" : "stratul de text al PDF-ului")}; " +
              $"încredere tip: {Pct(r.KindConfidence)}. {r.KindReason}";
        if (r is null) { _fields.ItemsSource = _lines.ItemsSource = _tx.ItemsSource = null; }
        else
        {
            var fields = r.Fields.Select(f => new FieldRow(f.Label, f.Value ?? "", Pct(f.Confidence), ConfidenceLevel.Of(f.Confidence), FieldStatus.NameOf(f.Status),
                f.Source, f.Box is null ? "" : f.Box.Page.ToString(), f.Note ?? "", f.Box)).ToList();
            void Party(string role, PartyInfo p)
            {
                if (p.IsEmpty) return;
                fields.Add(new FieldRow($"{role}: denumire", p.Name ?? "", "", "", "", "", p.Box?.Page.ToString() ?? "", "", p.Box));
                fields.Add(new FieldRow($"{role}: cod fiscal", p.FiscalCode ?? "(lipsește)", "", "", p.FiscalCode is null ? FieldStatus.NameOf(FieldStatus.Missing) : "", "", "", "", p.Box));
                if (p.VatCode is not null) fields.Add(new FieldRow($"{role}: cod TVA", p.VatCode, "", "", "", "", "", "", p.Box));
                if (p.Address is not null) fields.Add(new FieldRow($"{role}: adresa", p.Address, "", "", "", "", "", "", p.Box));
                if (p.Iban is not null) fields.Add(new FieldRow($"{role}: IBAN", p.Iban + (p.BankCode is null ? "" : $" ({p.BankCode})"), "", "", "", "", "", p.BankName ?? "", p.Box));
            }
            if (r.Kind is PdfDocKinds.BankStatement) { Party("Titular", r.Holder); Party("Banca", r.Supplier); }
            else if (r.Kind is PdfDocKinds.PaymentOrder) { Party("Plătitor", r.Holder); Party("Beneficiar", r.Beneficiary); }
            else { Party("Furnizor", r.Supplier); Party("Cumpărător", r.Buyer); if (!r.Holder.IsEmpty) Party("Titular", r.Holder); }
            _fields.ItemsSource = fields;
            var n = 0;
            _lines.ItemsSource = r.Lines.Select(l => new LineRow(++n, l.Name, l.Unit ?? "", Fmt.Qty(l.Quantity), Fmt.Price(l.Price), Fmt.MoneyZero(l.Amount),
                l.VatRate is { } v ? $"{v:0.##}" : "-", Fmt.Money(l.VatAmount), Fmt.MoneyZero(l.Total), Pct(l.Confidence), l.Note ?? "", l.Box)).ToList();
            _tx.ItemsSource = r.Transactions.Select(t => new TxRow(t.No, Fmt.Date(t.Date), t.DocNumber ?? "", t.Direction > 0 ? Fmt.MoneyZero(t.Amount) : "",
                t.Direction < 0 ? Fmt.MoneyZero(t.Amount) : "", t.CounterpartyName ?? "", t.CounterpartyFiscalCode ?? "", t.CounterpartyIban ?? "",
                t.Category switch { "commission" => "comision", "salary" => "salariu", "treasury" => "buget", "partner" => "partener", _ => "altele" }, t.Purpose ?? "", Pct(t.Confidence), t.Note ?? "", t.Box)).ToList();
        }
        _checks.ItemsSource = d.Checks.Select(c => new CheckRow(c.Severity switch
        {
            CheckSeverity.Error => "✖", CheckSeverity.Warning => "⚠", CheckSeverity.Ok => "✔", _ => "ⓘ",
        }, c.Group, c.Message, c.Field)).OrderBy(c => c.Icon switch { "✖" => 0, "⚠" => 1, "ⓘ" => 2, _ => 3 }).ToList();
        _docs.ItemsSource = d.Documents.Select(x => new DocRow(x.DocumentId, x.TypeName, x.Number, Fmt.Date(x.DocDate), Fmt.MoneyZero(x.Total),
            x.MarkedDeleted ? "marcat pentru ștergere" : x.Posted ? "✔ contabilizat" : "necontabilizat", x.DocType)).ToList();
        if (d.Checks.Any(c => c.Severity is CheckSeverity.Error or CheckSeverity.Warning)) _tabs.SelectedIndex = 3;
        else if (r is { Transactions.Count: > 0 }) _tabs.SelectedIndex = 2;
        else if (r is { Lines.Count: > 0 } && _tabs.SelectedIndex is 2 or 3) _tabs.SelectedIndex = 1;
    }

    // ------------------------------------------------------------------ previzualizare

    private async Task ShowPageAsync(int page)
    {
        if (Selected is not { } row || _detail is null) { _page.Source = null; _overlay.Children.Clear(); _pageInfo.Text = ""; return; }
        var count = Math.Max(1, _detail.PageCount);
        page = Math.Clamp(page, 1, count);
        _pageNo = page;
        var key = (row.Id, page, _zoom);
        if (!_cache.TryGetValue(key, out var img))
        {
            img = await Task.Run(() => Svc.RenderPageAsync(Company, row.Id, page, _zoom));
            if (_cache.Count > 30) _cache.Clear();
            _cache[key] = img;
        }
        if (Selected?.Id != row.Id) return;
        _image = img;
        var bmp = new WriteableBitmap(new PixelSize(img.Width, img.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = bmp.Lock())
        {
            for (var y = 0; y < img.Height; y++)
                Marshal.Copy(img.Bgra, y * img.Width * 4, fb.Address + y * fb.RowBytes, img.Width * 4);
        }
        _page.Source = bmp;
        _overlay.Width = img.Width; _overlay.Height = img.Height;
        _pageInfo.Text = $"Pagina {page} din {count}   ({_zoom * 100 / 1.3:0}%)";
        DrawHighlight();
    }

    private void Highlight(PdfBox? box)
    {
        _highlight = box;
        if (box is not null && box.Page != _pageNo) { _ = RunAsync(() => ShowPageAsync(box.Page)); return; }
        DrawHighlight();
    }

    private void DrawHighlight()
    {
        _overlay.Children.Clear();
        if (_highlight is not { } b || _image is null || b.Page != _pageNo) return;
        var s = _image.Scale;
        var rect = new Rectangle
        {
            Width = Math.Max(4, (b.X1 - b.X0) * s + 6), Height = Math.Max(4, (b.Y1 - b.Y0) * s + 6),
            Stroke = Brushes.Red, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(50, 255, 220, 0)),
        };
        Canvas.SetLeft(rect, b.X0 * s - 3);
        Canvas.SetTop(rect, b.Y0 * s - 3);
        _overlay.Children.Add(rect);
        // derulează previzualizarea până la zona evidențiată
        var target = new Vector(Math.Max(0, b.X0 * s - 60), Math.Max(0, b.Y0 * s - 80));
        _pdfScroll.Offset = target;
    }

    // ------------------------------------------------------------------ acțiuni

    private async Task UploadAsync()
    {
        if (_category is null) { await Dialogs.InfoAsync(OwnerWindow, "Alegeți întâi categoria: Документы → Импорт документов (Банк, Поступления sau Реализации)."); return; }
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } sp) return;
        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Выбрать файл — {PdfImportCategories.NameOf(_category)}", AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("PDF") { Patterns = ["*.pdf", "*.PDF"] }],
        });
        if (files.Count == 0) return;
        var errors = new List<string>();
        Guid? last = null;
        var i = 0;
        foreach (var f in files)
        {
            Footer.Text = $"Se încarcă și se recunoaște {++i}/{files.Count}: {f.Name}…";
            try
            {
                await using var st = await f.OpenReadAsync();
                using var ms = new MemoryStream();
                await st.CopyToAsync(ms);
                var id = await Task.Run(() => Svc.UploadAsync(Company, f.Name, ms.ToArray(), _category));
                last = id;
                var d = await Task.Run(() => Svc.RecognizeAsync(Company, id));
                // tipul nu corespunde categoriei: utilizatorul este avertizat, documentul nu se creează
                if (d.Checks.FirstOrDefault(c => c.Group == "Categorie" && c.Severity == CheckSeverity.Error) is { } wrong) errors.Add($"{f.Name}: {wrong.Message}");
            }
            catch (DomainException ex) { errors.Add($"{f.Name}: {ex.Message}"); }
        }
        await ReloadAsync();
        if (last is { } l && (Grid.ItemsSource as IEnumerable<ImportRow>)?.FirstOrDefault(r => r.Id == l) is { } hit) Grid.SelectedItem = hit;
        if (errors.Count > 0) await Dialogs.ErrorAsync(OwnerWindow, string.Join("\n\n", errors), "Unele fișiere nu pot fi importate în această categorie");
    }

    private async Task RecognizeAsync()
    {
        if (Selected is not { } row) return;
        Footer.Text = $"Se recunoaște „{row.FileName}”…";
        await Task.Run(() => Svc.RecognizeAsync(Company, row.Id));
        _cache.Clear();
        await ReloadAsync();
        await LoadDetailAsync();
    }

    private async Task VerifyAsync()
    {
        if (Selected is not { } row) return;
        await Svc.VerifyAsync(Company, row.Id);
        await ReloadAsync();
        await LoadDetailAsync();
    }

    private async Task CreateAsync()
    {
        if (Selected is not { } row) return;
        // formularul de verificare: documentul propus, comparat cu PDF-ul; nimic nu se salvează până la confirmare
        var preview = await Task.Run(() => Svc.PreviewAsync(Company, row.Id));
        var choice = await PdfImportConfirm.ShowAsync(OwnerWindow, preview, row.FileName, _ws.Services.Session.CompanyName ?? "");
        if (choice == PdfConfirmResult.OpenForm) { await OpenDraftAsync(row); return; }
        if (choice != PdfConfirmResult.Create) return;
        try
        {
            var d = await Task.Run(() => Svc.CreateDocumentsAsync(Company, row.Id));
            _ws.NotifyDocumentsChanged();
            if (d.Item.DocKind is not null) _ws.NotifyAnalyticsChanged("counterparty");
            await ReloadAsync();
            var live = d.Documents.Where(x => !x.MarkedDeleted).ToList();
            await Dialogs.InfoAsync(OwnerWindow, "Au fost create (necontabilizate):\n" + string.Join("\n", live.Select(x =>
                $"{x.TypeName} nr. {x.Number} din {Fmt.Date(x.DocDate)} — {Fmt.MoneyZero(x.Total)} — jurnalul {Journals.NameOf(JournalClassifier.OfNativeType(x.DocType))}")) +
                "\n\nDocumentele se deschid pentru verificare; contabilizarea — „Провести”.");
            foreach (var x in live.Take(6)) await DocumentForms.OpenAsync(_ws, x.DocumentId, x.DocType);
        }
        catch (ValidationException ex)
        {
            var open = ex.Errors.Any(e => e.StartsWith("Documentul nu poate fi creat automat"));
            if (open && await Dialogs.ConfirmAsync(OwnerWindow, string.Join("\n", ex.Errors) + "\n\nDeschideți documentul pregătit pentru completare?", "Date de completat"))
                await OpenDraftAsync(row);
            else if (!open) await Dialogs.ErrorAsync(OwnerWindow, string.Join("\n", ex.Errors), "Documentul nu a fost creat");
        }
    }

    private async Task OpenDocumentAsync()
    {
        if (Selected is not { } row) return;
        var d = await Svc.GetAsync(Company, row.Id);
        var live = d.Documents.Where(x => !x.MarkedDeleted).ToList();
        if (live.Count > 0)
        {
            foreach (var x in live.Take(12)) await DocumentForms.OpenAsync(_ws, x.DocumentId, x.DocType);
            if (live.Count > 12) await Dialogs.InfoAsync(OwnerWindow, $"Au fost deschise primele 12 din {live.Count} documente; restul sunt în fila „Documente create”.");
            return;
        }
        // nimic creat încă: întâi formularul de verificare (cu partenerii / articolele noi propuse)
        await CreateAsync();
    }

    /// <summary>Deschide formularul obișnuit, completat din PDF; după salvare documentul se leagă de import.</summary>
    private async Task OpenDraftAsync(ImportRow row)
    {
        var draft = await Task.Run(() => Svc.BuildDraftAsync(Company, row.Id));
        if (draft.CreatedCatalogItems.Count > 0) _ws.NotifyAnalyticsChanged("counterparty");
        var views = new List<DocFormBase>();
        views.AddRange(draft.Stock.Select(s => (DocFormBase)new StockDocView(_ws, s)));
        views.AddRange(draft.Bank.Select(b => (DocFormBase)new BankStatementView(_ws, b)));
        if (draft.PaymentOrder is { } po) views.Add(new PaymentOrderView(_ws, po));
        if (views.Count == 0)
        {
            await Dialogs.InfoAsync(OwnerWindow, string.Join("\n", draft.Unresolved.DefaultIfEmpty("Nu există document de creat.")));
            return;
        }
        var id = row.Id;
        foreach (var v in views)
        {
            v.Saved += h => _ = RunAsync(async () =>
            {
                await Svc.LinkDocumentAsync(Company, id, h.Id);
                await ReloadAsync();
            });
            _ws.Host.Open(v);
        }
        if (draft.Unresolved.Count > 0)
            await Dialogs.InfoAsync(OwnerWindow, "Documentul pregătit din PDF (nesalvat). Completați înainte de salvare:\n" + string.Join("\n", draft.Unresolved), "Document pregătit");
    }

    private async Task PostAsync()
    {
        if (Selected is not { } row) return;
        if (row.Item.Documents == 0) { await Dialogs.InfoAsync(OwnerWindow, "Creați întâi documentul („Создать документ”)."); return; }
        if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Contabilizați {row.Item.Documents} document(e) create din „{row.FileName}”?\nVerificați documentele înainte de contabilizare.", "Провести")) return;
        await Svc.PostAsync(Company, row.Id);
        _ws.NotifyDocumentsChanged();
        await ReloadAsync();
    }

    private async Task DeleteAsync()
    {
        if (Selected is not { } row) return;
        if (!await Dialogs.ConfirmAsync(OwnerWindow, $"Ștergeți importul „{row.FileName}” și fișierul PDF păstrat?\nOperația se înregistrează în jurnalul de audit.")) return;
        await Svc.DeleteAsync(Company, row.Id);
        await ReloadAsync();
    }

    private async Task OpenPdfAsync()
    {
        if (Selected is not { } row) return;
        var data = await Svc.GetFileAsync(Company, row.Id);
        // copie temporară doar pentru utilizatorul curent (originalul rămâne în baza de date)
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ContabilitateEnterprise", "pdf");
        Directory.CreateDirectory(dir);
        var safe = string.Concat(row.FileName.Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        var path = System.IO.Path.Combine(dir, $"{row.Id:N}_{safe}");
        await File.WriteAllBytesAsync(path, data);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }
}
