using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Desktop.Services;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Security;

namespace CE.Desktop.Views;

/// <summary>Autentificare; la prima pornire (fără utilizatori) creează administratorul inițial.</summary>
public sealed class LoginWindow : Window
{
    private readonly AppServices _services;
    private readonly bool _firstRun;
    private readonly TextBox _login = new();
    private readonly TextBox _fullName = new();
    private readonly TextBox _password = new() { PasswordChar = '•' };
    private readonly TextBox _confirm = new() { PasswordChar = '•' };
    private readonly TextBlock _error = new() { Classes = { "error" } };
    private int _failures;

    public AppUser? User { get; private set; }

    public LoginWindow(AppServices services, bool firstRun)
    {
        _services = services;
        _firstRun = firstRun;
        Title = firstRun ? "Contabilitate Enterprise — primul administrator" : "Contabilitate Enterprise — autentificare";
        Width = 420; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var form = new FormBuilder();
        if (firstRun)
        {
            form.Row("", new TextBlock
            {
                Text = "Baza de date nu conține utilizatori. Creați contul de administrator.",
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray,
            });
            form.Row("Login:", _login).Row("Nume complet:", _fullName).Row("Parola:", _password).Row("Confirmare:", _confirm);
            _login.Text = "admin";
        }
        else
        {
            form.Row("Utilizator:", _login).Row("Parola:", _password);
            _login.Text = services.State.LastLogin;
        }

        var ok = new Button { Content = firstRun ? "Creează" : "Intrare", IsDefault = true };
        var cancel = new Button { Content = "Anulare", IsCancel = true };
        ok.Click += async (_, _) => await SubmitAsync();
        cancel.Click += (_, _) => Close();

        var header = new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#0A246A"), 0), new GradientStop(Color.Parse("#3A6EA5"), 1) },
            },
            Padding = new Thickness(14, 10),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "Contabilitate Enterprise", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeight.Bold },
                    new TextBlock { Text = $"Baza: {services.DatabaseLabel}", Foreground = Brushes.WhiteSmoke, FontSize = 11 },
                },
            },
        };
        Content = new StackPanel
        {
            Children =
            {
                header,
                new Border { Padding = new Thickness(10, 8), Child = form.Build() },
                new Border { Padding = new Thickness(16, 0), Child = _error },
                FormBuilder.Buttons(ok, cancel),
            },
        };
        Opened += (_, _) => (firstRun || string.IsNullOrEmpty(_login.Text) ? _login : _password).Focus();
    }

    private async Task SubmitAsync()
    {
        _error.Text = "";
        try
        {
            if (_firstRun)
            {
                var errors = PasswordHasher.ValidateNew(_password.Text ?? "", _confirm.Text ?? "");
                if (errors.Count > 0) { _error.Text = string.Join("\n", errors); return; }
                await _services.Users.CreateInitialAdministratorAsync(_login.Text ?? "", _fullName.Text ?? "", _password.Text ?? "");
            }
            var user = await _services.Users.AuthenticateAsync(_login.Text ?? "", _password.Text ?? "");
            if (user is null)
            {
                _failures++;
                _error.Text = "Utilizator sau parolă incorectă, ori cont dezactivat.";
                _password.Text = "";
                _password.Focus();
                if (_failures >= 3) await Task.Delay(1000 * _failures);  // frânează încercările repetate
                return;
            }
            User = user;
            _services.State.LastLogin = user.Login;
            _services.State.Save();
            Close();
        }
        catch (ValidationException ex) { _error.Text = string.Join("\n", ex.Errors); }
        catch (Exception ex) { await Dialogs.ShowExceptionAsync(this, ex); }
    }
}
