using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Db;
using CE.Infrastructure.Import;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Trei utilizatori care lucrează simultan pe firme importate din 1C, într-o singură bază centrală (D-094): accesul doar la firmele atribuite,
/// salvarea în paralel, izolarea documentelor între firme, conflictul de modificare (row_version) și păstrarea datelor după repornirea conexiunilor.
/// Rulează pe două firme reale mici (Captes, GGM) dacă sursele 1C există pe acest calculator.
/// </summary>
[Collection("pg")]
public sealed class MultiUserCompaniesTests(PostgresFixture pg)
{
    private static string Src(string rel) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../../contabilitate 2012", rel));

    [Fact]
    public async Task Three_users_work_concurrently_with_isolated_companies()
    {
        var f1 = Src("1C 2019/Captes");
        var f2 = Src("1C 2019/GGM Architecture and Desigh");
        if (!Directory.Exists(f1) || !Directory.Exists(f2)) return;
        await using var t = await pg.CreateDatabaseAsync();
        var admin = await t.SessionAsync();
        var c1 = (await new OneC77Importer(t.Db, admin).ImportAsync(f1)).CompanyId;
        var c2 = (await new OneC77Importer(t.Db, admin).ImportAsync(f2)).CompanyId;

        // trei utilizatori: A (contabil, ambele firme), B (contabil, doar firma 1), C (vizualizare, ambele)
        var a = await t.SessionAsync(Permissions.Roles.Accountant);
        var b = await t.SessionAsync(Permissions.Roles.Accountant);
        var v = await t.SessionAsync(Permissions.Roles.Viewer);
        await t.GrantAsync(admin, a, c1); await t.GrantAsync(admin, a, c2);
        await t.GrantAsync(admin, b, c1);
        await t.GrantAsync(admin, v, c1); await t.GrantAsync(admin, v, c2);

        async Task<ManualOperation> Op(AppSession s, Guid co, decimal amount)
        {
            var acc = await new ChartService(t.Db, s).ListAsync(co);
            var dt = acc.First(x => x.Code == "714.7" && x.IsActive).Id;   // cheltuieli
            var ct = acc.First(x => x.Code == "521.1" && x.IsActive).Id;   // datorii (fără subconto obligatoriu în test: doar se salvează, nu se contabilizează)
            return new ManualOperation
            {
                Header = new DocumentHeader { CompanyId = co, DocType = DocumentTypes.ManualOperation, DocDate = new DateOnly(2026, 12, 1), Comment = "test multi-utilizator" },
                Lines = [new EntryLine { DebitAccountId = dt, CreditAccountId = ct, Amount = amount, Content = "test" }],
            };
        }

        // salvare simultană: A și B în firma 1, A în firma 2 (ciorne — nu se contabilizează, nu modifică rulajele importate)
        var saves = await Task.WhenAll(
            new ManualOperationService(t.Db, a).SaveAsync(await Op(a, c1, 10)),
            new ManualOperationService(t.Db, b).SaveAsync(await Op(b, c1, 20)),
            new ManualOperationService(t.Db, a).SaveAsync(await Op(a, c2, 30)));
        Assert.Equal(3, saves.Select(x => x.Header.Id).Distinct().Count());
        Assert.Equal(2, saves.Select(x => x.Header.Number).Take(2).Distinct().Count());     // numere diferite la salvarea simultană

        // izolare: B nu vede firma 2; vizualizatorul vede, dar nu poate salva
        await Assert.ThrowsAnyAsync<Exception>(() => new DocumentJournal(t.Db, b).ListAsync(c2, new DateOnly(2000, 1, 1), new DateOnly(2030, 1, 1), null));
        Assert.NotEmpty(await new DocumentJournal(t.Db, v).ListAsync(c2, new DateOnly(2000, 1, 1), new DateOnly(2030, 1, 1), null));
        await Assert.ThrowsAnyAsync<Exception>(async () => await new ManualOperationService(t.Db, v).SaveAsync(await Op(admin, c1, 5)));
        // documentul unei firme nu se poate citi prin cealaltă firmă
        await Assert.ThrowsAnyAsync<Exception>(() => new ManualOperationService(t.Db, a).GetAsync(c2, saves[0].Header.Id));

        // conflict: A și B deschid același document, A salvează primul; salvarea lui B (versiune veche) este refuzată
        var docA = await new ManualOperationService(t.Db, a).GetAsync(c1, saves[1].Header.Id);
        var docB = await new ManualOperationService(t.Db, b).GetAsync(c1, saves[1].Header.Id);
        docA.Header.Comment = "modificat de A";
        await new ManualOperationService(t.Db, a).SaveAsync(docA);
        docB.Header.Comment = "modificat de B";
        await Assert.ThrowsAsync<ConcurrencyException>(() => new ManualOperationService(t.Db, b).SaveAsync(docB));

        // „repornire”: conexiunile se închid, o instanță nouă a serviciului de date citește aceleași date
        var cs = t.ConnectionString;
        await using var fresh = new Database(cs);
        await using var conn = await fresh.OpenAsync();
        Assert.Equal("modificat de A", await conn.ExecuteScalarAsync<string>("select comment from doc.document where id=@id", new { id = saves[1].Header.Id }));
        Assert.Equal(1L, await conn.ExecuteScalarAsync<long>("select count(*) from doc.document where company_id=@c2 and comment='test multi-utilizator'", new { c2 }));
        Assert.Equal(2L, await conn.ExecuteScalarAsync<long>("select count(*) from doc.document where company_id=@c1 and comment in ('test multi-utilizator','modificat de A')", new { c1 }));
    }
}
