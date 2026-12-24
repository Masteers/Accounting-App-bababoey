using CE.Application;
using CE.Infrastructure.Import;
using CE.Platform.Common;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Firme-arhivă (D-095): istoricul vechi Divas (baza „Divas-VMT SRL”, 2017–2023) și DR Media (baza „1Cv7drmediaplus050919”, 2015–2019)
/// se importă ca firme separate, legate de firma activă, cu perioadele închise. Rulează doar dacă sursele există pe acest calculator
/// (sunt doar citite). Pentru continuitate se afișează (fără a impune egalitatea) soldurile arhivei la ziua dinaintea bazei noi.
/// </summary>
[Collection("pg")]
public sealed class ArchiveCompaniesTests(PostgresFixture pg)
{
    public static readonly (string Name, string Active, string Archive)[] Archives =
    [
        ("Divas", "1C 2019/Divas", "Divas-VMT SRL"),
        ("DR Media", "1C 2019/DR Media Plus", "1C 2019/1Cv7drmediaplus050919"),
    ];

    public static TheoryData<string> Names() => [.. Archives.Select(a => a.Name)];

    private static string Src(string rel) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../../contabilitate 2012", rel));

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Old_base_imports_as_closed_archive_of_the_active_company(string name)
    {
        var (_, activeRel, archiveRel) = Archives.Single(a => a.Name == name);
        var (active, old) = (Src(activeRel), Src(archiveRel));
        if (!Directory.Exists(active) || !Directory.Exists(old)) return;
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var imp = new OneC77Importer(t.Db, s);
        var main = await imp.ImportAsync(active);
        await using var c = await t.Db.OpenAsync();
        var fiscal = await c.ExecuteScalarAsync<string>("select fiscal_code from core.company where id=@id", new { id = main.CompanyId });

        // fără opțiunea de arhivă, aceeași firmă nu se poate importa a doua oară (codul fiscal rămâne unic între firmele active)
        if (name == "Divas") await Assert.ThrowsAsync<DomainException>(() => imp.ImportAsync(old));

        var r = await imp.ImportAsync(old, new ImportOptions(ArchiveOfFiscalCode: fiscal));
        foreach (var w in r.Warnings.Take(15)) Console.WriteLine($"  {name}: {w}");
        Assert.Equal(0, r.FailedDocuments);
        Assert.True(r.Reconciled, string.Join("; ", r.Reconciliation.Where(x => !x.Ok).Select(x => x.Account)));
        Assert.True(r.Documents > 0);

        var co = await c.QuerySingleAsync<(string Name, string Fiscal, Guid? ArchiveOf, DateOnly Last, bool Closed)>("""
            select co.name, co.fiscal_code, co.archive_of, d.last, core.is_period_closed(co.id, d.last)
              from core.company co, lateral (select max(doc_date) as last from doc.document where company_id=co.id) d
             where co.id=@id
            """, new { id = r.CompanyId });
        Assert.Equal(main.CompanyId, co.ArchiveOf);
        Assert.Equal(fiscal, co.Fiscal);
        Assert.Contains("arhivă 1C", co.Name);
        Assert.True(co.Closed, "firma-arhivă trebuie să fie închisă până la ultimul document");
        // documentele arhivei nu se pot modifica (perioadă închisă — triggerul bazei)
        await Assert.ThrowsAnyAsync<Exception>(() => c.ExecuteAsync(
            "update doc.document set comment='modificare' where id=(select id from doc.document where company_id=@co order by doc_date desc limit 1)",
            new { co = r.CompanyId }));
        // firmele rămân separate: nicio înregistrare a arhivei nu trimite la analitica firmei active
        Assert.Equal(0, await c.ExecuteScalarAsync<long>("""
            select count(*) from acc.entry e join ref.analytic a on a.id in (e.dt_sc1, e.dt_sc2, e.dt_sc3, e.ct_sc1, e.ct_sc2, e.ct_sc3)
             where e.company_id=@co and a.company_id<>@co
            """, new { co = r.CompanyId }));

        // o bază a altei firme nu se poate atașa ca arhivă (codul fiscal din constante diferă)
        var other = Src("1C 2019/B.metal");
        if (Directory.Exists(other))
            await Assert.ThrowsAsync<DomainException>(() => imp.ImportAsync(other, new ImportOptions(ArchiveOfFiscalCode: fiscal)));

        // continuitate (informativ): în baza nouă soldurile inițiale se introduc prin contul auxiliar 000 (ziua cu cele mai multe astfel de
        // înregistrări); se compară cu soldurile arhivei la aceeași zi, la nivel de cont sintetic (planurile au subconturi diferite)
        var start = await c.ExecuteScalarAsync<DateOnly>("""
            select e.entry_date from acc.entry e join acc.account a on a.id in (e.debit_account_id, e.credit_account_id)
             where e.company_id=@id and a.code='000' group by 1 order by count(*) desc limit 1
            """, new { id = main.CompanyId });
        var cmp = (await c.QueryAsync<(string Code, decimal Old, decimal New)>("""
            with o as (select split_part(a.code, '.', 1) code, sum(case when a.id=e.debit_account_id then e.amount else -e.amount end) s
                         from acc.entry e join acc.account a on a.id in (e.debit_account_id, e.credit_account_id)
                        where e.company_id=@arch and e.entry_date <= @start and a.code <> '000' group by 1),
                 n as (select split_part(a.code, '.', 1) code, sum(case when a.id=e.debit_account_id then e.amount else -e.amount end) s
                         from acc.entry e join acc.account a on a.id in (e.debit_account_id, e.credit_account_id)
                         join acc.account z on z.id in (e.debit_account_id, e.credit_account_id) and z.code = '000'
                        where e.company_id=@main and e.entry_date = @start and a.code <> '000' group by 1)
            select coalesce(o.code, n.code), coalesce(o.s, 0), coalesce(n.s, 0) from o full join n on n.code=o.code
             where coalesce(o.s,0) <> 0 or coalesce(n.s,0) <> 0 order by 1
            """, new { arch = r.CompanyId, main = main.CompanyId, start })).ToList();
        var same = cmp.Count(x => x.Old == x.New);
        Console.WriteLine($"REZULTAT {name}: arhivă {r.Documents} documente / {r.Entries} înregistrări, {co.Last:dd.MM.yyyy} ultimul document; " +
                          $"continuitate la {start:dd.MM.yyyy}: {same} din {cmp.Count} conturi cu același sold");
        foreach (var x in cmp.Where(x => x.Old != x.New).Take(20)) Console.WriteLine($"  sold {x.Code}: arhivă {x.Old:N2}, baza nouă {x.New:N2}");
    }
}
