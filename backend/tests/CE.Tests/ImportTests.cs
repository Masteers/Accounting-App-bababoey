using CE.Platform.Documents;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Import;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Import real dintr-o infobază 1C 7.7 (doar citire). Testul rulează doar dacă folderul sursă există pe acest calculator
/// (date confidențiale ale clientului — nu sunt incluse în depozit).
/// </summary>
[Collection("pg")]
public class ImportTests(PostgresFixture pg)
{
    private static readonly string Folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
        "../../../../../../../contabilitate 2012/1C 2019/Alexcon Service 2019"));

    [Fact]
    public async Task Import_alexcon_2019_reconciles_with_1C_entries()
    {
        if (!Directory.Exists(Folder)) return;   // sursa lipsește pe acest calculator
        var before = Directory.GetFiles(Folder).ToDictionary(f => f, File.GetLastWriteTimeUtc);

        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var imp = new OneC77Importer(t.Db, s);
        var preview = await imp.PreviewAsync(Folder);
        Assert.Equal("Alexcon Service SRL", preview.CompanyName);
        Assert.Equal(2883, preview.Entries);

        var report = await imp.ImportAsync(Folder, new Progress<string>(m => Console.WriteLine(m)));
        foreach (var w in report.Warnings.Take(40)) Console.WriteLine("AVERTISMENT: " + w);
        foreach (var r in report.Reconciliation.Where(r => !r.Ok)) Console.WriteLine($"DIFERENȚĂ {r.Account}: {r.SourceDt}/{r.SourceCt} vs {r.TargetDt}/{r.TargetCt}");
        Console.WriteLine($"docs={report.Documents} entries={report.Entries} failed={report.FailedDocuments} analytics={report.AnalyticItems} t={report.Duration}");

        Assert.Equal(0, report.FailedDocuments);
        Assert.Equal(2881, report.Entries);   // 2 înregistrări 1C au suma zero și sunt omise (cu avertisment)
        Assert.Equal(2, report.Warnings.Count(w => w.Contains("sumă zero")));
        Assert.True(report.Reconciled);

        // balanța la final: echilibrată
        var tb = await new ReportService(t.Db, s).TrialBalanceAsync(report.CompanyId, new DateOnly(2018, 1, 1), new DateOnly(2026, 12, 31));
        Assert.Equal(tb.Total.TurnoverDt, tb.Total.TurnoverCt);
        Assert.Equal(tb.Total.ClosingDt, tb.Total.ClosingCt);
        Assert.Equal(0, await new PostingService(t.Db, s).RecalculateTurnoverAsync(report.CompanyId));

        // mijlocul fix din 1C: aceeași amortizare lunară ca în 1C (15 450 × 33,3333% / 12 = 429,17)
        var assets = new CE.Infrastructure.Assets.AssetService(t.Db, s);
        var jan = await assets.CalculateDepreciationAsync(report.CompanyId, new DateOnly(2026, 1, 31));
        Assert.Equal(429.17m, Assert.Single(jan).Amount);
        var reg = Assert.Single(await assets.RegisterAsync(report.CompanyId, new DateOnly(2025, 12, 31)));
        Assert.Equal((15450m, 11158.42m), (reg.Cost, reg.Accumulated));   // 26 luni amortizate în 1C
        // noiembrie 2025 lipsește în 1C: programul o propune pentru calcul
        Assert.Equal(429.17m, Assert.Single(await assets.CalculateDepreciationAsync(report.CompanyId, new DateOnly(2025, 11, 30))).Amount);

        // situația de profit și pierdere pentru 2019 = profitul net trecut în 1C (Dt 351 Ct 333.1 = 650 314,91)
        var fin = new CE.Infrastructure.Closing.FinancialReports(t.Db, s);
        await fin.EnsureDefaultsAsync(report.CompanyId);
        var pl = (await fin.ComputeAsync(report.CompanyId, "PL", new DateOnly(2019, 1, 1), new DateOnly(2019, 12, 31))).Rows.ToDictionary(x => x.Code);
        Assert.Equal(650314.91m, pl["RN"].Current);
        var bs = await fin.ComputeAsync(report.CompanyId, "BS", new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));
        var bsr = bs.Rows.ToDictionary(x => x.Code);
        Console.WriteLine($"Bilanț 31.12.2025: active {bsr["TA"].Current}, capital+datorii {bsr["TP"].Current}, diferență {bsr["DIF"].Current}");
        Assert.Equal(bsr["TA"].Current - bsr["TP"].Current, bsr["DIF"].Current);

        // repartizarea pe jurnale (D-067): tipul 1C confirmat de înregistrări; fiecare document într-un singur jurnal
        var docs = await new DocumentJournal(t.Db, s).ListAsync(report.CompanyId, new DateOnly(1990, 1, 1), new DateOnly(2030, 12, 31), null);
        var byJournal = docs.GroupBy(d => d.Journal).ToDictionary(g => g.Key, g => g.Count());
        Console.WriteLine("Jurnale: " + string.Join(", ", byJournal.Select(kv => $"{kv.Key}={kv.Value}")));
        Assert.Equal(1892, docs.Count);
        Assert.Equal(docs.Count, docs.Select(d => d.Id).Distinct().Count());
        Assert.Equal(855, byJournal[Journals.Sales]);        // ТовароТрансНакл: Dt 221 Ct 611
        Assert.Equal(806, byJournal[Journals.Bank]);         // ОбработкаБанка: contul 242
        Assert.Equal(13, byJournal[Journals.Purchases]);     // ПоступлениеТМЦ: credit 521
        Assert.Equal(26, byJournal[Journals.Assets]);        // НачислениеИзносаОС
        Assert.Equal(2, byJournal[Journals.Stock]);          // ВводВЭкплуатациюМБП
        Assert.Equal(190, byJournal[Journals.Operations]);   // Операция 182 + ЗакрытиеКвартала 7 + TL13 1
        Assert.False(byJournal.ContainsKey(Journals.Unclassified));
        Assert.Equal(docs.Count, byJournal.Values.Sum());
        var sale = docs.First(d => d.Journal == Journals.Sales);
        Assert.False(string.IsNullOrEmpty(sale.Partner));   // clientul din analitica înregistrărilor
        Assert.Contains(docs.Where(d => d.Journal == Journals.Sales), d => d.Series.Length > 0);   // seriile facturilor (ex. „EAA”)
        var bankDoc = docs.First(d => d.Journal == Journals.Bank && d.Inflow > 0);
        Assert.False(string.IsNullOrEmpty(bankDoc.MoneyAccount));

        // reimportul aceleiași firme este refuzat
        await Assert.ThrowsAsync<CE.Platform.Common.DomainException>(() => imp.ImportAsync(Folder));

        // sursa nu a fost modificată
        Assert.All(before, kv => Assert.Equal(kv.Value, File.GetLastWriteTimeUtc(kv.Key)));
    }
}
