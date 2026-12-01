using CE.Infrastructure.Closing;
using CE.Infrastructure.Import;

namespace CE.Tests;

/// <summary>Import din configurațiile vechi (1Cv7.MD criptat) — rulează doar dacă sursele există pe acest calculator.</summary>
[Collection("pg")]
public class ImportOldTests(PostgresFixture pg)
{
    private static string Src(string rel) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../../contabilitate 2012", rel));

    private static void Dump(CE.Application.ImportReport r)
    {
        foreach (var w in r.Warnings.Take(25)) Console.WriteLine("AVERTISMENT: " + w);
        foreach (var x in r.Reconciliation.Where(x => !x.Ok).Take(15)) Console.WriteLine($"DIFERENȚĂ {x.Account}: {x.SourceDt}/{x.SourceCt} vs {x.TargetDt}/{x.TargetCt}");
        Console.WriteLine($"REZULTAT docs={r.Documents} entries={r.Entries} failed={r.FailedDocuments} analytics={r.AnalyticItems} t={r.Duration} ok={r.Reconciled}");
    }

    [Fact]
    public async Task Old_lineage_alexcon_2013_full_import_reconciles()
    {
        var folder = Src("Alexcon Service/Base _2013");
        if (!Directory.Exists(folder)) return;
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var r = await new OneC77Importer(t.Db, s).ImportAsync(folder);
        Dump(r);
        Assert.Equal(0, r.FailedDocuments);
        Assert.True(r.Reconciled);
        Assert.True(r.AnalyticItems > 0);
        await Classification(t, s, r.CompanyId);
    }

    /// <summary>Repartizarea pe jurnale: fiecare document o singură dată; afișează distribuția și neclasificatele (cu motivul).</summary>
    private static async Task Classification(TestDb t, CE.Application.AppSession s, Guid company)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var docs = await new CE.Infrastructure.Accounting.DocumentJournal(t.Db, s).ListAsync(company, new DateOnly(1990, 1, 1), new DateOnly(2030, 12, 31), null);
        Console.WriteLine($"JURNALE ({docs.Count} documente, citite în {sw.Elapsed.TotalSeconds:0.0} s): " +
            string.Join(", ", docs.GroupBy(d => d.Journal).Select(g => $"{g.Key}={g.Count()}")));
        foreach (var g in docs.Where(d => d.Journal == CE.Platform.Documents.Journals.Unclassified).GroupBy(d => d.ClassifyReason))
            Console.WriteLine($"  NECLASIFICAT {g.Count()}: {g.Key}");
        foreach (var g in docs.GroupBy(d => (d.Journal, d.SourceType)).OrderBy(g => g.Key.Journal))
            Console.WriteLine($"  {g.Key.Journal} ← {g.Key.SourceType}: {g.Count()}, serii: {string.Join(" ", g.Select(d => d.Series).Where(x => x.Length > 0).Distinct().Take(5))}");
        Assert.Equal(docs.Count, docs.Select(d => d.Id).Distinct().Count());
        // pentru verificare: corespondențele conturilor la documentele neclasificate
        await using var c = await t.Db.OpenAsync();
        var corr = await Dapper.SqlMapper.QueryAsync<(string, string, long)>(c, """
            select d.source_type, da.code || ' / ' || ca.code, count(distinct d.id) from doc.document d
              join acc.entry e on e.document_id = d.id join acc.account da on da.id = e.debit_account_id join acc.account ca on ca.id = e.credit_account_id
             where d.id = any(@ids) group by 1, 2 order by 1, 3 desc
            """, new { ids = docs.Where(d => d.Journal == CE.Platform.Documents.Journals.Unclassified).Select(d => d.Id).ToArray() });
        foreach (var g in corr.GroupBy(x => x.Item1)) Console.WriteLine($"  CORESP {g.Key}: " + string.Join(", ", g.Take(6).Select(x => $"{x.Item2}={x.Item3}")));
    }

    [Fact]
    public async Task Largest_base_tehmari_full_and_with_opening_balances()
    {
        var folder = Src("Tehmari Grup TVA");
        if (!Directory.Exists(folder)) return;
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var imp = new OneC77Importer(t.Db, s);
        var full = await imp.ImportAsync(folder);
        Dump(full);
        Assert.True(full.Reconciled);
        await Classification(t, s, full.CompanyId);

        await using var t2 = await pg.CreateDatabaseAsync();
        var s2 = await t2.SessionAsync();
        var opening = await new OneC77Importer(t2.Db, s2).ImportAsync(folder, new CE.Application.ImportOptions(new DateOnly(2021, 1, 1)));
        Dump(opening);
        Assert.True(opening.Reconciled);   // soldurile finale pe fiecare cont = cele din 1C
        var fin = new FinancialReports(t2.Db, s2);
        await fin.EnsureDefaultsAsync(opening.CompanyId);
        var bs = (await fin.ComputeAsync(opening.CompanyId, "BS", new DateOnly(2021, 1, 1), new DateOnly(2021, 12, 31))).Rows.ToDictionary(x => x.Code);
        Console.WriteLine($"BILANȚ 2021: active {bs["TA"].Current}, capital+datorii {bs["TP"].Current}, diferență {bs["DIF"].Current}");
    }
}
