using System.Text.Json;
using System.Text.Json.Nodes;

namespace CE.Desktop.Services;

/// <summary>
/// Șirul de conexiune: variabila de mediu CE_CONNECTION, apoi appsettings.json lângă executabil,
/// apoi config/appsettings.Development.json căutat în folderele părinte (dezvoltare, creat de scripts/dev-db.sh).
/// </summary>
public static class AppConfig
{
    public static (string? ConnectionString, string Source) Load()
    {
        var env = Environment.GetEnvironmentVariable("CE_CONNECTION");
        if (!string.IsNullOrWhiteSpace(env)) return (env, "variabila CE_CONNECTION");

        var local = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (Read(local) is { } cs1) return (cs1, local);

        if (Read(UserConfigPath) is { } cs3) return (cs3, UserConfigPath);

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var dev = Path.Combine(dir.FullName, "config", "appsettings.Development.json");
            if (Read(dev) is { } cs2) return (cs2, dev);
        }
        return (null, "");
    }

    /// <summary>Configurarea salvată de fereastra „Conexiune la baza de date” (profilul utilizatorului, mereu inscriptibil).</summary>
    public static string UserConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Contabilitate_Enterprise", "appsettings.json");

    /// <summary>true dacă setările salvate indică baza locală inclusă (serverul se pornește de program, D-082).</summary>
    public static bool IsLocal(string source)
    {
        try { return File.Exists(source) && JsonNode.Parse(File.ReadAllText(source))?["LocalServer"]?.GetValue<bool>() == true; }
        catch { return false; }
    }

    public static void SaveUserConnection(string connectionString, bool localServer = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UserConfigPath)!);
        var json = new JsonObject { ["ConnectionStrings"] = new JsonObject { ["Main"] = connectionString } };
        if (localServer) json["LocalServer"] = true;
        File.WriteAllText(UserConfigPath, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(UserConfigPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);   // conține parola
    }

    private static string? Read(string path)
    {
        if (!File.Exists(path)) return null;
        var node = JsonNode.Parse(File.ReadAllText(path));
        return node?["ConnectionStrings"]?["Main"]?.GetValue<string>();
    }
}

/// <summary>Preferințe locale ale clientului (ultimul login, ultima firmă), în ~/.config/Contabilitate_Enterprise.</summary>
public sealed class ClientState
{
    public string? LastLogin { get; set; }
    public Guid? LastCompanyId { get; set; }

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Contabilitate_Enterprise", "client.json");

    public static ClientState Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<ClientState>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* preferințele locale nu sunt critice */ }
    }
}
