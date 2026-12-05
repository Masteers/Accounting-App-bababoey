using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using CE.Application;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Security;

namespace CE.Desktop.Views;

public sealed class UserListView : ListViewBase<UserListView.Row>
{
    public sealed record Row(Guid Id, string Login, string FullName, bool IsActive, string Roles);

    private readonly Workspace _ws;

    public UserListView(Workspace ws)
    {
        _ws = ws;
        Title = "Utilizatori";
        Toolbar.Children.Add(FormBuilder.ToolButton("➕ Adaugă", "Adaugă (Ins)", () => _ = RunAsync(AddAsync)));
        Toolbar.Children.Add(FormBuilder.ToolButton("✎ Modifică", "Modifică (F2, Enter)", () => _ = RunAsync(async () => { if (Selected is { } s) await EditAsync(s); })));
        Toolbar.Children.Add(FormBuilder.ToolButton("⟳ Actualizează", "Reîmprospătează lista (F5)", () => _ = RunAsync(ReloadAsync)));
        Grid.Columns.Add(new DataGridTextColumn { Header = "Login", Binding = new Binding(nameof(Row.Login)), Width = new DataGridLength(120) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Nume complet", Binding = new Binding(nameof(Row.FullName)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 150 });
        Grid.Columns.Add(new DataGridCheckBoxColumn { Header = "Activ", Binding = new Binding(nameof(Row.IsActive)), Width = new DataGridLength(60) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Roluri", Binding = new Binding(nameof(Row.Roles)), Width = new DataGridLength(220) });
        ws.UsersChanged += async (_, _) => await RunAsync(ReloadAsync);
    }

    public override Size DefaultSize => new(700, 380);
    protected override bool CanEdit => true;
    protected override Func<Row, object>? KeyOf => r => r.Id;

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        var users = await _ws.Services.Users.ListAsync();
        return users.Select(u => new Row(u.Id, u.Login, u.FullName, u.IsActive,
            string.Join(", ", u.Roles.Select(r => Permissions.Roles.All.FirstOrDefault(x => x.Code == r).Name ?? r)))).ToList();
    }

    protected override async Task AddAsync()
    {
        var companies = await _ws.Services.Companies.ListAsync(false);
        _ws.Host.Open(new UserFormView(_ws, new AppUser(), companies));
    }

    protected override async Task EditAsync(Row item)
    {
        var key = "user:" + item.Id;
        if (_ws.Host.TryActivate(key)) return;
        var user = await _ws.Services.Users.GetAsync(item.Id);
        var companies = await _ws.Services.Companies.ListAsync(false);
        _ws.Host.Open(new UserFormView(_ws, user, companies), key);
    }
}

public sealed class UserFormView : MdiView
{
    private readonly Workspace _ws;
    private AppUser _user;
    private readonly TextBox _login = FormBuilder.Text(64);
    private readonly TextBox _fullName = FormBuilder.Text(200);
    private readonly CheckBox _active = new() { Content = "Activ (se poate autentifica)" };
    private readonly Dictionary<string, CheckBox> _roles = [];
    private readonly Dictionary<Guid, CheckBox> _companies = [];
    private readonly TextBox _password = new() { PasswordChar = '•' };
    private readonly TextBox _confirm = new() { PasswordChar = '•' };
    private readonly TextBlock _error = new() { Classes = { "error" }, Margin = new Thickness(6, 0) };

    public UserFormView(Workspace ws, AppUser user, IReadOnlyList<CompanyListItem> companies)
    {
        _ws = ws;
        _user = user;

        var roles = new WrapPanel();
        foreach (var (code, name) in Permissions.Roles.All)
        {
            var cb = new CheckBox { Content = name, Margin = new Thickness(0, 0, 12, 0) };
            cb.IsCheckedChanged += (_, _) => UpdateCompanyAccess();
            _roles[code] = cb; roles.Children.Add(cb);
        }
        var companyPanel = new StackPanel();
        foreach (var c in companies)
        {
            var cb = new CheckBox { Content = c.Name };
            _companies[c.Id] = cb; companyPanel.Children.Add(cb);
        }
        var companyBox = new Border
        {
            BorderBrush = Avalonia.Media.Brushes.Silver, BorderThickness = new Thickness(1), Height = 120,
            Child = new ScrollViewer { Content = companyPanel, Padding = new Thickness(4) },
        };

        var form = new FormBuilder()
            .Row("Login:", _login)
            .Row("Nume complet:", _fullName)
            .Row("", _active)
            .Row("Roluri:", roles)
            .Row("Acces la firme:", companyBox)
            .Section(user.IsNew ? "Parola" : "Schimbare parolă (lăsați gol pentru a o păstra)")
            .Row("Parola:", _password)
            .Row("Confirmare:", _confirm)
            .Build();

        var ok = new Button { Content = "OK", IsDefault = true };
        var close = new Button { Content = "Închide" };
        ok.Click += async (_, _) => { if (await SaveAsync()) Close(); };
        close.Click += (_, _) => Close();
        var dock = new DockPanel();
        var bottom = new StackPanel { Children = { _error, FormBuilder.Buttons(ok, close) } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(bottom);
        dock.Children.Add(new ScrollViewer { Content = form });
        Content = dock;
        Fill();
    }

    public override Size DefaultSize => new(560, 500);

    private void Fill()
    {
        Title = _user.IsNew ? "Utilizator: (nou)" : $"Utilizator: {_user.Login}";
        _login.Text = _user.Login;
        _fullName.Text = _user.FullName;
        _active.IsChecked = _user.IsActive;
        foreach (var (code, cb) in _roles) cb.IsChecked = _user.Roles.Contains(code);
        foreach (var (id, cb) in _companies) cb.IsChecked = _user.CompanyIds.Contains(id);
        UpdateCompanyAccess();
    }

    private void UpdateCompanyAccess()
    {
        var admin = _roles[Permissions.Roles.Admin].IsChecked == true;
        foreach (var cb in _companies.Values) cb.IsEnabled = !admin;
    }

    private async Task<bool> SaveAsync()
    {
        _error.Text = "";
        if ((_password.Text ?? "") != (_confirm.Text ?? "")) { _error.Text = "Parola și confirmarea nu coincid."; return false; }
        var u = new AppUser
        {
            Id = _user.Id, RowVersion = _user.RowVersion,
            Login = _login.Text ?? "", FullName = _fullName.Text ?? "", IsActive = _active.IsChecked == true,
            Roles = _roles.Where(r => r.Value.IsChecked == true).Select(r => r.Key).ToList(),
            CompanyIds = _companies.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList(),
        };
        try
        {
            _user = await _ws.Services.Users.SaveAsync(u, string.IsNullOrEmpty(_password.Text) ? null : _password.Text);
            _password.Text = _confirm.Text = "";
            Fill();
            _ws.NotifyUsersChanged();
            return true;
        }
        catch (ValidationException ex) { _error.Text = string.Join("\n", ex.Errors); return false; }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(OwnerWindow, ex); return false; }
    }
}
