using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Documents;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Verificarea funcțională a bazei principale după importul 1C 2019 (D-094) — DOAR CITIRE: rulează numai dacă CE_MAIN_DB indică șirul de conexiune.
/// Pentru fiecare firmă activă: se deschide prin serviciile aplicației, jurnalul general și cele specializate, balanța de verificare (Dt = Ct, egală cu
/// înregistrările), nomenclatoarele, auditul duplicatelor. Raportul (confidențial) se scrie în CE_1C2019_REPORT.
/// </summary>
public sealed class MainDatabaseVerificationTests
{
    [Fact]
    public async Task Every_company_opens_with_journals_balance_and_catalogs()
    {
        if (Environment.GetEnvironmentVariable("CE_MAIN_DB") is not { Length: > 0 } cs) return;
        await using var db = new Database(cs);
        var s = new AppSession();
        var admin = await new UserService(db, s).FindActiveForCliAsync("admin");
        Assert.NotNull(admin);
        s.SignIn(admin);
        var lines = new List<string>();
        await using var c = await db.OpenAsync();
        var companies = (await new CompanyService(db, s).ListAsync(false)).ToList();
        foreach (var co in companies.OrderBy(x => x.Name))
        {
            s.SelectCompany(co.Id, co.Name);
            // jurnalul se deschide pe ani (cum îl folosește contabilul); se măsoară cel mai lung an
            var span = await c.QuerySingleAsync<(DateOnly? From, DateOnly? To)>("select min(doc_date), max(doc_date) from doc.document where company_id=@id", new { id = co.Id });
            var docs = new List<DocumentListItem>();
            var slowest = TimeSpan.Zero;
            for (var y = (span.From ?? new DateOnly(2026, 1, 1)).Year; y <= (span.To ?? new DateOnly(2026, 1, 1)).Year; y++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                docs.AddRange(await new DocumentJournal(db, s).ListAsync(co.Id, new DateOnly(y, 1, 1), new DateOnly(y, 12, 31), null));
                if (sw.Elapsed > slowest) slowest = sw.Elapsed;
            }
            var dbDocs = await c.ExecuteScalarAsync<long>("select count(*) from doc.document where company_id=@id", new { id = co.Id });
            var entries = await c.QuerySingleAsync<(long N, decimal Sum)>("select count(*), coalesce(sum(amount),0) from acc.entry where company_id=@id", new { id = co.Id });
            var tb = await new ReportService(db, s).TrialBalanceAsync(co.Id, new DateOnly(1990, 1, 1), new DateOnly(2040, 12, 31));
            var groups = await new DuplicateAuditService(db, s).AuditAsync(co.Id);
            var partners = await new CatalogService(db, s).ListAsync(co.Id, "counterparty", false);
            var items = await new CatalogService(db, s).ListAsync(co.Id, "item", false);
            var foreignDocs = await c.ExecuteScalarAsync<long>(
                "select count(*) from acc.entry e join doc.document d on d.id=e.document_id where e.company_id=@id and d.company_id<>@id", new { id = co.Id });
            var foreignRefs = await c.ExecuteScalarAsync<long>("""
                select count(*) from acc.entry e join ref.analytic a on a.id in (e.dt_sc1,e.dt_sc2,e.dt_sc3,e.ct_sc1,e.ct_sc2,e.ct_sc3)
                 where e.company_id=@id and a.company_id<>@id
                """, new { id = co.Id });
            var byJournal = string.Join(", ", docs.GroupBy(d => d.Journal).OrderBy(g => g.Key).Select(g => $"{Journals.NameOf(g.Key)} {g.Count()}"));
            var line = $"| {co.Name} | {docs.Count} | {dbDocs} | {entries.N} | {tb.Total.TurnoverDt:N2} | {tb.Total.TurnoverCt:N2} | {partners.Count} | {items.Count} | {groups.Count} | {foreignDocs + foreignRefs} | {slowest.TotalSeconds:0.0} s | {byJournal} |";
            lines.Add(line);
            Assert.Equal(dbDocs, docs.Count);                                   // fiecare document apare o singură dată în jurnalul general
            Assert.Equal(docs.Count, docs.Select(d => d.Id).Distinct().Count());
            Assert.Equal(tb.Total.TurnoverDt, tb.Total.TurnoverCt);              // balanța echilibrată
            Assert.Equal(0, foreignDocs + foreignRefs);                          // nicio legătură între firme
        }
        Console.WriteLine(string.Join("\n", lines));
        if (Environment.GetEnvironmentVariable("CE_1C2019_REPORT") is { Length: > 0 } dir)
            await File.WriteAllTextAsync(Path.Combine(dir, "verificare_baza_principala.md"),
                "| Firma | Jurnal general | Documente în bază | Înregistrări | Rulaj Dt | Rulaj Ct | Parteneri | Articole | Grupuri duplicate | Legături cu alte firme | Jurnal: cel mai lung an | Pe jurnale |\n|---|---|---|---|---|---|---|---|---|---|---|---|\n" +
                string.Join("\n", lines) + "\n");
    }
}
