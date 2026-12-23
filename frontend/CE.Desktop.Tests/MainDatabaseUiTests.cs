using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CE.Desktop.Services;
using CE.Desktop.Views;
using Dapper;

namespace CE.Desktop.Tests;

/// <summary>
/// Verificarea în interfață a bazei principale după importul 1C 2019 (D-094) — DOAR CITIRE, numai dacă CE_MAIN_DB indică șirul de conexiune:
/// lista firmelor și jurnalul general al fiecărei firme (luna ultimului document) se deschid în fereastra principală.
/// Capturile conțin date reale: se scriu în CE_1C2019_REPORT (confidențial), nu în docs/screenshots.
/// </summary>
public class MainDatabaseUiTests
{
    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 30000)
    {
        var start = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - start > timeoutMs) throw new TimeoutException("Condiția UI nu a fost îndeplinită.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(30);
        }
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Every_imported_company_opens_in_the_main_window()
    {
        if (Environment.GetEnvironmentVariable("CE_MAIN_DB") is not { Length: > 0 } cs) return;
        var shots = Environment.GetEnvironmentVariable("CE_1C2019_REPORT");
        await using var services = new AppServices(cs, new ClientState());
        services.Session.SignIn((await services.Users.FindActiveForCliAsync("admin"))!);
        var companies = (await services.Companies.ListAsync(false)).OrderBy(c => c.Name).ToList();
        Assert.True(companies.Count >= 19);
        services.Session.SelectCompany(companies[0].Id, companies[0].Name);
        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        main.OpenCompanies();
        await WaitUntil(() => main.GetVisualDescendants().OfType<DataGrid>().Any(g => g.ItemsSource is System.Collections.IEnumerable e && e.Cast<object>().Count() >= 19));
        if (shots is { Length: > 0 }) main.CaptureRenderedFrame()?.Save(Path.Combine(shots, "ui_lista_firmelor.png"));
        Assert.True(await main.Host.CloseAllAsync());

        var lines = new List<string>();
        foreach (var co in companies)
        {
            services.Session.SelectCompany(co.Id, co.Name);
            await using var c = new Npgsql.NpgsqlConnection(cs);
            var last = await c.ExecuteScalarAsync<DateOnly>("select max(doc_date) from doc.document where company_id=@id and doc_date <= current_date", new { id = co.Id });
            services.Session.SetWorkingDate(last);
            var journal = new DocumentJournalView(main.Workspace);
            main.Host.Open(journal);
            await WaitUntil(() => journal.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<DocumentJournalView.Row> r && r.Any());
            var rows = ((IEnumerable<DocumentJournalView.Row>)journal.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
            var ids = rows.Select(r => r.Item.Id).ToArray();
            Assert.Equal(ids.Length, await c.ExecuteScalarAsync<long>("select count(*) from doc.document where id = any(@ids) and company_id=@id", new { ids, id = co.Id }));   // doar documentele firmei curente
            lines.Add($"{co.Name}: jurnalul general {last:MM.yyyy} — {rows.Count} documente afișate");
            if (shots is { Length: > 0 } && co.Name.StartsWith("Gristefauto")) main.CaptureRenderedFrame()?.Save(Path.Combine(shots, "ui_jurnal_gristefauto.png"));
            Assert.True(await main.Host.CloseAllAsync());
        }
        Console.WriteLine(string.Join("\n", lines));
        if (shots is { Length: > 0 }) await File.WriteAllTextAsync(Path.Combine(shots, "verificare_interfata.md"), string.Join("\n", lines.Select(l => "- " + l)) + "\n");
        main.Close();
    }
}
