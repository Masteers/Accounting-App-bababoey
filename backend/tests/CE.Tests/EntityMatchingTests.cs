using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Import;
using CE.Infrastructure.PdfImport;
using CE.Platform.Matching;
using CE.Platform.PdfImport;
using Dapper;

namespace CE.Tests;

/// <summary>
/// Identificarea fără duplicate a firmelor și articolelor (D-091), clasificarea operațiunilor bancare (D-092) și auditul duplicatelor (D-093).
/// Partea de integrare rulează pe baza 1C 7.7 reală a firmei Gristefauto SRL (doar citită), dacă sursele există pe acest calculator.
/// </summary>
[Collection("pg")]
public sealed class EntityMatchingTests(PostgresFixture pg)
{
    private static string Src(string rel) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../../contabilitate 2012", rel));

    private static PartyRecord P(string code, string name, string? fc = null, string? vat = null, params string[] ibans) =>
        new(Guid.NewGuid(), code, name, null, fc, vat, ibans);

    [Fact]
    public void Company_names_are_normalized_only_for_comparison()
    {
        Assert.Equal("GRISTEFAUTO", NameNormalizer.Company("Gristefauto SRL"));
        Assert.Equal("GRISTEFAUTO", NameNormalizer.Company("GRISTEFAUTO S.R.L."));
        Assert.Equal("GRISTEFAUTO", NameNormalizer.Company("SRL „Gristefauto”"));
        Assert.Equal("GRISTEFAUTO", NameNormalizer.Company("  gristefauto   s r l "));
        Assert.Equal("AD AUTO TOTAL", NameNormalizer.Company("I.C.S. \"AD AUTO TOTAL\" S.R.L."));
        Assert.Equal("TEHMARI GRUP", NameNormalizer.Company("Tehmari grup SRL"));
        Assert.Equal("SERVICII PAZA MAI", NameNormalizer.Company("I.S. Servicii Paza MAI"));
        Assert.Equal("STIINTA", NameNormalizer.Company("Știința SRL"));
        Assert.Equal("STIINTA", NameNormalizer.Company("Ştiinţa S.R.L."));         // ș/ț cu sedilă
        Assert.Equal("SRL", NameNormalizer.Company("SRL"));                       // doar forma juridică — nu rămâne gol
        Assert.Equal("INSPECTORATUL FISCAL DE STAT", NameNormalizer.Company("Inspectoratul Fiscal de Stat"));   // cuvintele obișnuite rămân
        Assert.Equal("MOBIASBANCA", NameNormalizer.Company("Societatea pe Actiuni MOBIASBANCA"));
        Assert.Equal("MD46AG000000022513859416", NameNormalizer.Iban("md46 ag00 0000 0225 1385 9416"));
    }

    [Fact]
    public void Party_matching_uses_fiscal_code_first_and_stops_on_conflicts()
    {
        var gris = P("001", "Gristefauto SRL", "1019600055939", null, "MD46AG000000022513859416");
        var alex = P("002", "ALEXCON SERVICE S.R.L.", "1014600037671", null, "MD55AG000000022513561561");
        var noCode = P("003", "Leca Auto SRL");
        var twin = P("004", "Divas VMT SRL", "1000000000001");
        var all = new List<PartyRecord> { gris, alex, noCode, twin };

        // IDNO: denumirea scrisă diferit nu contează
        var m = PartyMatcher.Match(new("GRISTEFAUTO S.R.L.", "1019600055939", null, null), all);
        Assert.Same(gris, m.Match);
        Assert.Equal(MatchBasis.FiscalCode, m.Basis);
        Assert.False(m.NeedsReview);
        // fără cod fiscal: denumirea normalizată unică → asociat, dar marcat pentru verificare
        m = PartyMatcher.Match(new("GRISTEFAUTO S.R.L.", null, null, null), all);
        Assert.Same(gris, m.Match);
        Assert.Equal(MatchBasis.Name, m.Basis);
        Assert.True(m.NeedsReview);
        // IBAN-ul unei firme cunoscute
        m = PartyMatcher.Match(new("Alexcon", null, null, "MD55 AG00 0000 0225 1356 1561"), all);
        Assert.Same(alex, m.Match);
        Assert.Equal(MatchBasis.Iban, m.Basis);
        // conflict: IDNO al lui Gristefauto, IBAN al lui Alexcon → oprire
        m = PartyMatcher.Match(new("Gristefauto SRL", "1019600055939", null, "MD55AG000000022513561561"), all);
        Assert.Null(m.Match);
        Assert.Single(m.Conflicts);
        Assert.Contains("ALEXCON", m.Conflicts[0]);
        // conflict: IDNO al lui Alexcon, dar o denumire complet diferită
        m = PartyMatcher.Match(new("Banca Exemplu", "1014600037671", null, null), all);
        Assert.Null(m.Match);
        Assert.NotEmpty(m.Conflicts);
        // aceeași denumire, alt IDNO → firmă diferită: nu se unesc (se propune un partener nou, cu avertisment)
        m = PartyMatcher.Match(new("DIVAS VMT S.R.L.", "1000000000002", null, null), all);
        Assert.Null(m.Match);
        Assert.True(m.IsNew);
        Assert.Contains(m.Notes, n => n.Contains("alt cod fiscal"));
        // IDNO în document, partenerul existent fără IDNO, aceeași denumire → asociat după denumire, de verificat
        m = PartyMatcher.Match(new("LECA AUTO S.R.L.", "1003600000000", null, null), all);
        Assert.Same(noCode, m.Match);
        Assert.True(m.NeedsReview);
        // denumire doar asemănătoare: propuneri, fără asociere automată
        m = PartyMatcher.Match(new("Gristef Auto Grup", null, null, null), all);
        Assert.Null(m.Match);
        Assert.False(m.IsNew);
        // firmă cu adevărat nouă
        Assert.True(PartyMatcher.Match(new("Firma Nouă SRL", "1000000000003", null, null), all).IsNew);
        // IDNO dublat în nomenclator: se folosește primul (cod mai mic) și se semnalează
        var dup = P("009", "Gristefauto", "1019600055939");
        m = PartyMatcher.Match(new("Gristefauto", "1019600055939", null, null), [.. all, dup]);
        Assert.Same(gris, m.Match);
        Assert.Contains(m.Notes, n => n.Contains("duplicate"));
    }

    [Fact]
    public void Item_matching_reuses_existing_and_never_merges_similar_names()
    {
        ItemRecord I(string code, string name, string? article = null) => new(Guid.NewGuid(), code, name, article, null, "BUC", "goods");
        var filter = I("0001", "Filtru motorina O.E.", "164004395R");
        var oil = I("0002", "Ulei motor 5W30 1L");
        var kit = I("0003", "Kit ambreiaj (placa si disc) 16V");
        var all = new List<ItemRecord> { filter, oil, kit };

        var m = ItemMatcher.Match(new("164004395R *FILTRU MOTORINA-O.E.", "164004395R", "BUC"), all);
        Assert.Same(filter, m.Match);
        Assert.Equal("cod", m.Basis);
        m = ItemMatcher.Match(new("ULEI MOTOR 5W30 1 L", null, "buc"), all);
        Assert.Same(oil, m.Match);
        Assert.Equal("denumire", m.Basis);
        m = ItemMatcher.Match(new("302055084R KIT AMBREIAJ [PLACA SI DISC] 16V", "302055084R", "BUC"), all);
        Assert.Same(kit, m.Match);                                           // codul furnizorului de la început se ignoră la denumire
        m = ItemMatcher.Match(new("Ulei motor 10W40 4L", null, "BUC"), all);
        Assert.Null(m.Match);                                               // asemănător, dar alt produs: doar propunere
        Assert.Contains(oil, m.Candidates);
        Assert.False(m.IsNew);
        Assert.True(ItemMatcher.Match(new("Bujie preincalzire Euro 5", "110654876R", "BUC"), all).IsNew);
    }

    [Theory]
    [InlineData(-1, "Com.Plati in MDL prin sistemul AUTOMATIZAT", false, "commission")]
    [InlineData(-1, "comis.banc pentru deservirea contului", false, "commission")]
    [InlineData(-1, "com.bancar transfer", false, "commission")]
    [InlineData(-1, "Comision bancar pentru transfer", false, "commission")]
    [InlineData(-1, "Comision pentru deservire lunara", false, "commission")]
    [InlineData(-1, "Bank fee for SWIFT transfer", false, "commission")]
    [InlineData(-1, "bank commission", false, "commission")]
    [InlineData(-1, "Comision pentru transfer salariu pe carduri", true, "commission")]
    [InlineData(-1, "Transfer salariu pe carduri luna ianuarie 2026, conform listei", true, "salary")]
    [InlineData(-1, "Plata salariului pentru luna decembrie", false, "salary")]
    [InlineData(-1, "Avans salariu ianuarie", false, "salary")]
    [InlineData(-1, "Impozit pe venit din salariu luna ianuarie", false, "treasury")]
    [InlineData(-1, "Plata pentru piese auto conform factura EBO000017472", false, "partner")]
    [InlineData(1, "Plata pentru reparatii auto", false, "partner")]
    [InlineData(-1, "", true, "commission")]
    public void Bank_operations_are_classified_with_the_synonym_dictionary(int dir, string purpose, bool toBank, string expected)
    {
        var r = BankOperationClassifier.Classify(dir, purpose, toBank ? "BC MAIB SA" : "Partener SRL", toBank, false, true);
        Assert.Equal(expected, r.Category);
        Assert.False(string.IsNullOrEmpty(r.Reason));
        if (expected == "commission" && purpose.Length > 0) Assert.NotNull(r.Term);
    }

    /// <summary>Datele reale: baza 1C 7.7 Gristefauto SRL importată într-o bază de test (sursa doar citită).</summary>
    [Fact]
    public async Task Gristefauto_real_data_partners_items_bank_lines_and_duplicate_audit()
    {
        var folder = Src("1C 2019/Gristefauto SRL");
        if (!Directory.Exists(folder)) return;   // sursele 1C nu sunt pe acest calculator
        await using var t = await pg.CreateDatabaseAsync();
        var s = await t.SessionAsync();
        var r = await new OneC77Importer(t.Db, s).ImportAsync(folder);
        Console.WriteLine($"GRISTEFAUTO import: docs={r.Documents} entries={r.Entries} failed={r.FailedDocuments} analytics={r.AnalyticItems} reconciled={r.Reconciled}");
        Assert.Equal(0, r.FailedDocuments);
        var co = r.CompanyId;

        // ---- auditul duplicatelor (doar citire)
        var groups = await new DuplicateAuditService(t.Db, s).AuditAsync(co);
        foreach (var g in groups.GroupBy(g => (g.Catalog, g.Kind)))
            Console.WriteLine($"DUPLICATE {g.Key.Catalog}/{g.Key.Kind}: {g.Count()} grupuri, {g.Sum(x => x.Members.Count)} elemente; ex.: " +
                              string.Join(" | ", g.Take(3).Select(x => string.Join(" ~ ", x.Members.Select(m => $"{m.Name} [{m.Code}{(m.FiscalCode is null ? "" : " " + m.FiscalCode)}]")))));
        Assert.All(groups.Where(g => g.Kind == "same_fiscal_code"), g => Assert.Single(g.Members.Select(m => m.FiscalCode).Distinct()));
        Assert.All(groups, g => Assert.True(g.Members.Count > 1));

        await using var c = await t.Db.OpenAsync();
        var parties = (await c.QueryAsync<(Guid Id, string Name, string? Fc, string? Iban)>("""
            select a.id, a.name, p.fiscal_code, p.iban from ref.analytic a join ref.counterparty p on p.id = a.id
             where a.company_id=@co and not a.is_marked_deleted order by a.code
            """, new { co })).ToList();
        Console.WriteLine($"PARTENERI: {parties.Count}, cu IDNO de 13 cifre: {parties.Count(p => p.Fc?.Length == 13)}, cu IBAN: {parties.Count(p => p.Iban is not null)}");
        var dupFc = groups.Where(g => g.Kind == "same_fiscal_code").SelectMany(g => g.Members.Select(m => m.Id)).ToHashSet();
        var sameName = groups.Where(g => g.Catalog == "counterparty" && g.Kind.StartsWith("same_name")).SelectMany(g => g.Members.Select(m => m.Id)).ToHashSet();
        var real = parties.First(p => p.Fc?.Length == 13 && !dupFc.Contains(p.Id) && !sameName.Contains(p.Id) && NameNormalizer.Company(p.Name).Length > 3);
        var variant = NameNormalizer.Company(real.Name) + " S.R.L.";   // ex. „Leca Auto SRL” → „LECA AUTO S.R.L.”
        Console.WriteLine($"PARTENER REAL: {real.Name} ({real.Fc}) ← variantă „{variant}”");

        await using var tx = await c.BeginTransactionAsync();   // totul se anulează la final: baza de test rămâne cum a fost importată
        var facts = await CompanyFacts.LoadAsync(c, tx, co);
        Console.WriteLine($"FIRMA: {facts.Name} IDNO {facts.FiscalCode}; după normalizare = „{NameNormalizer.Company(facts.Name)}”");
        Assert.Equal(NameNormalizer.Company("GRISTEFAUTO S.R.L."), NameNormalizer.Company(facts.Name));

        var b = new PdfDocumentBuilder(c, tx, s, facts);
        // 1) același IDNO, denumire scrisă diferit → partenerul existent, niciun partener nou
        Assert.Equal(real.Id, await b.CounterpartyAsync(new PartyInfo { Name = variant, FiscalCode = real.Fc }, "Furnizorul"));
        // 2) fără cod fiscal, doar denumirea → același partener, dar marcat pentru confirmare
        Assert.Equal(real.Id, await b.CounterpartyAsync(new PartyInfo { Name = variant }, "Furnizorul"));
        Assert.Contains(b.Unresolved, u => u.Contains("doar după denumire"));
        // 3) IBAN nou pentru partenerul existent: se păstrează fără a suprascrie contul principal
        const string newIban = "MD24AG000000022599999999";
        Assert.Equal(real.Id, await b.CounterpartyAsync(new PartyInfo { Name = real.Name, FiscalCode = real.Fc, Iban = newIban }, "Furnizorul"));
        var mainIban = await c.ExecuteScalarAsync<string?>("select iban from ref.counterparty where id=@id", new { id = real.Id }, tx);
        var extra = await c.ExecuteScalarAsync<long>("select count(*) from ref.counterparty_iban where counterparty_id=@id and iban=@newIban", new { id = real.Id, newIban }, tx);
        if (real.Iban is null) Assert.Equal(newIban, mainIban); else { Assert.Equal(real.Iban, mainIban); Assert.Equal(1, extra); }
        Console.WriteLine($"IBAN: principal {mainIban}, suplimentare {extra}");
        // 4) conflict: IDNO-ul altui partener real + IBAN-ul tocmai reținut pentru primul → nu se asociază (oprire, verificare)
        var other = parties.First(p => p.Fc?.Length == 13 && p.Fc != real.Fc && !dupFc.Contains(p.Id));
        var before = b.Unresolved.Count;
        Assert.Null(await b.CounterpartyAsync(new PartyInfo { Name = other.Name, FiscalCode = other.Fc, Iban = newIban }, "Furnizorul"));
        Assert.Contains(b.Unresolved.Skip(before), u => u.Contains("oprită") && u.Contains(real.Name));
        var partnersBefore = await c.ExecuteScalarAsync<long>("select count(*) from ref.analytic where company_id=@co and kind_code='counterparty' and not is_marked_deleted", new { co }, tx);
        Assert.Equal(parties.Count, partnersBefore);   // niciun partener nou creat de pașii 1–4

        // 5) articole: unul existent (scris altfel) se refolosește, unul nou se creează o singură dată
        var goods = (await c.QueryAsync<(Guid Id, string Name)>("""
            select a.id, a.name from ref.analytic a where a.company_id=@co and a.kind_code='item' and not a.is_marked_deleted and length(a.name) > 6 order by a.code
            """, new { co }, tx)).ToList();
        var dupNames = groups.Where(g => g.Kind == "item_same_name").Select(g => g.Key).ToHashSet();
        var good = goods.FirstOrDefault(g => !dupNames.Contains(NameNormalizer.Item(g.Name)));
        if (good.Id != Guid.Empty)
        {
            var inv = new RecognitionResult
            {
                Kind = PdfDocKinds.PurchaseInvoice, DocNumber = "TEST000000001", DocDate = new DateOnly(2026, 11, 5), DeliveryDate = new DateOnly(2026, 11, 5),
                Supplier = new PartyInfo { Name = variant, FiscalCode = real.Fc }, Buyer = new PartyInfo { Name = facts.Name, FiscalCode = facts.FiscalCode },
                Lines =
                [
                    new ExtractedLine { Name = "  " + good.Name.ToUpperInvariant() + " ", Unit = "BUC", Quantity = 2, Price = 10, Amount = 20, Total = 20 },
                    new ExtractedLine { Name = "Articol de test inexistent XQ-77", Code = "XQ77TEST", Unit = "BUC", Quantity = 1, Price = 5, Amount = 5, Total = 5 },
                    new ExtractedLine { Name = "ARTICOL DE TEST INEXISTENT XQ-77", Code = "XQ77TEST", Unit = "BUC", Quantity = 1, Price = 5, Amount = 5, Total = 5 },
                ],
                NetTotal = 30, Total = 30,
            };
            var draft = await b.BuildAsync(inv, "test-real.pdf");
            var doc = Assert.Single(draft.Stock);
            Assert.Equal(real.Id, doc.CounterpartyId);
            Assert.Equal(good.Id, doc.Lines[0].ItemId);                                  // produsul existent refolosit
            Assert.NotNull(doc.Lines[1].ItemId);
            Assert.Equal(doc.Lines[1].ItemId, doc.Lines[2].ItemId);                       // același produs nou nu se creează de două ori
            Assert.Single(draft.CreatedCatalogItems, x => x.Contains("XQ-77", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(draft.CreatedCatalogItems, x => x.StartsWith("Partener"));
            var price = await c.ExecuteScalarAsync<decimal?>("select price from ref.item where id=@id", new { id = good.Id }, tx);
            Console.WriteLine($"ARTICOL REAL: „{good.Name}” refolosit; prețul din nomenclator rămâne {price?.ToString() ?? "—"} (prețul facturii: 10)");
        }

        // 6) extras bancar: comisionul și transferul salarial către bancă sunt operațiuni distincte, cu conturi diferite
        const string maib = "1002600003778";
        var txs = new List<BankTransaction>
        {
            new() { No = 1, Date = new DateOnly(2026, 2, 2), Direction = -1, Amount = 25000m, CounterpartyName = "BC MOLDOVA-AGROINDBANK SA", CounterpartyFiscalCode = maib,
                    Purpose = "Transfer salariu pe carduri luna ianuarie 2026 conform listei" },
            new() { No = 2, Date = new DateOnly(2026, 2, 2), Direction = -1, Amount = 75m, CounterpartyName = "BC MOLDOVA-AGROINDBANK SA", CounterpartyFiscalCode = maib,
                    Purpose = "Comision pentru transfer salariu pe carduri" },
            new() { No = 3, Date = new DateOnly(2026, 2, 2), Direction = -1, Amount = 5.5m, CounterpartyName = "BC MOLDOVA-AGROINDBANK SA", CounterpartyFiscalCode = maib,
                    Purpose = "Com.Plati in MDL" },
            new() { No = 4, Date = new DateOnly(2026, 2, 3), Direction = -1, Amount = 1200m, CounterpartyName = variant, CounterpartyFiscalCode = real.Fc,
                    Purpose = "Plata pentru piese auto" },
        };
        foreach (var x in txs) MaibStatementParser.Categorize(x, maib);
        Assert.Equal(["salary", "commission", "commission", "partner"], txs.Select(x => x.Category));
        var st = new RecognitionResult
        {
            Kind = PdfDocKinds.BankStatement, Holder = new PartyInfo { Name = facts.Name, FiscalCode = facts.FiscalCode },
            Supplier = new PartyInfo { Name = "BC MOLDOVA-AGROINDBANK SA", FiscalCode = maib }, Transactions = txs,
        };
        var bank = await new PdfDocumentBuilder(c, tx, s, facts).BuildAsync(st, "extras-test.pdf");
        var lines = bank.Bank.SelectMany(x => x.Lines).ToList();
        Assert.Equal(4, lines.Count);
        var codes = await c.QueryAsync<(Guid Id, string Code)>("select id, code from acc.account where company_id=@co", new { co }, tx);
        string? Code(Guid? id) => codes.FirstOrDefault(x => x.Id == id).Code;
        Console.WriteLine("EXTRAS: " + string.Join("; ", lines.Select(l => $"{l.Amount} → {Code(l.CorrAccountId) ?? "(cont de ales)"}")));
        Console.WriteLine("NEREZOLVATE: " + string.Join(" | ", bank.Unresolved));
        Assert.True(Code(lines[0].CorrAccountId) is null or "531.1");                    // salariul: 531.1, niciodată contul comisioanelor
        Assert.NotEqual(lines[1].CorrAccountId, lines[0].CorrAccountId);
        Assert.Equal(lines[1].CorrAccountId, lines[2].CorrAccountId);                    // ambele comisioane pe același cont de cheltuieli
        Assert.Equal(real.Id, lines[3].Subconto[0]);                                     // plata către partenerul existent
        Assert.Equal(parties.Count, await c.ExecuteScalarAsync<long>("select count(*) from ref.analytic where company_id=@co and kind_code='counterparty' and not is_marked_deleted", new { co }, tx));
        Assert.Equal(0L, await c.ExecuteScalarAsync<long>("select count(*) from ref.analytic where company_id=@co and kind_code='employee' and created_at > now() - interval '1 hour' and name ilike '%comision%'", new { co }, tx));
        await tx.RollbackAsync();
    }
}
