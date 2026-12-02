using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Companies;

namespace CE.Desktop.Views;

public sealed class CompanyListView : ListViewBase<CompanyListItem>
{
    private readonly Workspace _ws;
    private readonly CheckBox _showDeleted = new() { Content = "Afișează marcate pentru ștergere", Margin = new Thickness(12, 0, 0, 0) };

    public CompanyListView(Workspace ws)
    {
        _ws = ws;
        Title = "Organizații (firme)";
        AddStandardButtons(CanEdit);
        Toolbar.Children.Add(FormBuilder.ToolButton("✔ Firmă curentă", "Face firma selectată firmă curentă", () => _ = RunAsync(SelectCurrentAsync)));
        if (CanEdit)
        {
            Toolbar.Children.Add(FormBuilder.ToolButton("🔒 Activă / inactivă", "Activează sau dezactivează firma selectată", () => _ = RunAsync(ToggleActiveAsync)));
        }
        Toolbar.Children.Add(FormBuilder.ToolButton("🗂 Documentele firmei", "Jurnalul general al firmei selectate", () => _ = RunAsync(OpenDocumentsAsync)));
        Toolbar.Children.Add(_showDeleted);
        _showDeleted.IsCheckedChanged += async (_, _) => await RunAsync(ReloadAsync);

        Grid.Columns.Add(new DataGridTextColumn { Header = "", Binding = new Binding(nameof(CompanyListItem.IsMarkedDeleted)) { Converter = MarkConverter.Instance }, Width = new DataGridLength(24) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Denumire", Binding = new Binding(nameof(CompanyListItem.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 150 });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Forma", Binding = new Binding(nameof(CompanyListItem.LegalForm)), Width = new DataGridLength(70) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Cod fiscal (IDNO)", Binding = new Binding(nameof(CompanyListItem.FiscalCode)), Width = new DataGridLength(130) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Cod TVA", Binding = new Binding(nameof(CompanyListItem.VatCode)), Width = new DataGridLength(90) });
        Grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Plătitor TVA", Binding = new Binding(nameof(CompanyListItem.IsVatPayer)), Width = new DataGridLength(90) });
        Grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Activă", Binding = new Binding(nameof(CompanyListItem.IsActive)), Width = new DataGridLength(60) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Regim fiscal", Binding = new Binding(nameof(CompanyListItem.TaxRegime)) { Converter = RegimeConverter.Instance }, Width = new DataGridLength(200) });

        ws.CompaniesChanged += async (_, _) => await RunAsync(ReloadAsync);
    }

    public override Size DefaultSize => new(1000, 440);
    protected override bool CanEdit => _ws.Services.Session.Can(Permissions.EditCompanies);
    protected override bool SupportsCopy => true;

    /// <summary>Duplicare (F9): firmă nouă cu configurația celei selectate, fără cod fiscal, documente sau solduri.</summary>
    protected override async Task CopyAsync(CompanyListItem item)
    {
        var name = await Dialogs.PromptAsync(OwnerWindow, "Duplicarea firmei",
            $"Denumirea firmei noi (se preiau rechizitele și configurația lui „{item.Name}”; codul fiscal, documentele și soldurile NU se copiază):", item.Name + " (copie)");
        if (string.IsNullOrWhiteSpace(name)) return;
        var created = await _ws.Services.Companies.DuplicateAsync(item.Id, name.Trim());
        _ws.NotifyCompaniesChanged();
        _ws.Host.Open(new CompanyFormView(_ws, created), "company:" + created.Id);
    }

    private async Task ToggleActiveAsync()
    {
        if (Selected is not { } s) return;
        var c = await _ws.Services.Companies.GetAsync(s.Id);
        if (!await Dialogs.ConfirmAsync(OwnerWindow, c.IsActive ? $"Dezactivați firma „{c.Name}”? (datele rămân; firma nu mai apare ca activă)" : $"Activați firma „{c.Name}”?")) return;
        c.IsActive = !c.IsActive;
        await _ws.Services.Companies.SaveAsync(c);
        _ws.NotifyCompaniesChanged();
    }

    private Task OpenDocumentsAsync()
    {
        if (Selected is not { } s) return Task.CompletedTask;
        if (_ws.Services.Session.CompanyId != s.Id) _ws.Services.Session.SelectCompany(s.Id, s.Name);
        _ws.Host.Open(new DocumentJournalView(_ws, JournalDef.General));
        return Task.CompletedTask;
    }

    private sealed class RegimeConverter : Avalonia.Data.Converters.IValueConverter
    {
        public static readonly RegimeConverter Instance = new();
        public object? Convert(object? v, Type t, object? p, System.Globalization.CultureInfo c) =>
            Company.TaxRegimes.FirstOrDefault(r => r.Code == v as string).Name ?? v;
        public object? ConvertBack(object? v, Type t, object? p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }
    protected override Func<CompanyListItem, object>? KeyOf => c => c.Id;

    protected override Task<IReadOnlyList<CompanyListItem>> LoadAsync() =>
        _ws.Services.Companies.ListAsync(_showDeleted.IsChecked == true);

    protected override Task AddAsync()
    {
        _ws.Host.Open(new CompanyFormView(_ws, new Company()));
        return Task.CompletedTask;
    }

    protected override async Task EditAsync(CompanyListItem item)
    {
        var key = "company:" + item.Id;
        if (_ws.Host.TryActivate(key)) return;
        var company = await _ws.Services.Companies.GetAsync(item.Id);
        _ws.Host.Open(new CompanyFormView(_ws, company), key);
    }

    protected override async Task ToggleDeleteAsync(CompanyListItem item)
    {
        var q = item.IsMarkedDeleted ? $"Demarcați „{item.Name}”?" : $"Marcați „{item.Name}” pentru ștergere?";
        if (!await Dialogs.ConfirmAsync(OwnerWindow, q)) return;
        await _ws.Services.Companies.SetMarkedDeletedAsync(item.Id, !item.IsMarkedDeleted);
        _ws.NotifyCompaniesChanged();
    }

    private Task SelectCurrentAsync()
    {
        if (Selected is { } s)
        {
            if (s.IsMarkedDeleted) return Dialogs.ErrorAsync(OwnerWindow, "Firma este marcată pentru ștergere.");
            _ws.Services.Session.SelectCompany(s.Id, s.Name);
        }
        return Task.CompletedTask;
    }

    private sealed class MarkConverter : Avalonia.Data.Converters.IValueConverter
    {
        public static readonly MarkConverter Instance = new();
        public object? Convert(object? v, Type t, object? p, System.Globalization.CultureInfo c) => v is true ? "✖" : "";
        public object? ConvertBack(object? v, Type t, object? p, System.Globalization.CultureInfo c) => throw new NotSupportedException();
    }
}

/// <summary>Formularul firmei: rechizite + responsabili (setări periodice).</summary>
public sealed class CompanyFormView : MdiView
{
    private static readonly string[] LegalForms = ["", "SRL", "SA", "ÎI", "II", "GȚ", "ÎS", "SNC", "SC", "Cooperativă", "Birou notarial", "Birou avocat", "AO", "Altă formă"];

    private readonly Workspace _ws;
    private Company _company;
    private string _savedSnapshot = "";

    private readonly TextBox _name = FormBuilder.Text(200);
    private readonly TextBox _fullName = FormBuilder.Text(400);
    private readonly ComboBox _legalForm = new() { ItemsSource = LegalForms, MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _fiscalCode = FormBuilder.Text(13, "13 cifre");
    private readonly TextBox _vatCode = FormBuilder.Text(13);
    private readonly CheckBox _isVatPayer = new() { Content = "Plătitor de TVA" };
    private readonly TextBox _legalAddress = FormBuilder.Text(400);
    private readonly TextBox _postalAddress = FormBuilder.Text(400);
    private readonly TextBox _phone = FormBuilder.Text(100);
    private readonly TextBox _email = FormBuilder.Text(200);
    private readonly TextBox _inspectorate = FormBuilder.Text(200);
    private readonly TextBox _currency = FormBuilder.Text(3);
    private readonly TextBox _country = FormBuilder.Text(2, "MD");
    private readonly TextBox _locality = FormBuilder.Text(200);
    private readonly TextBox _cuatm = FormBuilder.Text(4, "4 cifre");
    private readonly TextBox _caem = FormBuilder.Text(20);
    private readonly TextBox _cnas = FormBuilder.Text(20);
    private readonly TextBox _itPark = FormBuilder.Text(20);
    private readonly CalendarDatePicker _regDate = new() { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", Width = 150, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _active = new() { Content = "Firmă activă" };
    private readonly ComboBox _regime = new() { Width = 420, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = Company.TaxRegimes.Select(r => r.Name).ToList() };

    private readonly TextBox _director = FormBuilder.Text(200);
    private readonly TextBox _chiefAccountant = FormBuilder.Text(200);
    private readonly TextBox _cashier = FormBuilder.Text(200);
    private readonly CalendarDatePicker _validFrom = new() { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", Width = 130, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _respNote = new() { Foreground = Avalonia.Media.Brushes.DimGray, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private string?[] _respLoaded = [null, null, null];

    private readonly TextBlock _error = new() { Classes = { "error" }, Margin = new Thickness(6, 0) };

    public CompanyFormView(Workspace ws, Company company)
    {
        _ws = ws;
        _company = company;
        var canEdit = ws.Services.Session.Can(Permissions.EditCompanies);

        var main = new FormBuilder()
            .Row("Denumire:", _name)
            .Row("Denumire completă:", _fullName)
            .Row("Forma juridică:", _legalForm)
            .Row("Cod fiscal (IDNO):", _fiscalCode)
            .Row("Cod TVA:", _vatCode)
            .Row("", _isVatPayer)
            .Row("Adresa juridică:", _legalAddress)
            .Row("Adresa fizică (poștală):", _postalAddress)
            .Row("Țara (cod ISO):", _country)
            .Row("Localitatea:", _locality)
            .Row("Telefon:", _phone)
            .Row("E-mail:", _email)
            .Row("Data înregistrării:", _regDate)
            .Row("Moneda funcțională:", _currency)
            .Row("", _active)
            .Build();

        var fiscal = new FormBuilder()
            .Row("Regimul fiscal:", _regime)
            .Row("Inspectoratul fiscal (SFS):", _inspectorate)
            .Row("Codul localității (CUATM):", _cuatm)
            .Row("Genul principal de activitate (CAEM):", _caem)
            .Row("Codul CNAS:", _cnas)
            .Row("Codul rezidentului parcului IT:", _itPark)
            .Row("", new TextBlock { Foreground = Avalonia.Media.Brushes.DimGray, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 460,
                Text = "Codurile CUATM, CAEM și CNAS apar în antetul declarațiilor (IPC21, VEN12). Regimul fiscal decide ce declarații sunt obligatorii " +
                       "(ex. ISAPTI17 doar pentru rezidenții parcurilor IT). Conturile bancare ale firmei: Nomenclatoare → Conturi bancare ale firmei." })
            .Build();

        var resp = new FormBuilder()
            .Row("Valabil de la:", _validFrom)
            .Row("Conducător:", _director)
            .Row("Contabil-șef:", _chiefAccountant)
            .Row("Casier:", _cashier)
            .Row("", _respNote)
            .Build();
        _respNote.Text = "Responsabilii sunt valori periodice: modificarea se înregistrează de la data indicată, valorile anterioare rămân în istoric.";

        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "Rechizite", Content = new ScrollViewer { Content = main } },
                new TabItem { Header = "Date fiscale", Content = new ScrollViewer { Content = fiscal } },
                new TabItem { Header = "Responsabili", Content = new ScrollViewer { Content = resp } },
            },
        };

        var ok = new Button { Content = "OK", IsDefault = true, IsEnabled = canEdit };
        var save = new Button { Content = "Salvează", IsEnabled = canEdit };
        var close = new Button { Content = "Închide" };
        ok.Click += async (_, _) => { if (await SaveAsync()) Close(); };
        save.Click += async (_, _) => await SaveAsync();
        close.Click += (_, _) => Close();

        var dock = new DockPanel();
        var bottom = new StackPanel { Children = { _error, FormBuilder.Buttons(ok, save, close) } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(tabs);
        Content = dock;

        Fill();
        foreach (var tb in new[] { _name, _fullName, _fiscalCode, _vatCode, _legalAddress, _postalAddress, _phone, _email, _inspectorate, _currency, _director, _chiefAccountant, _cashier,
                     _country, _locality, _cuatm, _caem, _cnas, _itPark })
            tb.IsReadOnly = !canEdit;
        _isVatPayer.IsEnabled = canEdit;
        _legalForm.IsEnabled = canEdit;
        _validFrom.SelectedDateChanged += async (_, _) => await LoadResponsiblesAsync();
        _savedSnapshot = Snapshot();
    }

    /// <summary>Starea câmpurilor; formularul e „modificat” dacă diferă de starea de la ultima încărcare/salvare.</summary>
    private string Snapshot() => string.Join("\u0001", new[]
    {
        _name.Text, _fullName.Text, _legalForm.SelectedItem as string, _fiscalCode.Text, _vatCode.Text, _isVatPayer.IsChecked.ToString(),
        _legalAddress.Text, _postalAddress.Text, _phone.Text, _email.Text, _inspectorate.Text, _currency.Text,
        _director.Text, _chiefAccountant.Text, _cashier.Text,
        _country.Text, _locality.Text, _cuatm.Text, _caem.Text, _cnas.Text, _itPark.Text, _regDate.SelectedDate?.ToString("yyyy-MM-dd"), _active.IsChecked.ToString(), _regime.SelectedIndex.ToString(),
    }.Select(Norm));

    private bool IsDirty => Snapshot() != _savedSnapshot;

    public override Size DefaultSize => new(680, 560);

    private void UpdateTitle() => Title = _company.IsNew ? "Firmă: (nouă)" : $"Firmă: {_company.Name}";

    private void Fill()
    {
        _name.Text = _company.Name;
        _fullName.Text = _company.FullName;
        _legalForm.SelectedItem = LegalForms.Contains(_company.LegalForm ?? "") ? _company.LegalForm ?? "" : "Altă formă";
        _fiscalCode.Text = _company.FiscalCode;
        _vatCode.Text = _company.VatCode;
        _isVatPayer.IsChecked = _company.IsVatPayer;
        _legalAddress.Text = _company.LegalAddress;
        _postalAddress.Text = _company.PostalAddress;
        _phone.Text = _company.Phone;
        _email.Text = _company.Email;
        _inspectorate.Text = _company.TaxInspectorate;
        _currency.Text = _company.FunctionalCurrency;
        _country.Text = _company.Country;
        _locality.Text = _company.Locality;
        _cuatm.Text = _company.Cuatm;
        _caem.Text = _company.Caem;
        _cnas.Text = _company.CnasCode;
        _itPark.Text = _company.ItParkCode;
        _regDate.SelectedDate = _company.RegistrationDate?.ToDateTime(TimeOnly.MinValue);
        _active.IsChecked = _company.IsActive;
        _regime.SelectedIndex = Math.Max(0, Array.FindIndex(Company.TaxRegimes, r => r.Code == _company.TaxRegime));
        _validFrom.SelectedDate = _ws.Services.Session.WorkingDate.ToDateTime(TimeOnly.MinValue);
        UpdateTitle();
    }

    public override void OnOpened() => _ = LoadResponsiblesAsync();

    private async Task LoadResponsiblesAsync()
    {
        if (_company.IsNew) { _director.IsEnabled = _chiefAccountant.IsEnabled = _cashier.IsEnabled = true; return; }
        try
        {
            var at = ValidFrom;
            var s = _ws.Services.Settings;
            _respLoaded =
            [
                await s.GetAsync(_company.Id, CompanySettingKeys.Director, at),
                await s.GetAsync(_company.Id, CompanySettingKeys.ChiefAccountant, at),
                await s.GetAsync(_company.Id, CompanySettingKeys.Cashier, at),
            ];
            var wasClean = !IsDirty;
            _director.Text = _respLoaded[0];
            _chiefAccountant.Text = _respLoaded[1];
            _cashier.Text = _respLoaded[2];
            if (wasClean) _savedSnapshot = Snapshot();
        }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); }
    }

    private DateOnly ValidFrom => _validFrom.SelectedDate is { } d ? DateOnly.FromDateTime(d) : _ws.Services.Session.WorkingDate;

    private async Task<bool> SaveAsync()
    {
        _error.Text = "";
        var c = _company.Clone();
        c.Name = _name.Text ?? "";
        c.FullName = _fullName.Text;
        c.LegalForm = _legalForm.SelectedItem as string;
        c.FiscalCode = _fiscalCode.Text;
        c.VatCode = _vatCode.Text;
        c.IsVatPayer = _isVatPayer.IsChecked == true;
        c.LegalAddress = _legalAddress.Text;
        c.PostalAddress = _postalAddress.Text;
        c.Phone = _phone.Text;
        c.Email = _email.Text;
        c.TaxInspectorate = _inspectorate.Text;
        c.FunctionalCurrency = _currency.Text ?? "";
        c.Country = _country.Text ?? "MD";
        c.Locality = _locality.Text;
        c.Cuatm = _cuatm.Text;
        c.Caem = _caem.Text;
        c.CnasCode = _cnas.Text;
        c.ItParkCode = _itPark.Text;
        c.RegistrationDate = _regDate.SelectedDate is { } rd ? DateOnly.FromDateTime(rd) : null;
        c.IsActive = _active.IsChecked == true;
        c.TaxRegime = Company.TaxRegimes[Math.Max(0, _regime.SelectedIndex)].Code;
        try
        {
            var key = _company.IsNew ? null : "company:" + _company.Id;
            _company = await _ws.Services.Companies.SaveAsync(c);
            var at = ValidFrom;
            var s = _ws.Services.Settings;
            string?[] now = [_director.Text, _chiefAccountant.Text, _cashier.Text];
            string[] keys = [CompanySettingKeys.Director, CompanySettingKeys.ChiefAccountant, CompanySettingKeys.Cashier];
            for (var i = 0; i < keys.Length; i++)
                if (Norm(now[i]) != Norm(_respLoaded[i]))
                    await s.SetAsync(_company.Id, keys[i], at, now[i]);
            _respLoaded = now;
            Fill();
            _savedSnapshot = Snapshot();
            if (_ws.Services.Session.CompanyId == _company.Id) _ws.Services.Session.SelectCompany(_company.Id, _company.Name);
            _ws.NotifyCompaniesChanged();
            return true;
        }
        catch (ValidationException ex) { _error.Text = string.Join("\n", ex.Errors); return false; }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); return false; }
    }

    private static string? Norm(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public override async Task<bool> CanCloseAsync()
    {
        if (!IsDirty) return true;
        return await Dialogs.YesNoCancelAsync(OwnerWindow, "Datele au fost modificate. Salvați modificările?") switch
        {
            DialogResult.Yes => await SaveAsync(),
            DialogResult.No => true,
            _ => false,
        };
    }
}
