using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Import;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Importul celor 19 firme cerute din arhiva 1C (D-094): fiecare bază aleasă (cea mai recentă și mai completă versiune a firmei) se importă
/// într-o bază de test nouă și se verifică: niciun document eșuat, reconcilierea rulajelor cu 1C, IDNO-ul, rechizitele, auditul duplicatelor.
/// Rulează doar dacă sursele (`../contabilitate 2012`) există pe acest calculator; sursele sunt doar citite.
/// Raportul detaliat (confidențial) se scrie în CE_1C2019_REPORT, dacă variabila este setată.
/// </summary>
[Collection("pg")]
public sealed class Companies1C2019Tests(PostgresFixture pg)
{
    /// <summary>Firma cerută → baza aleasă (calea relativă la `contabilitate 2012`). Motivul alegerii: docs/1C_2019_COMPANIES_IMPORT.md.</summary>
    public static readonly (string Requested, string Folder)[] Selected =
    [
        ("Alexcon Service 2019", "1C 2019/Alexcon Service 2019"),
        ("B.metal", "1C 2019/B.metal"),
        ("Gristefauto", "1C 2019/Gristefauto SRL"),
        ("Magic Moments", "1C 2019/Magic Moments"),
        ("Recmedia", "1C 2019/Recmedia Communications"),
        ("Recsolutions", "1C 2019/recsolutions SRL"),
        ("DrMedia", "1C 2019/DR Media Plus"),
        ("Lumy Solutions", "1C 2019/Lumy Solutions"),
        ("Radcom Distrib", "1C 2019/Radcom Distrib SRL"),
        ("Hitservice", "1C 2019/Hit Service SRL"),
        ("Academia Piticilor", "1C 2019/Academia Piticilor 2019"),
        ("GGM Architecture and Design", "1C 2019/GGM Architecture and Desigh"),
        ("Captes", "1C 2019/Captes"),
        ("Divas", "1C 2019/Divas"),
        ("HexaProject", "1C 2019/Hexaproject SRL"),
        ("Arion Sergiu", "1C 2019/Arion Sergiu II"),
        ("Smart Laboratory", "1C 2019/Smart Laboratory Pro SRL"),
        ("Amelion", "Yinsane Technologies SRL/Base _2013"),
        ("Tehmari IAR", "Tehmari Grup TVA"),
    ];

    public static TheoryData<string> Names() => [.. Selected.Select(s => s.Requested)];

    private static string Src(string rel) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../../contabilitate 2012", rel));

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Company_imports_completely_and_reconciles(string requested)
    {
        var folder = Src(Selected.Single(s => s.Requested == requested).Folder);
        if (!Directory.Exists(folder)) return;
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var imp = new OneC77Importer(t.Db, s);
        var preview = await imp.PreviewAsync(folder);
        var r = await imp.ImportAsync(folder);
        var groups = await new DuplicateAuditService(t.Db, s).AuditAsync(r.CompanyId);
        await using var c = await t.Db.OpenAsync();
        var co = await c.QuerySingleAsync<(string Name, string? Fiscal, string? Vat, bool Payer, string? Form, string? Addr, string? Phone, string? Cuatm, DateOnly? Reg)>(
            "select name, fiscal_code, vat_code, is_vat_payer, legal_form, legal_address, phone, cuatm, registration_date from core.company where id=@id", new { id = r.CompanyId });
        var counts = await c.QuerySingleAsync<(long Partners, long Items, long Employees, long Banks, long BanksIban, long Docs, long Entries, long Settings)>("""
            select (select count(*) from ref.analytic where company_id=@co and kind_code='counterparty'),
                   (select count(*) from ref.analytic where company_id=@co and kind_code in ('item','material')),
                   (select count(*) from ref.analytic where company_id=@co and kind_code='employee'),
                   (select count(*) from ref.analytic where company_id=@co and kind_code='bank_account'),
                   (select count(*) from ref.analytic a join ref.bank_account b on b.id=a.id where a.company_id=@co and b.iban is not null),
                   (select count(*) from doc.document where company_id=@co),
                   (select count(*) from acc.entry where company_id=@co),
                   (select count(*) from core.company_setting where company_id=@co)
            """, new { co = r.CompanyId });
        // fiecare înregistrare are ambele conturi (partea lipsă din 1C se completează cu contul auxiliar 000), deci Dt = Ct pe fiecare document
        var oneSided = await c.ExecuteScalarAsync<long>("select count(*) from acc.entry where company_id=@co and (debit_account_id is null or credit_account_id is null)",
            new { co = r.CompanyId });
        // firma se folosește în declarații: VEN12 pentru ultimul an complet din arhivă, generat din înregistrările importate
        var year = Math.Min((preview.To ?? new DateOnly(2026, 1, 1)).Year, DateTime.Today.Year) - 1;
        var ven = await new CE.Infrastructure.Tax.TaxDeclarationService(t.Db, s).GenerateAsync(r.CompanyId, "VEN12", new DateOnly(year, 1, 1));
        Console.WriteLine($"VEN12 {requested} {year}: 0101={ven["0101"]:N2}, 0102={ven["0102"]:N2}, 010={ven["010"]:N2}, erori blocante={ven.Issues.Count(i => i.Blocking)}");
        Assert.Equal(ven["0101"] - ven["0102"], ven["010"]);
        var line = $"| {requested} | {co.Name} | {co.Fiscal} | {co.Form} | {(co.Payer ? "da " + co.Vat : "nu")} | {r.Documents} | {r.Entries} | {r.FailedDocuments} | " +
                   $"{(r.Reconciled ? "OK" : "DIFERENȚE")} | {counts.Partners} | {counts.Items} | {counts.Employees} | {counts.Banks} ({counts.BanksIban} cu IBAN) | " +
                   $"{groups.Count} | {preview.From:dd.MM.yyyy}–{preview.To:dd.MM.yyyy} | {r.Duration.TotalSeconds:0} s |";
        Console.WriteLine("REZULTAT " + line);
        if (Environment.GetEnvironmentVariable("CE_1C2019_REPORT") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            await File.WriteAllTextAsync(Path.Combine(dir, $"{requested}.md"),
                $"# {requested}\n\n{line}\n\nAdresa: {co.Addr}; telefon: {co.Phone}; CUATM: {co.Cuatm}; înregistrată: {co.Reg:dd.MM.yyyy}; setări: {counts.Settings}\n\n" +
                "## Avertismente\n" + string.Join("\n", r.Warnings.Select(w => "- " + w)) + "\n\n## Reconciliere (diferențe)\n" +
                string.Join("\n", r.Reconciliation.Where(x => !x.Ok).Select(x => $"- {x.Account}: 1C {x.SourceDt}/{x.SourceCt}, import {x.TargetDt}/{x.TargetCt}")) +
                "\n\n## Duplicate în nomenclatoare\n" + string.Join("\n", groups.Select(g => $"- {g.Catalog}/{g.Kind} „{g.Key}”: " +
                    string.Join(" ~ ", g.Members.Select(m => $"{m.Name} [{m.Code}{(m.FiscalCode is null ? "" : " " + m.FiscalCode)}, {m.Documents} doc.]")))) + "\n");
        }
        Assert.Equal(0, r.FailedDocuments);
        Assert.True(r.Reconciled, string.Join("; ", r.Reconciliation.Where(x => !x.Ok).Take(5).Select(x => x.Account)));
        Assert.True(r.Documents > 0);
        Assert.Equal(r.Documents, (int)counts.Docs);
        Assert.Equal(r.Entries, (int)counts.Entries);
        Assert.False(string.IsNullOrEmpty(co.Fiscal));
        Console.WriteLine($"ÎNREGISTRĂRI CU O SINGURĂ PARTE ({requested}): {oneSided}");
    }
}
