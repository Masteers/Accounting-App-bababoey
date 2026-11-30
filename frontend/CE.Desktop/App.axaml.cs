using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CE.Desktop.Services;
using CE.Desktop.Ui;
using CE.Desktop.Views;

namespace CE.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Dispatcher.UIThread.Post(async () => await StartAsync(desktop));
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Pornire: configurare → migrări → (primul administrator) → autentificare → fereastra principală.</summary>
    private static async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var (cs, source) = AppConfig.Load();
        string? problem = null;
        AppServices? services = null;
        while (true)
        {
            if (cs is null || problem is not null)
            {
                var cw = new ConnectionWindow(cs, problem);
                await Dialogs.ShowStandaloneAsync(cw);
                if (cw.ConnectionString is null) { desktop.Shutdown(); return; }
                cs = cw.ConnectionString;
                source = AppConfig.UserConfigPath;
            }
            services = new AppServices(cs);
            try
            {
                await services.MigrateAsync();
                break;
            }
            catch (Exception ex)
            {
                // orice eroare la conectare/migrare: jurnal + fereastra de conexiune, niciodată închidere bruscă
                Program.LogCrash(ex);
                await services.DisposeAsync();
                problem = $"Nu se poate conecta la baza de date ({source}): {ex.Message}";
            }
        }

        try
        {
            var firstRun = !await services.Users.AnyUsersAsync();
            var login = new LoginWindow(services, firstRun);
            await Dialogs.ShowStandaloneAsync(login);
            if (login.User is null) { desktop.Shutdown(); return; }
            services.Session.SignIn(login.User);

            // firma curentă: ultima folosită, dacă e încă accesibilă; altfel singura disponibilă
            var companies = await services.Companies.ListAsync(false);
            var last = companies.FirstOrDefault(c => c.Id == services.State.LastCompanyId)
                       ?? (companies.Count == 1 ? companies[0] : null);
            if (last is not null) services.Session.SelectCompany(last.Id, last.Name);

            var main = new MainWindow(services);
            desktop.MainWindow = main;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            main.Show();
            if (companies.Count == 0 || last is null) main.OpenCompanies();
        }
        catch (Exception ex)
        {
            Program.LogCrash(ex);
            await Dialogs.ErrorAsync(null, $"Nu se poate porni aplicația.\nConexiune: {source}\n\n{ex.Message}\n\nDetalii: {Program.CrashLogPath}", "Eroare la pornire");
            desktop.Shutdown(1);
        }
    }
}
