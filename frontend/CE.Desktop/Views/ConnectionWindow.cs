using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Desktop.Services;
using CE.Desktop.Ui;
using Npgsql;

namespace CE.Desktop.Views;

/// <summary>Setările conexiunii la PostgreSQL; testare și (opțional) crearea bazei de date.</summary>
public sealed class ConnectionWindow : Window
{
    private readonly TextBox _host = new() { Text = "localhost" };
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 5432, FormatString = "0", Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _database = new() { Text = "contabilitate" };
    private readonly TextBox _user = new() { Text = "postgres" };
    private readonly TextBox _password = new() { PasswordChar = '•' };
    private readonly CheckBox _create = new() { Content = "Creează baza de date dacă nu există", IsChecked = true };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };

    public string? ConnectionString { get; private set; }

    public ConnectionWindow(string? current, string? problem)
    {
        Title = "Conexiune la baza de date";
        Width = 520; SizeToContent = SizeToContent.Height; CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (current is not null)
        {
            try
            {
                var b = new NpgsqlConnectionStringBuilder(current);
                _host.Text = b.Host; _port.Value = b.Port; _database.Text = b.Database; _user.Text = b.Username; _password.Text = b.Password;
            }
            catch (ArgumentException) { /* șir invalid: rămân valorile implicite */ }
        }
        var intro = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray,
            Text = "Programul lucrează cu un server PostgreSQL (versiunea 14 sau mai nouă), local sau în rețea. " +
                   "Indicați datele de conectare; tabelele se creează automat la prima pornire.",
        };
        var form = new FormBuilder()
            .Row("", intro)
            .Row("Server:", _host).Row("Port:", _port).Row("Baza de date:", _database)
            .Row("Utilizator:", _user).Row("Parola:", _password).Row("", _create)
            .Build();
        _status.Text = problem ?? "";
        _status.Foreground = problem is null ? Brushes.DarkGreen : Brushes.Firebrick;

        var test = new Button { Content = "Testează" };
        var ok = new Button { Content = "Salvează", IsDefault = true };
        var cancel = new Button { Content = "Anulare", IsCancel = true };
        test.Click += async (_, _) => await TestAsync(save: false);
        ok.Click += async (_, _) => await TestAsync(save: true);
        cancel.Click += (_, _) => Close();
        var panel = new StackPanel { Margin = new Thickness(8), Children = { form, new Border { Padding = new Thickness(10, 4), Child = _status } } };
        if (LocalDatabase.Available)
        {
            // pachetul cu serverul PostgreSQL inclus: baza se creează și pornește automat pe acest calculator (D-082)
            var local = new Button { Content = "Folosește baza locală inclusă" };
            ToolTip.SetTip(local, "Creează o bază de date pe acest calculator, cu serverul PostgreSQL din dosarul „pgsql” al programului.");
            local.Click += async (_, _) =>
            {
                local.IsEnabled = false;
                try
                {
                    Show("Se creează baza de date locală…", true);
                    var cs = await LocalDatabase.SetupAsync(t => Show(t, true));
                    AppConfig.SaveUserConnection(cs, localServer: true);
                    ConnectionString = cs;
                    Close();
                }
                catch (Exception e) { Show("Baza locală nu a putut fi creată: " + e.Message, false); }
                finally { local.IsEnabled = true; }
            };
            panel.Children.Add(new Border { Padding = new Thickness(10, 0, 10, 6), Child = local });
        }
        panel.Children.Add(FormBuilder.Buttons(test, ok, cancel));
        Content = panel;
    }

    private string Build(string database) => new NpgsqlConnectionStringBuilder
    {
        Host = _host.Text?.Trim(), Port = (int)(_port.Value ?? 5432), Database = database,
        Username = _user.Text?.Trim(), Password = _password.Text, Timeout = 8,
    }.ConnectionString;

    private async Task TestAsync(bool save)
    {
        var db = _database.Text?.Trim() ?? "";
        if (!Regex.IsMatch(db, "^[A-Za-z_][A-Za-z0-9_]{0,62}$"))
        {
            Show("Numele bazei de date: litere latine, cifre și „_”, începând cu o literă.", false);
            return;
        }
        Show("Se conectează…", true);
        try
        {
            if (_create.IsChecked == true) await EnsureDatabaseAsync(db);
            await using (var c = new NpgsqlConnection(Build(db)))
            {
                await c.OpenAsync();
                await using var cmd = new NpgsqlCommand("show server_version", c);
                Show($"Conexiune reușită. PostgreSQL {await cmd.ExecuteScalarAsync()}.", true);
            }
            if (!save) return;
            ConnectionString = Build(db);
            AppConfig.SaveUserConnection(ConnectionString);
            Close();
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException)
        {
            Show("Conectarea a eșuat: " + e.Message, false);
        }
    }

    private async Task EnsureDatabaseAsync(string db)
    {
        await using var c = new NpgsqlConnection(Build("postgres"));
        await c.OpenAsync();
        await using var check = new NpgsqlCommand("select 1 from pg_database where datname = @n", c);
        check.Parameters.AddWithValue("n", db);
        if (await check.ExecuteScalarAsync() is not null) return;
        await using var create = new NpgsqlCommand($"create database \"{db}\" encoding 'UTF8' template template0", c);   // numele e validat mai sus
        await create.ExecuteNonQueryAsync();
    }

    private void Show(string text, bool ok)
    {
        _status.Text = text;
        _status.Foreground = ok ? Brushes.DarkGreen : Brushes.Firebrick;
    }
}
