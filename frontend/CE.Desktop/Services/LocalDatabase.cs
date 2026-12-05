using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Npgsql;

namespace CE.Desktop.Services;

/// <summary>
/// Baza de date locală inclusă în pachet (D-082): serverul PostgreSQL portabil din dosarul „pgsql” de lângă executabil.
/// La prima pornire se creează clusterul în profilul utilizatorului (initdb, parolă generată aleator, doar localhost),
/// apoi programul îl pornește la deschidere și îl oprește la închidere. Nu se instalează niciun serviciu Windows.
/// </summary>
public static class LocalDatabase
{
    public const string DatabaseName = "contabilitate", UserName = "contabil";
    private const int FirstPort = 55432;
    private static bool _startedByUs;

    /// <summary>Folderul cu pg_ctl / initdb: „pgsql/bin” lângă executabil sau variabila CE_PGBIN (dezvoltare / teste).</summary>
    public static string? BinDir
    {
        get
        {
            foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "pgsql", "bin"), Environment.GetEnvironmentVariable("CE_PGBIN") })
                if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, Exe("pg_ctl")))) return dir;
            return null;
        }
    }

    public static bool Available => BinDir is not null;

    /// <summary>Datele bazei locale: %LOCALAPPDATA%\Contabilitate_Enterprise\pgdata (Linux: ~/.local/share/…); CE_PGDATA o poate schimba.</summary>
    public static string DataDir => Environment.GetEnvironmentVariable("CE_PGDATA") is { Length: > 0 } d ? d : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Contabilitate_Enterprise", "pgdata");

    public static string LogPath => Path.Combine(Path.GetDirectoryName(DataDir)!, "pgserver.log");

    private static string Exe(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    /// <summary>Prima configurare: creează clusterul și baza, pornește serverul; întoarce șirul de conexiune (salvat de apelant).</summary>
    public static async Task<string> SetupAsync(Action<string>? progress = null)
    {
        var bin = BinDir ?? throw new InvalidOperationException("Serverul PostgreSQL inclus (dosarul „pgsql”) nu există lângă program.");
        if (File.Exists(Path.Combine(DataDir, "PG_VERSION")))
            return await RecoverAsync(bin, progress);
        Directory.CreateDirectory(Path.GetDirectoryName(DataDir)!);
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant();
        var pwFile = Path.Combine(Path.GetDirectoryName(DataDir)!, "initdb.pw");
        await File.WriteAllTextAsync(pwFile, password);
        try
        {
            progress?.Invoke("Se creează baza de date locală (o singură dată, ~30 de secunde)…");
            await RunAsync(Path.Combine(bin, Exe("initdb")), ["-D", DataDir, "-U", UserName, "-A", "scram-sha-256", "--pwfile", pwFile, "-E", "UTF8", "--no-locale"], 180);
        }
        finally { File.Delete(pwFile); }
        try { return await ConfigureNewClusterAsync(password, progress); }
        catch
        {
            // clusterul tocmai creat nu are încă date: se șterge, ca pornirea următoare să poată relua configurarea
            _startedByUs = true;
            Stop();
            try { Directory.Delete(DataDir, true); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Baza locală există, dar setările (cu parola generată) s-au pierdut — de ex. profil Windows refăcut sau o configurare întreruptă.
    /// Datele nu se ating: serverul pornește o singură dată cu acces „trust” doar pe localhost, i se pune o parolă nouă utilizatorului
    /// „contabil”, se creează baza dacă lipsește, apoi pg_hba.conf se restaurează exact și serverul repornește cu scram-sha-256.
    /// Dosarul de date aparține utilizatorului Windows curent, deci nu se ocolește nicio protecție pe care el nu o deține deja.
    /// </summary>
    private static async Task<string> RecoverAsync(string bin, Action<string>? progress)
    {
        progress?.Invoke("Se refac setările bazei locale existente (datele nu se modifică)…");
        var pgCtl = Path.Combine(bin, Exe("pg_ctl"));
        var port = ConfiguredPort() ?? FreePort();
        try { await RunAsync(pgCtl, ["-D", DataDir, "-m", "fast", "-w", "stop"], 60); } catch { /* nu rula */ }
        var hba = Path.Combine(DataDir, "pg_hba.conf");
        var backup = hba + ".ce-recover";
        File.Copy(hba, backup, overwrite: true);
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant();
        try
        {
            await File.WriteAllTextAsync(hba, $"host all {UserName} 127.0.0.1/32 trust\nhost all {UserName} ::1/128 trust\n");
            await RunAsync(pgCtl, ["-D", DataDir, "-l", LogPath, "-w", "-t", "60", "start"], 90, capture: false);
            var admin = new NpgsqlConnectionStringBuilder { Host = "localhost", Port = port, Database = "postgres", Username = UserName, Timeout = 15 }.ConnectionString;
            await using (var c = new NpgsqlConnection(admin))
            {
                await c.OpenAsync();
                await using (var alter = new NpgsqlCommand($"alter role {UserName} with password '{password}'", c)) await alter.ExecuteNonQueryAsync();
                await using var exists = new NpgsqlCommand("select 1 from pg_database where datname = @n", c);
                exists.Parameters.AddWithValue("n", DatabaseName);
                if (await exists.ExecuteScalarAsync() is null)
                {
                    await using var create = new NpgsqlCommand($"create database {DatabaseName} encoding 'UTF8' template template0", c);
                    await create.ExecuteNonQueryAsync();
                }
            }
        }
        finally
        {
            File.Copy(backup, hba, overwrite: true);
            File.Delete(backup);
            try { await RunAsync(pgCtl, ["-D", DataDir, "-m", "fast", "-w", "stop"], 60); } catch { }
        }
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "localhost", Port = port, Database = DatabaseName, Username = UserName, Password = password, Timeout = 15,
        }.ConnectionString;
        progress?.Invoke("Se pornește serverul local…");
        await StartAsync(cs);
        return cs;
    }

    /// <summary>Portul fixat în postgresql.conf la configurare (ultima linie „port = …”).</summary>
    private static int? ConfiguredPort()
    {
        var conf = Path.Combine(DataDir, "postgresql.conf");
        if (!File.Exists(conf)) return null;
        int? port = null;
        foreach (var line in File.ReadLines(conf))
        {
            var m = System.Text.RegularExpressions.Regex.Match(line, @"^\s*port\s*=\s*(\d+)");
            if (m.Success) port = int.Parse(m.Groups[1].Value);
        }
        return port;
    }

    private static async Task<string> ConfigureNewClusterAsync(string password, Action<string>? progress)
    {
        var port = FreePort();
        // doar conexiuni locale; portul ales la configurare rămâne fix (este în șirul de conexiune)
        await File.AppendAllTextAsync(Path.Combine(DataDir, "postgresql.conf"),
            $"\n# Contabilitate Enterprise — server local (doar TCP pe localhost; fără socket Unix, al cărui dosar implicit poate fi al altui server)\n" +
            $"listen_addresses = 'localhost'\nport = {port}\nunix_socket_directories = ''\n");
        var cs = new NpgsqlConnectionStringBuilder
        {
            Host = "localhost", Port = port, Database = DatabaseName, Username = UserName, Password = password, Timeout = 15,
        }.ConnectionString;
        progress?.Invoke("Se pornește serverul local…");
        await StartAsync(cs);
        await using (var c = new NpgsqlConnection(With(cs, "postgres")))
        {
            await c.OpenAsync();
            await using var create = new NpgsqlCommand($"create database {DatabaseName} encoding 'UTF8' template template0", c);
            await create.ExecuteNonQueryAsync();
        }
        return cs;
    }

    /// <summary>Pornește serverul local dacă nu rulează deja (altă instanță a programului îl poate fi pornit).</summary>
    public static async Task StartAsync(string connectionString)
    {
        var bin = BinDir ?? throw new InvalidOperationException("Serverul PostgreSQL inclus (dosarul „pgsql”) lipsește de lângă program; nu se poate deschide baza locală.");
        if (!File.Exists(Path.Combine(DataDir, "PG_VERSION")))
            throw new InvalidOperationException($"Baza locală nu există în {DataDir}.");
        if (await CanConnectAsync(connectionString)) return;
        try
        {
            await RunAsync(Path.Combine(bin, Exe("pg_ctl")), ["-D", DataDir, "-l", LogPath, "-w", "-t", "60", "start"], 90, capture: false);
        }
        catch (Exception ex) when (OperatingSystem.IsWindows() && !VcRuntimePresent())
        {
            throw new InvalidOperationException(
                "Serverul local nu pornește: lipsește Microsoft Visual C++ Redistributable 2015–2022 (x64). " +
                "Instalați-l de la Microsoft: https://aka.ms/vs/17/release/vc_redist.x64.exe și reporniți programul.\n\n" + ex.Message, ex);
        }
        _startedByUs = true;
    }

    /// <summary>Oprește serverul la închiderea programului, doar dacă l-a pornit această instanță.</summary>
    public static void Stop()
    {
        if (!_startedByUs || BinDir is not { } bin) return;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(bin, Exe("pg_ctl")))
            {
                ArgumentList = { "-D", DataDir, "-m", "fast", "-w", "stop" }, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            });
            p?.WaitForExit(30000);
            _startedByUs = false;
        }
        catch { /* serverul se oprește oricum la repornirea calculatorului */ }
    }

    private static bool VcRuntimePresent() =>
        File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msvcp140.dll"))
        || (BinDir is { } b && File.Exists(Path.Combine(b, "msvcp140.dll")));

    private static string With(string cs, string database) => new NpgsqlConnectionStringBuilder(cs) { Database = database }.ConnectionString;

    private static async Task<bool> CanConnectAsync(string cs)
    {
        try
        {
            await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(With(cs, "postgres")) { Timeout = 3 }.ConnectionString);
            await c.OpenAsync();
            return true;
        }
        catch { return false; }
    }

    private static int FreePort()
    {
        for (var p = FirstPort; p < FirstPort + 100; p++)
        {
            try
            {
                var l = new TcpListener(IPAddress.Loopback, p);
                l.Start();
                l.Stop();
                return p;
            }
            catch (SocketException) { }
        }
        throw new InvalidOperationException($"Nu există un port liber între {FirstPort} și {FirstPort + 99}.");
    }

    /// <param name="capture">false pentru „pg_ctl start”: serverul pornit ar moșteni fluxurile redirecționate și așteptarea lor nu s-ar termina.</param>
    private static async Task RunAsync(string exe, string[] args, int timeoutSeconds, bool capture = true)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = capture, RedirectStandardError = capture };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Nu se poate porni {exe}.");
        var output = new System.Text.StringBuilder();
        if (capture)
        {
            p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new InvalidOperationException($"{Path.GetFileName(exe)} nu a terminat în {timeoutSeconds} s."); }
        if (p.ExitCode != 0)
        {
            string text;
            lock (output) text = output.ToString().Trim();
            if (File.Exists(LogPath))
                try { text += "\n" + string.Join("\n", File.ReadLines(LogPath).TakeLast(8)); } catch { }
            throw new InvalidOperationException($"{Path.GetFileName(exe)} a eșuat (cod {p.ExitCode}): {text}");
        }
    }
}
