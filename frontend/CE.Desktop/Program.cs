using Avalonia;

namespace CE.Desktop;

internal static class Program
{
    /// <summary>Jurnalul erorilor neprevăzute: %APPDATA%\Contabilitate_Enterprise\crash.log (Windows) / ~/.config/... (Linux).</summary>
    public static string CrashLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Contabilitate_Enterprise", "crash.log");

    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { LogCrash(e.Exception); e.SetObserved(); };
        try
        {
            if (args.Length > 0 && args[0] == "--import-1c") return Services.Cli.Import1C(args);
            if (args.Length > 0 && args[0] == "--mcp") return Services.Cli.Mcp(args);
            if (args.Length > 0 && args[0] == "--setup-company") return Services.Cli.SetupCompany(args);
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception e)
        {
            LogCrash(e);
            throw;
        }
    }

    public static void LogCrash(Exception? e)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(CrashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {Environment.OSVersion} .NET {Environment.Version}\n{e}\n\n");
        }
        catch { /* nu putem face mai mult */ }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
