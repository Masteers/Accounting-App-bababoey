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
