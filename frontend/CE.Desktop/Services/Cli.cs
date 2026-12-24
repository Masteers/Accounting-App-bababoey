using CE.Platform.Common;

namespace CE.Desktop.Services;

/// <summary>
/// Mod linie de comandă: ContabilitateEnterprise --import-1c "folder" --as login [--opening yyyy-mm-dd]
/// Rulează cu drepturile utilizatorului indicat (existent și activ). Cine rulează comanda are deja acces direct la baza de date
/// prin configurare, deci nu se cere parola; operațiunea se înregistrează în audit cu marcajul „CLI”.
/// </summary>
public static class Cli
{
    public static int Import1C(string[] args)
    {
        DateOnly? opening = null;
        string? archiveOf = null;
        if (args.Length == 6 && args[4] == "--opening" && DateOnly.TryParseExact(args[5], "yyyy-MM-dd", out var od)) opening = od;
        if (args.Length == 6 && args[4] == "--archive-of" && args[5].Length == 13 && args[5].All(char.IsAsciiDigit)) archiveOf = args[5];
        if (args.Length is not (4 or 6) || args[2] != "--as" || (args.Length == 6 && opening is null && archiveOf is null))
        {
            Console.Error.WriteLine("Utilizare: ContabilitateEnterprise --import-1c \"<folder 1C 7.7>\" --as <login> [--opening aaaa-ll-zz | --archive-of <cod fiscal firmă activă>]");
            return 2;
        }
        var (cs, source) = AppConfig.Load();
        if (cs is null) { Console.Error.WriteLine("Conexiunea la baza de date nu este configurată."); return 2; }
        return Task.Run(async () =>
        {
            if (AppConfig.IsLocal(source)) await LocalDatabase.StartAsync(cs);
            using var stop = new LocalStop();
            await using var s = new AppServices(cs, new ClientState());
            await s.MigrateAsync();
            var user = await s.Users.FindActiveForCliAsync(args[3]);
            if (user is null) { Console.Error.WriteLine($"Utilizatorul „{args[3]}” nu există sau este inactiv."); return 2; }
            s.Session.SignIn(user);
            try
            {
                var p = await s.Import.PreviewAsync(args[1]);
                Console.WriteLine($"Sursa: {p.CompanyName} (cod fiscal {p.FiscalCode}), {p.DocumentsWithEntries} documente, {p.Entries} înregistrări, {p.From:dd.MM.yyyy} – {p.To:dd.MM.yyyy}");
                Console.WriteLine($"Destinația: {source}");
                var r = await s.Import.ImportAsync(args[1], new CE.Application.ImportOptions(opening, archiveOf), new Progress<string>(Console.WriteLine));
                foreach (var w in r.Warnings) Console.WriteLine("  avertisment: " + w);
                foreach (var d in r.Reconciliation.Where(x => !x.Ok))
                    Console.WriteLine($"  DIFERENȚĂ {d.Account}: 1C {d.SourceDt}/{d.SourceCt}, import {d.TargetDt}/{d.TargetCt}");
                Console.WriteLine($"Importat: {r.Documents} documente, {r.Entries} înregistrări, {r.AnalyticItems} obiecte analitice, " +
                                  $"{r.FailedDocuments} eșuate, reconciliere: {(r.Reconciled ? "OK" : "DIFERENȚE")}, durata {r.Duration.TotalSeconds:0} s.");
                return r.Reconciled && r.FailedDocuments == 0 ? 0 : 1;
            }
            catch (DomainException e) { Console.Error.WriteLine(e.Message); return 1; }
        }).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Configurează (creează sau actualizează după codul fiscal) o firmă din fișierul JSON cu date reale
    /// (ex. research/companies/gristefauto_company.json): ContabilitateEnterprise --setup-company "fișier.json" --as &lt;login&gt;.
    /// Câmpurile goale din fișier nu suprascriu valorile existente; lipsurile se afișează ca „necesar”.
    /// </summary>
    public static int SetupCompany(string[] args)
    {
        if (args.Length != 4 || args[2] != "--as")
        {
            Console.Error.WriteLine("Utilizare: ContabilitateEnterprise --setup-company \"<fișier.json>\" --as <login>");
            return 2;
        }
        System.Text.Json.JsonElement root;
        try { root = System.Text.Json.JsonDocument.Parse(File.ReadAllText(args[1])).RootElement; }
        catch (Exception e) { Console.Error.WriteLine($"Fișierul nu poate fi citit: {e.Message}"); return 2; }
        var (cs, source) = AppConfig.Load();
        if (cs is null) { Console.Error.WriteLine("Conexiunea la baza de date nu este configurată."); return 2; }
        return Task.Run(async () =>
        {
            if (AppConfig.IsLocal(source)) await LocalDatabase.StartAsync(cs);
            using var stop = new LocalStop();
            await using var s = new AppServices(cs, new ClientState());
            await s.MigrateAsync();
            var user = await s.Users.FindActiveForCliAsync(args[3]);
            if (user is null) { Console.Error.WriteLine($"Utilizatorul „{args[3]}” nu există sau este inactiv."); return 2; }
            s.Session.SignIn(user);
            try
            {
                var r = await CompanySetup.ApplyAsync(s, root);
                foreach (var line in r) Console.WriteLine(line);
                return 0;
            }
            catch (DomainException e) { Console.Error.WriteLine(e.Message); return 1; }
        }).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Server MCP doar-citire pe stdio: ContabilitateEnterprise --mcp --as &lt;login&gt;.
    /// Drepturile sunt ale utilizatorului indicat; nu există instrumente de scriere (docs/MCP_SECURITY.md).
    /// </summary>
    public static int Mcp(string[] args)
    {
        if (args.Length < 3 || args[1] != "--as")
        {
            Console.Error.WriteLine("Utilizare: ContabilitateEnterprise --mcp --as <login>");
            return 2;
        }
        var (cs, mcpSource) = AppConfig.Load();
        if (cs is null) { Console.Error.WriteLine("Conexiunea la baza de date nu este configurată."); return 2; }
        return Task.Run(async () =>
        {
            if (AppConfig.IsLocal(mcpSource)) await LocalDatabase.StartAsync(cs);
            using var stop = new LocalStop();
            await using var s = new AppServices(cs, new ClientState());
            var user = await s.Users.FindActiveForCliAsync(args[2]);
            if (user is null) { Console.Error.WriteLine($"Utilizatorul „{args[2]}” nu există sau este inactiv."); return 2; }
            s.Session.SignIn(user);
            await new CE.Infrastructure.Mcp.McpServer(s.Db, s.Session).RunAsync(Console.In, Console.Out);
            return 0;
        }).GetAwaiter().GetResult();
    }
}

/// <summary>Oprește la ieșire serverul local, dacă l-a pornit comanda din linia de comandă.</summary>
internal sealed class LocalStop : IDisposable
{
    public void Dispose() => LocalDatabase.Stop();
}
