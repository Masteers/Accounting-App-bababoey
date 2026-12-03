using CE.Application;
using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Payroll;
using CE.Infrastructure.Services;
using CE.Infrastructure.Stock;
using CE.Infrastructure.Tax;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Documents;
using CE.Platform.Tax;

namespace CE.Tests;

/// <summary>Declarațiile fiscale pe date de test: TVA12, VEN12, IPC21 — boxe, formule oficiale, anexe, verificări, versiuni, stări.</summary>
[Collection("pg")]
public class TaxTests(PostgresFixture pg)
{
    [Fact]
    public void Official_formulas_are_evaluated_exactly()
    {
        var boxes = new Dictionary<string, BoxValue>();
        void Set(string c, decimal v) => boxes[c] = new BoxValue { Code = c, Value = v };
        Set("1", 600); Set("2", 120); Set("3", 100); Set("4", 8); Set("5", 0); Set("6", 50); Set("8", 0); Set("11", 0);
        Set("15", 260); Set("17", 0); Set("18", 0); Set("19", 30); Set("24", 0); Set("10", 0);
        TaxForms.ApplyFormulas(TaxForms.Tva12, boxes);
        Assert.Equal(750m, boxes["12"].Value);          // 1+3+5+6
        Assert.Equal(128m, boxes["13"].Value);          // 2+4+8+11
        Assert.Equal(290m, boxes["20"].Value);          // 15+17+18+19
        Assert.Equal(0m, boxes["21"].Value);            // 13−20 < 0 → nu se completează
        Assert.Equal(162m, boxes["23"].Value);          // 20−13−24

        var v = new Dictionary<string, BoxValue>();
        void S(string c, decimal x) => v[c] = new BoxValue { Code = c, Value = x };
        // 020 = totalul col.4 din anexa 1D; 030 = totalul col.4 din anexa 2D (col.3 − col.2)
        S("0101", 1000000); S("0102", 700000); S("1D.02019.3", 5000); S("2D.03012.2", 10000); S("2D.03012.3", 25000); S("110", 12); S("1801", 10000);
        TaxForms.ApplyFormulas(TaxForms.Ven12, v);
        Assert.Equal(300000m, v["010"].Value);
        Assert.Equal(290000m, v["040"].Value);          // 010 + 020 − 030
        Assert.Equal(290000m, v["090"].Value);
        Assert.Equal(34800m, v["120"].Value);           // 090 × 110 / 100
        Assert.Equal(24800m, v["190"].Value);           // 150 − 160 − 180
        Assert.Equal(0m, v["100"].Value);
    }

    [Fact]
    public void Ven12_annexes_follow_the_official_rows_and_formulas()
    {
        var v = new Dictionary<string, BoxValue>();
        void S(string c, decimal x) => v[c] = new BoxValue { Code = c, Value = x };
        S("0101", 1000000); S("0102", 900000); S("110", 12);
        S("1D.02018.2", 3000);                                   // dividende: col.3 este „0” în formular → −3 000
        S("1D.0206.2", 2000); S("1D.0206.3", 2500);              // vânzarea mijloacelor fixe: +500
        S("1.1D.02072.2", 3000); S("1.1D.02072.3", 4000);        // donație: maximul 4 000 → 1D rândul 0207 col.3
        S("2D.03019.2", 1000);                                   // amenzi: col.3 „0” → −1 000
        S("2.1D.03045.4", 10000);                                // reprezentanța efectivă
        S("7D.16012", 50000); S("7D.16013", 10000); S("7D.16018", 1000);
        TaxForms.ApplyFormulas(TaxForms.Ven12, v);
        decimal V(string c) => v[c].Value;

        Assert.Equal(4000m, V("1.1D.0207.4"));
        Assert.Equal(4000m, V("1D.0207.3"));
        Assert.Equal((-3000m, 500m, 4000m), (V("1D.02018.4"), V("1D.0206.4"), V("1D.0207.4")));
        Assert.Equal(1500m, V("020"));                                                     // −3 000 + 500 + 4 000
        Assert.Equal(1001500m, V("2.1D.03043.2"));                                         // 0101 + 020
        Assert.Equal(0.75m, V("2.1D.03043.3"));
        Assert.Equal(7511.25m, V("2.1D.03043.4"));                                         // 1 001 500 × 0,75%
        Assert.Equal(7511.25m, V("2.1D.03046.4"));                                         // min(10 000; 7 511,25)
        Assert.Equal((10000m, 7511.25m, -2488.75m), (V("2D.0304.2"), V("2D.0304.3"), V("2D.0304.4")));
        Assert.Equal(-3488.75m, V("030"));                                                 // −1 000 − 2 488,75
        Assert.Equal(104988.75m, V("040"));                                                // 100 000 + 1 500 + 3 488,75
        Assert.Equal(V("090"), V("7D.16015"));
        Assert.Equal(40000m, V("7D.16014"));
        Assert.Equal(decimal.Round(40000m * 100 / V("090"), 2), V("7D.16016"));
        Assert.Equal(V("150"), V("7D.16017"));
        Assert.Equal(Math.Min(1000m, V("7D.16019")), V("1601"));
        Assert.Equal(V("1601"), V("160"));
        Assert.Equal(V("150") - V("160"), V("170"));
        // rândurile care nu se completează (pct.33, 34, 40) nu există; codurile sunt unice
        Assert.DoesNotContain(TaxForms.Ven12.Boxes, b => b.Code.StartsWith("1D.0202.") || b.Code.StartsWith("1D.0203.") || b.Code.StartsWith("1D.0208."));
        Assert.Equal(TaxForms.Ven12.Boxes.Count, TaxForms.Ven12.Boxes.Select(b => b.Code).Distinct().Count());
        Assert.Equal(46, TaxForms.Ven12.Boxes.Count(b => b.Section == Ven12Annexes.S2D && b.Code.EndsWith(".4")));
        Assert.Equal(5m, TaxForms.Eval("min(#5,#7)", _ => 0));
    }

    [Fact]
    public void Ven12_row_annexes_follow_the_official_examples()
    {
        // exemplele din modul de completare: 4D — 10 000 lei scutiți → 1 200 lei (12%); 6D — 12 000 lei × 25% → 3 000 lei
        var a4 = RowAnnexes.Get("VEN12", RowAnnexes.Ven12_4D)!;
        var (r4, e4) = RowAnnexes.Normalize(a4, [
            new Dictionary<string, string> { [RowAnnexes.C4Code] = "4c", [RowAnnexes.C4Law] = "Legea nr.1163/1997 (art.51³)", [RowAnnexes.C4Income] = "10000" },
            new Dictionary<string, string> { [RowAnnexes.C4Code] = " ", [RowAnnexes.C4Income] = "" },   // rând gol — se elimină
        ]);
        Assert.Empty(e4);
        Assert.Equal("1200.00", Assert.Single(r4)[RowAnnexes.C4Benefit]);
        var a6 = RowAnnexes.Get("VEN12", RowAnnexes.Ven12_6D)!;
        var (r6, e6) = RowAnnexes.Normalize(a6, [new Dictionary<string, string>
            { [RowAnnexes.C6Code] = "6b", [RowAnnexes.C6Law] = "Legea nr.1163/1997 (art.49 lit.b))", [RowAnnexes.C6Tax] = "12000", [RowAnnexes.C6Pct] = "25" }]);
        Assert.Empty(e6);
        Assert.Equal("3000.00", r6[0][RowAnnexes.C6Benefit]);
        Assert.NotEmpty(RowAnnexes.Normalize(a6, [new Dictionary<string, string> { ["coloană străină"] = "1" }]).Errors);
        Assert.NotEmpty(RowAnnexes.Normalize(a6, [new Dictionary<string, string> { [RowAnnexes.C6Tax] = "-5" }]).Errors);

        var annexes = new Dictionary<string, List<Dictionary<string, string>>> { [a4.Name] = r4, [a6.Name] = r6 };
        var v = new Dictionary<string, BoxValue>();
        void S(string c, decimal x) => v[c] = new BoxValue { Code = c, Value = x };
        S("0101", 160000); S("0102", 100000); S("110", 12); S("8D.1.2503", 1);
        RowAnnexes.ApplyTotals("VEN12", v, annexes);
        TaxForms.ApplyFormulas(TaxForms.Ven12, v);
        decimal V(string c) => v.TryGetValue(c, out var b) ? b.Value : 0;
        Assert.Equal((60000m, 10000m, 50000m), (V("0901"), V("0902"), V("090")));
        Assert.Equal((1200m, 3000m), (V("140"), V("130")));
        Assert.Equal(6000m - 3000m, V("150"));                                             // 140 este informativ, nu intră în 150
        Assert.DoesNotContain(RowAnnexes.Check("VEN12", V, annexes), x => x.Blocking);

        // 10D: totalul col.4 = rândul 170; coduri obligatorii
        var a10 = RowAnnexes.Get("VEN12", RowAnnexes.Ven12_10D)!;
        var (r10, _) = RowAnnexes.Normalize(a10, [
            new Dictionary<string, string> { [RowAnnexes.C10Sub] = "001", [RowAnnexes.C10Cuatm] = "0100", [RowAnnexes.C10Tax] = "2000" },
            new Dictionary<string, string> { [RowAnnexes.C10Sub] = "002", [RowAnnexes.C10Cuatm] = "", [RowAnnexes.C10Tax] = "1000" },
        ]);
        Assert.Equal(["1", "2"], r10.Select(r => r[RowAnnexes.C10Nr]));
        annexes[a10.Name] = r10;
        var issues = RowAnnexes.Check("VEN12", V, annexes).ToList();
        Assert.Contains(issues, i => i.Blocking && i.Text.Contains("rândul 2") && i.Text.Contains("localității"));
        Assert.DoesNotContain(issues, i => i.Text.Contains("nu coincide"));               // 3 000 = rândul 170
        r10[0][RowAnnexes.C10Tax] = "2500.00";
        Assert.Contains(RowAnnexes.Check("VEN12", V, annexes), i => i.Blocking && i.Text.Contains("nu coincide"));

        // 4D peste rândul 0901 și 6D peste rândul 120 — blocante
        r4[0][RowAnnexes.C4Income] = "70000.00";
        r6[0][RowAnnexes.C6Pct] = "0";
        RowAnnexes.ApplyTotals("VEN12", v, annexes);
        TaxForms.ApplyFormulas(TaxForms.Ven12, v);
        issues = RowAnnexes.Check("VEN12", V, annexes).ToList();
        Assert.Contains(issues, i => i.Blocking && i.Text.Contains("0901"));
        Assert.Contains(issues, i => i.Blocking && i.Text.Contains("col.4") && i.Text.Contains("6D"));
        // 8D: 2 metode × 4 termene, manuale
        Assert.Equal(8, TaxForms.Ven12.Boxes.Count(b => b.Section == Ven12Annexes.S8D && b.Kind == BoxKind.Manual));
    }

    [Fact]
    public void Ipc21_other_income_sources_totals_control_sum_and_dividends_table()
    {
        var v = new Dictionary<string, BoxValue>();
        void S(string c, decimal x) => v[c] = new BoxValue { Code = c, Value = x };
        S("11.4", 20000); S("11.5", 2000); S("11.6", 1800);
        S("21.4", 1000); S("21.5", 120);                // dobânzi
        S("32.4", 5000);                                // arenda terenurilor agricole — fără col.5
        S("41.4", 3000); S("41.5", 360);                // locațiune
        S("42.4", 10000); S("42.5", 600);               // dividende
        S("54.4", 4000); S("54.5", 240);                // dividende nerezident
        S("T1.1.2024.3", 300000); S("T1.1.2024.4", 100000); S("T1.1.2024.6", 30000);
        TaxForms.ApplyFormulas(TaxForms.Ipc21, v);
        decimal V(string c) => v[c].Value;
        Assert.Equal(43000m, V("61.4"));                // toate col.4, inclusiv codul 32
        Assert.Equal(3320m, V("61.5"));
        Assert.Equal(1800m, V("61.6"));
        Assert.Equal(3320m - 360 - 600, V("CTRL"));     // 61.5 − (41…49, 491)
        Assert.Equal(0.33m, V("T1.1.2024.5"));          // 100 000 / 300 000, două zecimale
        Assert.Equal(9900m, V("T1.1.2024.7"));          // 0,33 × 30 000
        Assert.Equal(0m, V("T1.1.2023.7"));
        Assert.DoesNotContain(TaxForms.Ipc21.Boxes, b => b.Code == "32.5");
        Assert.Equal(20, Ipc21Sources.Rows.Length);
    }

    [Fact]
    public async Task Tva12_ven12_ipc21_generate_validate_and_keep_versions()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var co = b.CompanyId;
        var companies = new CompanyService(t.Db, b.S);
        var company = await companies.GetAsync(co);
        company.IsVatPayer = true; company.VatCode = "1234567"; company.FiscalCode = "1003600000001";
        await companies.SaveAsync(company);
        var cat = new CatalogService(t.Db, b.S);
        var stock = new StockService(t.Db, b.S);
        var tax = new TaxDeclarationService(t.Db, b.S);

        var supplierItem = new CatalogItem { Base = new() { KindCode = "counterparty", Name = "Furnizor test" } };
        supplierItem["fiscal_code"] = "1002600000002";
        var supplier = (await cat.SaveAsync(co, "counterparty", supplierItem)).Base.Id;
        var client = (await b.NewAnalyticAsync("counterparty", "Client fără cod")).Id;   // fără cod fiscal → eroare în anexa TVA LIVR
        var item = (await b.NewAnalyticAsync("item", "Marfa test")).Id;
        var depot = (await b.NewAnalyticAsync("accountable", "Depozit test")).Id;
        StockDocument Doc(string type, DateOnly date, Guid partner, string settle, params StockLine[] l) => new()
        {
            Header = new DocumentHeader { CompanyId = co, DocType = type, DocDate = date }, CounterpartyId = partner, WarehouseId = depot,
            SettlementAccountId = b.A(settle), VatAccountId = b.A("534.4"), Lines = [.. l],
        };
        var receipt = Doc(DocumentTypes.GoodsReceipt, new DateOnly(2026, 5, 4), supplier, "521.1",
            new StockLine { ItemId = item, AccountId = b.A("217.1"), Quantity = 10, Price = 100, VatRate = 20 },
            new StockLine { ItemId = item, AccountId = b.A("217.1"), Quantity = 5, Price = 20, VatRate = 8 });
        receipt.PartnerDocNo = "EAA 000123"; receipt.PartnerDocDate = new DateOnly(2026, 5, 3);
        await stock.SaveAsync(receipt, post: true);
        var sale = Doc(DocumentTypes.SalesInvoice, new DateOnly(2026, 5, 10), client, "221.1",
            new StockLine { ItemId = item, AccountId = b.A("217.1"), RevenueAccountId = b.A("611.2"), CostAccountId = b.A("711.2"), Quantity = 4, Price = 150, VatRate = 20 },
            new StockLine { ItemId = item, AccountId = b.A("217.1"), RevenueAccountId = b.A("611.2"), CostAccountId = b.A("711.2"), Quantity = 1, Price = 50, VatRate = 0, VatExempt = true });
        sale.FiscalInvoiceNo = "EBN 000777";
        await stock.SaveAsync(sale, post: true);

        // ---- TVA12, mai 2026
        var may = await tax.GenerateAsync(co, "TVA12", new DateOnly(2026, 5, 1));
        Assert.Equal((DeclarationStatus.Generated, 1), (may.Status, may.Version));
        Assert.Equal((600m, 120m, 0m, 0m, 50m), (may["1"], may["2"], may["3"], may["4"], may["6"]));
        Assert.Equal((1100m, 208m), (may["14"], may["15"]));   // 1 000 + 100 fără TVA; 200 + 8 TVA
        Assert.Equal(650m, may["12"]);
        Assert.Equal(120m, may["13"]);
        Assert.Equal(208m, may["20"]);
        Assert.Equal((0m, 88m), (may["21"], may["23"]));
        Assert.NotEmpty(may.Boxes["2"].Documents);                                  // „Arată sursa sumei”
        var fact = Assert.Single(may.Annexes["TVA FACT — Lista facturilor fiscale primite"]);
        foreach (var (name, list) in may.Annexes.Where(x => x.Value.Count > 0))
            Assert.Equal(TaxForms.ColumnsOf(name, list).Order(), list[0].Keys.Where(k => !k.StartsWith('@')).Order());
        Assert.Equal(("1002600000002", "EAA", "000123", "03.05.2026", "1100.00", "208.00"),
            (fact["C/f al furnizorului"], fact["Seria"], fact["Numărul"], fact["Data eliberării"], fact["Valoarea fără TVA"], fact["Suma TVA"]));
        Assert.Contains(may.Issues, i => i.Blocking && i.Text.Contains("TVA LIVR") && i.Text.Contains("codul fiscal"));

        // validarea nu trece cu erori blocante; corectăm partenerul și generăm o versiune nouă
        Assert.Equal(DeclarationStatus.Generated, (await tax.ValidateAsync(co, may.Id)).Status);
        var cl = await cat.GetAsync(co, "counterparty", client);
        cl["fiscal_code"] = "1002600000003";
        await cat.SaveAsync(co, "counterparty", cl);
        var may2 = await tax.GenerateAsync(co, "TVA12", new DateOnly(2026, 5, 1));
        Assert.Equal(2, may2.Version);
        Assert.DoesNotContain(may2.Issues, i => i.Blocking);
        // valorile manuale: boxa 24 peste excedent → blocant; apoi corect
        var bad = await tax.SaveManualAsync(co, may2.Id, new Dictionary<string, decimal> { ["24"] = 500 }, null);
        Assert.Contains(bad.Issues, i => i.Blocking && i.Text.Contains("Boxa 24"));
        var ok = await tax.SaveManualAsync(co, may2.Id, new Dictionary<string, decimal> { ["24"] = 0 }, "test");
        await Assert.ThrowsAsync<DomainException>(() => tax.SaveManualAsync(co, may2.Id, new Dictionary<string, decimal> { ["1"] = 1 }, null));   // boxa calculată
        Assert.Equal(DeclarationStatus.Validated, (await tax.ValidateAsync(co, ok.Id)).Status);
        Assert.Equal(DeclarationStatus.Ready, (await tax.SetStatusAsync(co, ok.Id, DeclarationStatus.Ready, null)).Status);
        // „transmisă” cere referința SFS; programul nu transmite nimic
        await Assert.ThrowsAsync<ValidationException>(() => tax.SetStatusAsync(co, ok.Id, DeclarationStatus.Submitted, null));
        var sent = await tax.SetStatusAsync(co, ok.Id, DeclarationStatus.Submitted, "Nr. test 1");
        Assert.Equal(("Nr. test 1", DeclarationStatus.Submitted), (sent.SubmissionRef, sent.Status));
        await Assert.ThrowsAsync<DomainException>(() => tax.SaveManualAsync(co, ok.Id, new Dictionary<string, decimal> { ["24"] = 1 }, null));
        await Assert.ThrowsAsync<DomainException>(() => tax.GenerateAsync(co, "TVA12", new DateOnly(2026, 5, 1)));    // transmisă → doar corectare
        var corr = await tax.GenerateAsync(co, "TVA12", new DateOnly(2026, 5, 1), correction: true);
        Assert.Equal(("correction", 3), (corr.Kind, corr.Version));
        Assert.Equal(DeclarationStatus.Corrected, (await tax.GetAsync(co, ok.Id)).Status);

        // iunie: boxa 19 = boxa 23 din mai
        var jun = await tax.GenerateAsync(co, "TVA12", new DateOnly(2026, 6, 1));
        Assert.Equal(88m, jun["19"]);
        Assert.Equal(88m, jun["23"]);

        // ---- VEN12, anul 2026: venituri 650, cheltuieli = costul mărfii vândute (4 × 100 + 1 × costul mediu)
        var ven = await tax.GenerateAsync(co, "VEN12", new DateOnly(2026, 1, 1));
        Assert.Equal(650m, ven["0101"]);
        Assert.True(ven["0102"] > 0);
        Assert.Equal(ven["0101"] - ven["0102"], ven["010"]);
        Assert.Contains(ven.Issues, i => i.Blocking && i.Text.Contains("110"));
        var ven2 = await tax.SaveManualAsync(co, ven.Id, new Dictionary<string, decimal> { ["110"] = 12 }, null);
        Assert.Equal(decimal.Round(ven2["090"] * 0.12m, 2), ven2["120"]);

        // anexele cu rânduri: 4D → rândurile 0902 / 140, 6D → 130, 10D = rândul 170; se preiau în versiunea următoare
        Assert.Equal(0m, ven2["0902"]);
        var tooBig = await tax.SaveAnnexRowsAsync(co, ven2.Id, RowAnnexes.Ven12_4D,
            [new() { [RowAnnexes.C4Code] = "4c", [RowAnnexes.C4Law] = "Codul fiscal nr.1163/1997, art.51³", [RowAnnexes.C4Income] = "1000000" }], null);
        Assert.Contains(tooBig.Issues, i => i.Blocking && i.Text.Contains("0901"));
        var exempt = Math.Floor(ven2["0901"] / 2);
        var ven3 = await tax.SaveAnnexRowsAsync(co, ven2.Id, RowAnnexes.Ven12_4D,
            [new() { [RowAnnexes.C4Code] = "4c", [RowAnnexes.C4Law] = "Codul fiscal nr.1163/1997, art.51³", [RowAnnexes.C4Income] = exempt.ToString(System.Globalization.CultureInfo.InvariantCulture) }], null);
        Assert.Equal(exempt, ven3["0902"]);
        Assert.Equal(decimal.Round(exempt * 0.12m, 2), ven3["140"]);
        Assert.Equal(ven3["0901"] - exempt, ven3["090"]);
        Assert.DoesNotContain(ven3.Issues, i => i.Blocking && i.Text.Contains("Anexa 4D"));
        ven3 = await tax.SaveAnnexRowsAsync(co, ven3.Id, RowAnnexes.Ven12_6D,
            [new() { [RowAnnexes.C6Code] = "6b", [RowAnnexes.C6Law] = "Codul fiscal nr.1163/1997, art.49 lit.b)", [RowAnnexes.C6Tax] = "10", [RowAnnexes.C6Pct] = "25" }], null);
        Assert.Equal(2.5m, ven3["130"]);
        Assert.Equal(ven3["120"] - 2.5m, ven3["150"]);
        ven3 = await tax.SaveAnnexRowsAsync(co, ven3.Id, RowAnnexes.Ven12_10D,
            [new() { [RowAnnexes.C10Sub] = "S01", [RowAnnexes.C10Cuatm] = "0100", [RowAnnexes.C10Tax] = "1" }], null);
        Assert.Equal("1", ven3.Annexes[RowAnnexes.Ven12_10D][0][RowAnnexes.C10Nr]);
        Assert.Contains(ven3.Issues, i => i.Text.Contains("Anexa 10D"));
        await Assert.ThrowsAsync<ValidationException>(() => tax.SaveAnnexRowsAsync(co, ven3.Id, RowAnnexes.Ven12_6D,
            [new() { [RowAnnexes.C6Code] = "6b", [RowAnnexes.C6Tax] = "zece" }], null));
        await Assert.ThrowsAsync<DomainException>(() => tax.SaveAnnexRowsAsync(co, ven3.Id, "Anexa inexistentă", [], null));
        await Assert.ThrowsAsync<DomainException>(() => tax.SaveManualAsync(co, ven3.Id, new Dictionary<string, decimal> { ["0902"] = 1 }, null));
        var ven4 = await tax.GenerateAsync(co, "VEN12", new DateOnly(2026, 1, 1));
        Assert.Equal((exempt, 2.5m), (ven4["0902"], ven4["130"]));
        Assert.Single(ven4.Annexes[RowAnnexes.Ven12_10D]);

        // ---- IPC21, februarie 2026: din calculul salariului contabilizat
        var pay = new PayrollService(t.Db, b.S);
        await pay.EnsureDefaultsAsync(co);
        var e = new CatalogItem { Base = { KindCode = "employee", Name = "Ana Test" } };
        e["base_salary"] = 10000m; e["hire_date"] = new DateOnly(2025, 1, 1); e["idnp"] = "2000000000001";
        await cat.SaveAsync(co, "employee", e);
        var feb = new DateOnly(2026, 2, 1);
        await pay.SaveAsync(new PayrollDocument
        {
            Header = new DocumentHeader { CompanyId = co, DocType = DocumentTypes.Payroll, DocDate = new DateOnly(2026, 2, 28) },
            Month = feb, Lines = (await pay.FillAsync(co, feb)).ToList(),
        }, post: true);
        var ipc = await tax.GenerateAsync(co, "IPC21", feb);
        var person = Assert.Single(ipc.Annexes["Tabelul nr.2 — persoanele asigurate"]);
        foreach (var dd in new[] { ipc })   // ordinea oficială a coloanelor acoperă exact cheile generate (jsonb nu păstrează ordinea)
            foreach (var (name, list) in dd.Annexes.Where(x => x.Value.Count > 0))
                Assert.Equal(TaxForms.ColumnsOf(name, list).Order(), list[0].Keys.Where(k => !k.StartsWith('@')).Order());
        Assert.Equal(("Ana Test", "2000000000001", "10000.00"), (person["Numele, prenumele"], person["IDNP"], person["Baza de calcul"]));
        Assert.Equal(10000m, ipc["11.4"]);
        Assert.Equal(ipc["11.4"], ipc["61.4"]);
        Assert.True(ipc["11.5"] > 0 && ipc["11.6"] > 0 && ipc["T2.11"] > 0);
        Assert.Contains(ipc.Issues, i => !i.Blocking && i.Text.Contains("CPAS"));
        Assert.DoesNotContain(ipc.Issues, i => i.Blocking);

        // celelalte coduri ale Tabelului nr.1 (manuale) și Tabelul nr.1.1: col.6 preluată din rândul 170 al VEN12 2025
        var ipcBad = await tax.SaveManualAsync(co, ipc.Id, new Dictionary<string, decimal> { ["21.4"] = 100, ["21.5"] = 150, ["42.4"] = 1000, ["42.5"] = 60 }, null);
        Assert.Contains(ipcBad.Issues, i => i.Blocking && i.Text.Contains("codul 21"));
        Assert.Contains(ipcBad.Issues, i => !i.Blocking && i.Text.Contains("Tabelul nr.1.1"));
        Assert.Equal(ipcBad["11.4"] + 1100m, ipcBad["61.4"]);
        Assert.Equal(ipcBad["61.5"] - 60m, ipcBad["CTRL"]);
        await b.PostAsync(new DateOnly(2025, 6, 1), Books.L(b.A("221.1"), b.A("611.2"), 1000));
        var ven25 = await tax.GenerateAsync(co, "VEN12", new DateOnly(2025, 1, 1));
        ven25 = await tax.SaveManualAsync(co, ven25.Id, new Dictionary<string, decimal> { ["110"] = 12 }, null);
        Assert.Equal(120m, ven25["170"]);
        var ipc2 = await tax.GenerateAsync(co, "IPC21", feb);
        Assert.Equal(120m, ipc2["T1.1.2025.6"]);
        Assert.Equal((150m, 1000m), (ipc2["21.5"], ipc2["42.4"]));          // valorile manuale se păstrează în versiunea nouă

        // formularele neimplementate nu se generează (nu se inventează structura)
        var ex = await Assert.ThrowsAsync<DomainException>(() => tax.GenerateAsync(co, "UNIF25", new DateOnly(2026, 1, 1)));
        Assert.Contains("nu apare în lista oficială", ex.Message);

        // calendarul: TVA12 lunar pentru plătitorul de TVA, cu termenul 25 al lunii următoare
        var cal = await tax.CalendarAsync(co, 2026);
        var calMay = cal.Single(r => r.FormCode == "TVA12" && r.PeriodStart == new DateOnly(2026, 5, 1));
        Assert.Equal((new DateOnly(2026, 6, 25), DeclarationStatus.Generated, 3), (calMay.Deadline, calMay.LatestStatus, calMay.LatestVersion));
        Assert.DoesNotContain(cal, r => r.FormCode == "ISAPTI17");   // doar rezidenții parcurilor IT
        Assert.Equal(4, (await tax.ListAsync(co)).Count(x => x.FormCode == "TVA12"));   // mai v1, v2, corectarea v3; iunie v1
    }

    [Fact]
    public void Irm19_deadline_and_classifier_checks_follow_the_instruction()
    {
        // 10 zile lucrătoare de la ziua următoare datei din ordin: vineri 01.05.2026 → vineri 15.05.2026
        Assert.Equal(new DateOnly(2026, 5, 15), Irm19.DeadlineFor(new DateOnly(2026, 5, 1)));
        Assert.Equal(new DateOnly(2026, 3, 16), Irm19.DeadlineFor(new DateOnly(2026, 3, 2)));
        Dictionary<string, string> R(params (string K, string V)[] kv)
        {
            var r = new Dictionary<string, string> { [Irm19.Nr] = "1", [Irm19.Name] = "Test", [Irm19.Idnp] = "2000000000001", [Irm19.Cpas] = "0" };
            foreach (var (k, v) in kv) r[k] = v;
            return r;
        }
        Assert.Empty(Irm19.Check(R((Irm19.Relation, "05"), (Irm19.RelationDate, "02.03.2026"))));
        Assert.Empty(Irm19.Check(R((Irm19.Category, "157"), (Irm19.From, "01.03.2026"), (Irm19.To, "01.03.2029"))));
        Assert.Contains(Irm19.Check(R((Irm19.Relation, "02"), (Irm19.RelationDate, "02.03.2026"))), x => x.Blocking && x.Text.Contains("col.9"));
        Assert.Contains(Irm19.Check(R((Irm19.Relation, "11"), (Irm19.RelationDate, "02.03.2026"))), x => x.Text.Contains("anexa nr.7"));
        Assert.Contains(Irm19.Check(R((Irm19.Relation, "02"), (Irm19.Reason, "999"), (Irm19.RelationDate, "02.03.2026"))), x => x.Text.Contains("anexa nr.8"));
        Assert.Contains(Irm19.Check(R((Irm19.Category, "101"), (Irm19.From, "01.03.2026"), (Irm19.To, "02.03.2026"))), x => x.Text.Contains("157, 158, 165"));
        Assert.Contains(Irm19.Check(R((Irm19.Category, "157"), (Irm19.From, "01.03.2026"))), x => x.Text.Contains("col.6, col.7"));
        Assert.Contains(Irm19.Check(R((Irm19.Relation, "01"), (Irm19.RelationDate, "02.03.2026"), (Irm19.Category, "157"), (Irm19.From, "01.03.2026"), (Irm19.To, "02.03.2026"))),
            x => x.Text.Contains("angajate și eliberate"));
        Assert.Contains(Irm19.Check(R((Irm19.Idnp, ""), (Irm19.Relation, "01"), (Irm19.RelationDate, "02.03.2026"))), x => x.Text.Contains("IDNP"));
    }

    [Fact]
    public async Task Irm19_from_employee_cards_and_manual_entries()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var co = b.CompanyId;
        var companies = new CompanyService(t.Db, b.S);
        var company = await companies.GetAsync(co);
        company.FiscalCode = "1003600000001"; company.Phone = null; company.Email = null;
        await companies.SaveAsync(company);
        var cat = new CatalogService(t.Db, b.S);
        var tax = new TaxDeclarationService(t.Db, b.S);
        async Task<Guid> Emp(string name, string idnp, Action<CatalogItem> set)
        {
            var e = new CatalogItem { Base = { KindCode = "employee", Name = name } };
            e["idnp"] = idnp;
            set(e);
            return (await cat.SaveAsync(co, "employee", e)).Base.Id;
        }
        await Emp("Ion Angajat", "2000000000011", e => { e["hire_date"] = new DateOnly(2026, 3, 2); e["employment_code"] = "05"; });
        await Emp("Maria Eliberată", "2000000000012", e =>
        {
            e["hire_date"] = new DateOnly(2020, 1, 10); e["employment_code"] = "01"; e["dismissal_date"] = new DateOnly(2026, 3, 5); e["dismissal_reason"] = "114";
            e["cpas"] = "1000000000012";
        });
        await Emp("Vasile Militar", "2000000000013", e => { e["hire_date"] = new DateOnly(2021, 5, 1); e["employment_code"] = "06"; e["dismissal_date"] = new DateOnly(2026, 3, 6); });
        var elena = await Emp("Elena Concediu", "2000000000014", e => { e["hire_date"] = new DateOnly(2019, 1, 1); e["employment_code"] = "01"; });
        await Emp("Altcineva", "2000000000015", e => { e["hire_date"] = new DateOnly(2026, 4, 1); e["employment_code"] = "01"; });   // în afara intervalului

        var d = await tax.GenerateAsync(co, "IRM19", new DateOnly(2026, 3, 2), periodEnd: new DateOnly(2026, 3, 6));
        Assert.Equal((new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 6)), (d.PeriodStart, d.PeriodEnd));
        var rows = d.Annexes[Irm19.Annex];
        Assert.Equal(["Ion Angajat", "Maria Eliberată", "Vasile Militar"], rows.Select(r => r[Irm19.Name]));
        Assert.Equal(("1", "05", "02.03.2026", "0", "16.03.2026"), (rows[0][Irm19.Nr], rows[0][Irm19.Relation], rows[0][Irm19.RelationDate], rows[0][Irm19.Cpas], rows[0][Irm19.Deadline]));
        Assert.Equal(("02", "114", "05.03.2026", "1000000000012"), (rows[1][Irm19.Relation], rows[1][Irm19.Reason], rows[1][Irm19.RelationDate], rows[1][Irm19.Cpas]));
        Assert.Equal(("08", ""), (rows[2][Irm19.Relation], rows[2][Irm19.Reason]));   // militar: încetarea = 08; motivul lipsește în fișă
        Assert.Contains(d.Issues, i => i.Blocking && i.Text.Contains("Vasile Militar") && i.Text.Contains("col.9"));
        Assert.Contains(d.Issues, i => i.Blocking && i.Text.Contains("Datele de contact"));
        Assert.Empty(d.Boxes);

        // înscriere manuală: concediu pentru îngrijirea copilului până la 3 ani (categoria 157, anexa nr.9)
        var leave = new Dictionary<string, string>
        {
            [Irm19.Name] = "Elena Concediu", [Irm19.Idnp] = "2000000000014", [Irm19.Cpas] = "0", [Irm19.Category] = "157",
            [Irm19.From] = "03.03.2026", [Irm19.To] = "02.03.2029", [Irm19.EmployeeKey] = elena.ToString(),
        };
        d = await tax.SaveRowsAsync(co, d.Id, [leave], null);
        Assert.Equal(4, d.Annexes[Irm19.Annex].Count);
        var manual = d.Annexes[Irm19.Annex].Single(r => r[Irm19.Name] == "Elena Concediu");
        Assert.Equal(("1", "17.03.2026", "2"), (manual[Irm19.ManualKey], manual[Irm19.Deadline], manual[Irm19.Nr]));   // ordonate după dată
        await Assert.ThrowsAsync<ValidationException>(() => tax.SaveRowsAsync(co, d.Id, [new() { ["Coloană inventată"] = "x" }], null));

        // după completarea fișei și a contactelor: versiune nouă, înscrierea manuală se păstrează, fără erori blocante
        company = await companies.GetAsync(co);
        company.Phone = "022000000"; company.CnasCode = "1234567890"; company.TaxInspectorate = "SFS Centru";
        await companies.SaveAsync(company);
        var vasile = (await cat.ListAsync(co, "employee", false)).Single(e => e.Base.Name == "Vasile Militar");
        vasile["dismissal_reason"] = "116";
        await cat.SaveAsync(co, "employee", vasile);
        var v2 = await tax.GenerateAsync(co, "IRM19", new DateOnly(2026, 3, 2), periodEnd: new DateOnly(2026, 3, 6));
        Assert.Equal(2, v2.Version);
        Assert.Equal(4, v2.Annexes[Irm19.Annex].Count);
        Assert.DoesNotContain(v2.Issues, i => i.Blocking);
        Assert.Equal(DeclarationStatus.Validated, (await tax.ValidateAsync(co, v2.Id)).Status);

        // aceeași înscriere într-o altă informație → avertisment
        var other = await tax.GenerateAsync(co, "IRM19", new DateOnly(2026, 3, 5));
        Assert.Contains(other.Issues, i => !i.Blocking && i.Text.Contains("apare deja"));

        // calendarul: zilele cu evenimente din fișe, termenul de 10 zile lucrătoare, starea ultimei informații care le cuprinde
        var cal = (await tax.CalendarAsync(co, 2026)).Where(r => r.FormCode == "IRM19").ToList();
        Assert.Contains(cal, r => r.PeriodStart == new DateOnly(2026, 3, 2) && r.Deadline == new DateOnly(2026, 3, 16) && r.LatestStatus == DeclarationStatus.Validated);
        Assert.Contains(cal, r => r.PeriodStart == new DateOnly(2026, 4, 1) && r.LatestStatus == null);
    }

    [Fact]
    public void Ials21_exemption_split_and_country_classifier()
    {
        var r = new PayrollRates(12, 9, 24, 29700, 34620, 21780, 9900, 360000);
        // scutirea personală + soț + 2 persoane întreținute: (29700 + 21780 + 2 × 9900) / 12 = 5940,00
        var x = Ials21.Split(5940m, new EmployeeExemptions(true, false, true, 2), r);
        Assert.Equal((2475m, 0m, 1815m, 1650m, true), (x.P, x.M, x.Sm, x.N, x.Exact));
        var y = Ials21.Split(2885m, new EmployeeExemptions(true, true, false, 0), r);   // scutirea majoră: 34620 / 12
        Assert.Equal((0m, 2885m, true), (y.P, y.M, y.Exact));
        var z = Ials21.Split(5000m, new EmployeeExemptions(true, false, false, 0), r);   // fișa nu mai corespunde calculului
        Assert.Equal((5000m, false), (z.P + z.M + z.Sm + z.N, z.Exact));
        Assert.Equal((0m, 0m, true), (Ials21.Split(0, new EmployeeExemptions(true, false, false, 0), r).P, 0m, true));
        Assert.Equal(250, Ials21.CountryCodes.Count);
        Assert.Contains("ROU", Ials21.CountryCodes);
        Assert.Contains("UKR", Ials21.CountryCodes);
        Assert.Equal(new DateOnly(2027, 1, 25), TaxForms.Ials21Form.Deadline(new DateOnly(2026, 12, 31)));
    }

    [Fact]
    public async Task Ials21_from_posted_payroll_of_the_year()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var co = b.CompanyId;
        var companies = new CompanyService(t.Db, b.S);
        var company = await companies.GetAsync(co);
        company.FiscalCode = "1003600000001"; company.Cuatm = "0100"; company.Caem = "6201"; company.TaxInspectorate = "SFS Centru";
        await companies.SaveAsync(company);
        var cat = new CatalogService(t.Db, b.S);
        var tax = new TaxDeclarationService(t.Db, b.S);
        var pay = new PayrollService(t.Db, b.S);
        await pay.EnsureDefaultsAsync(co);
        var ana = new CatalogItem { Base = { KindCode = "employee", Name = "Ana Test" } };
        ana["base_salary"] = 10000m; ana["hire_date"] = new DateOnly(2025, 1, 1); ana["idnp"] = "2000000000001";
        ana["spouse_exemption"] = true; ana["dependents"] = 2m;
        ana = await cat.SaveAsync(co, "employee", ana);
        var ion = new CatalogItem { Base = { KindCode = "employee", Name = "Ion Străin" } };
        ion["base_salary"] = 8000m; ion["hire_date"] = new DateOnly(2025, 1, 1); ion["idnp"] = "2000000000002"; ion["citizenship"] = "ROU";
        await cat.SaveAsync(co, "employee", ion);
        foreach (var month in new[] { new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1) })
            await pay.SaveAsync(new PayrollDocument
            {
                Header = new DocumentHeader { CompanyId = co, DocType = DocumentTypes.Payroll, DocDate = month.AddMonths(1).AddDays(-1) },
                Month = month, Lines = (await pay.FillAsync(co, month)).ToList(),
            }, post: true);

        var d = await tax.GenerateAsync(co, "IALS21", new DateOnly(2026, 1, 1));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), (d.PeriodStart, d.PeriodEnd));
        var rows = d.Annexes[Ials21.Annex];
        Assert.Equal(2, rows.Count);
        var a = rows.Single(r => r[Ials21.Name] == "Ana Test");
        Assert.Equal(("2000000000001", "SAL", "20000.00", ""), (a[Ials21.FiscalCode], a[Ials21.Source], a[Ials21.Income], a[Ials21.Country]));
        Assert.True(decimal.Parse(a[Ials21.Sm], System.Globalization.CultureInfo.InvariantCulture) > 0);
        Assert.True(decimal.Parse(a[Ials21.N], System.Globalization.CultureInfo.InvariantCulture) > 0);
        Assert.Equal("ROU", rows.Single(r => r[Ials21.Name] == "Ion Străin")[Ials21.Country]);
        Assert.Equal((2m, 36000m), (d["NR"], d["T6"]));
        Assert.Equal(d["T8"] + d["T9"] + d["T10"] + d["T11"] + d["T12"], d["T13"]);
        Assert.Equal(d["T16"], d["CTRL"]);
        Assert.True(d["T14"] > 0 && d["T16"] > 0);
        Assert.Contains(d.Issues, i => i.Blocking && i.Text.Contains("col.4"));          // scutirea pentru soț fără codul soțului
        Assert.Contains(d.Issues, i => i.Blocking && i.Text.Contains("persoane întreținute"));
        Assert.DoesNotContain(d.Issues, i => i.Text.Contains("defalcarea"));               // fișa corespunde calculului

        ana["spouse_fiscal_code"] = "2000000000010"; ana["dependents_codes"] = "2000000000011, 2000000000012";
        await cat.SaveAsync(co, "employee", ana);
        var v2 = await tax.GenerateAsync(co, "IALS21", new DateOnly(2026, 6, 1));
        Assert.Equal((2, new DateOnly(2026, 1, 1)), (v2.Version, v2.PeriodStart));
        Assert.Equal("2000000000010", v2.Annexes[Ials21.Annex].Single(r => r[Ials21.Name] == "Ana Test")[Ials21.SpouseCode]);
        Assert.Equal(["2000000000011", "2000000000012"], v2.Annexes[Ials21.DependentsAnnex].Select(r => r[Ials21.DN]));
        Assert.DoesNotContain(v2.Issues, i => i.Blocking);
        var cal = await tax.CalendarAsync(co, 2026);
        Assert.Equal(new DateOnly(2027, 1, 25), cal.Single(r => r.FormCode == "IALS21").Deadline);
        foreach (var (name, list) in v2.Annexes.Where(x => x.Value.Count > 0))
            Assert.Equal(TaxForms.ColumnsOf(name, list).Order(), list[0].Keys.Where(k => !k.StartsWith('@')).Order());
    }

    [Fact]
    public void Iu17_formulas_take_the_maximum_of_the_two_bases()
    {
        var v = new Dictionary<string, BoxValue>();
        void S(string c, decimal x) => v[c] = new BoxValue { Code = c, Value = x };
        S("011.3", 100000); S("012.3", -2000); S("020.3", 2); S("020.4", 15000); S("A2.3", 49000); S("A1.4p", 150000); S("A2.4", 140000);
        TaxForms.ApplyFormulas(TaxForms.Iu17Form, v);
        Assert.Equal(98000m, v["010.3"].Value);
        Assert.Equal(6860m, v["010.6"].Value);          // 98 000 × 7%
        Assert.Equal(9000m, v["020.6"].Value);          // 2 × 15 000 × 30%
        Assert.Equal((9000m, 9000m), (v["030.6"].Value, v["CTRL"].Value));
        Assert.Equal(50m, v["A3.3"].Value);             // 49 000 : 98 000 × 100
        Assert.Equal(148000m, v["A1.4"].Value);
        Assert.Equal(7m, TaxForms.Eval("max(#3,#7)", _ => 0));
        Assert.Equal(0m, TaxForms.Eval("max(#3-#7,0)", _ => 0));
    }

    [Fact]
    public async Task Iu17_from_sales_account_and_employee_cards()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var co = b.CompanyId;
        var companies = new CompanyService(t.Db, b.S);
        var company = await companies.GetAsync(co);
        company.FiscalCode = "1003600000001"; company.TaxRegime = "it_park"; company.Cuatm = "0100"; company.Caem = "6201"; company.TaxInspectorate = "SFS Centru";
        await companies.SaveAsync(company);
        var cat = new CatalogService(t.Db, b.S);
        var tax = new TaxDeclarationService(t.Db, b.S);
        async Task Emp(string name, DateOnly hire, DateOnly? dismiss)
        {
            var e = new CatalogItem { Base = { KindCode = "employee", Name = name } };
            e["hire_date"] = hire; e["dismissal_date"] = dismiss;
            await cat.SaveAsync(co, "employee", e);
        }
        await Emp("Activ 1", new DateOnly(2025, 1, 1), null);
        await Emp("Eliberat în martie", new DateOnly(2025, 1, 1), new DateOnly(2026, 3, 3));   // o zi în martie → se numără
        await Emp("Eliberat în februarie", new DateOnly(2025, 1, 1), new DateOnly(2026, 2, 27));
        await Emp("Angajat în aprilie", new DateOnly(2026, 4, 1), null);
        await b.PostAsync(new DateOnly(2026, 2, 10), Books.L(b.A("221.1"), b.A("611.2"), 50000));
        await b.PostAsync(new DateOnly(2026, 3, 12), Books.L(b.A("221.1"), b.A("611.2"), 100000));

        var feb = await tax.GenerateAsync(co, "IU17", new DateOnly(2026, 2, 1));
        Assert.Contains(feb.Issues, i => i.Blocking && i.Text.Contains("rezidentului parcului"));
        Assert.Contains(feb.Issues, i => i.Blocking && i.Text.Contains("col.4"));
        Assert.Equal((50000m, 3m), (feb["011.3"], feb["020.3"]));
        Assert.NotEmpty(feb.Boxes["011.3"].Documents);
        feb = await tax.SaveManualAsync(co, feb.Id, new Dictionary<string, decimal> { ["020.4"] = 15000, ["012.3"] = 1000, ["A2.3"] = 51000, ["A2.4"] = 51000 }, null);
        Assert.Equal((51000m, 3570m, 13500m, 13500m), (feb["010.3"], feb["010.6"], feb["020.6"], feb["030.6"]));

        company = await companies.GetAsync(co);
        company.ItParkCode = "R-0001";
        await companies.SaveAsync(company);
        var mar = await tax.GenerateAsync(co, "IU17", new DateOnly(2026, 3, 1));
        Assert.Equal((100000m, 2m, 15000m), (mar["011.3"], mar["020.3"], mar["020.4"]));      // salariul mediu preluat din februarie
        Assert.Equal((7000m, 9000m, 9000m, 9000m), (mar["010.6"], mar["020.6"], mar["030.6"], mar["CTRL"]));
        Assert.Equal(151000m, mar["A1.4"]);                                                     // 611 ianuarie–martie + ajustarea din februarie
        Assert.Contains(mar.Issues, i => !i.Blocking && i.Text.Contains("rândul 2"));
        Assert.DoesNotContain(mar.Issues, i => i.Blocking);
        var bad = await tax.SaveManualAsync(co, mar.Id, new Dictionary<string, decimal> { ["020.4"] = 15000, ["012.3"] = 0, ["A2.3"] = 200000, ["A2.4"] = 0 }, null);
        Assert.Contains(bad.Issues, i => i.Blocking && i.Text.Contains("depășește"));
        Assert.Equal(new DateOnly(2026, 4, 25), (await tax.CalendarAsync(co, 2026)).Single(r => r.FormCode == "IU17" && r.PeriodStart.Month == 3).Deadline);
    }

    [Fact]
    public async Task Isapti17_from_posted_payroll_of_the_year()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var co = b.CompanyId;
        var companies = new CompanyService(t.Db, b.S);
        var company = await companies.GetAsync(co);
        company.FiscalCode = "1003600000001"; company.TaxRegime = "it_park"; company.Cuatm = "0100"; company.Caem = "6201"; company.TaxInspectorate = "SFS Centru";
        await companies.SaveAsync(company);
        var cat = new CatalogService(t.Db, b.S);
        var tax = new TaxDeclarationService(t.Db, b.S);
        var pay = new PayrollService(t.Db, b.S);
        await pay.EnsureDefaultsAsync(co);
        var ana = new CatalogItem { Base = { KindCode = "employee", Name = "Ana Test" } };
        ana["base_salary"] = 10000m; ana["hire_date"] = new DateOnly(2025, 1, 1); ana["idnp"] = "2000000000001";
        await cat.SaveAsync(co, "employee", ana);
        var ion = new CatalogItem { Base = { KindCode = "employee", Name = "Ion Fără Cod" } };
        ion["base_salary"] = 8000m; ion["hire_date"] = new DateOnly(2026, 2, 1);
        ion = await cat.SaveAsync(co, "employee", ion);
        foreach (var month in new[] { new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 1) })
            await pay.SaveAsync(new PayrollDocument
            {
                Header = new DocumentHeader { CompanyId = co, DocType = DocumentTypes.Payroll, DocDate = month.AddMonths(1).AddDays(-1) },
                Month = month, Lines = (await pay.FillAsync(co, month)).ToList(),
            }, post: true);

        var d = await tax.GenerateAsync(co, "ISAPTI17", new DateOnly(2026, 4, 1));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), (d.PeriodStart, d.PeriodEnd));
        var rows = d.Annexes[Isapti17.Annex];
        Assert.Equal(2, rows.Count);
        var a = rows.Single(r => r[Isapti17.Name] == "Ana Test");
        Assert.Equal(("2000000000001", "30000.00", "3"), (a[Isapti17.FiscalCode], a[Isapti17.Income], a[Isapti17.Months]));
        Assert.Equal("2", rows.Single(r => r[Isapti17.Name] == "Ion Fără Cod")[Isapti17.Months]);
        Assert.Equal((2m, 46000m, 46000m), (d["NR"], d["T4"], d["CTRL"]));
        Assert.NotEmpty(d.Boxes["T4"].Documents);
        Assert.Contains(d.Issues, i => i.Blocking && i.Text.Contains("rezidentului parcului"));
        Assert.Contains(d.Issues, i => i.Blocking && i.Text.Contains("Ion Fără Cod") && i.Text.Contains("col.2"));
        Assert.Equal(TaxForms.ColumnsOf(Isapti17.Annex, rows).Order(), rows[0].Keys.Where(k => !k.StartsWith('@')).Order());

        company = await companies.GetAsync(co);
        company.ItParkCode = "R-0001";
        await companies.SaveAsync(company);
        ion["idnp"] = "2000000000002";
        await cat.SaveAsync(co, "employee", ion);
        var v2 = await tax.GenerateAsync(co, "ISAPTI17", new DateOnly(2026, 1, 1));
        Assert.Equal(2, v2.Version);
        Assert.DoesNotContain(v2.Issues, i => i.Blocking);
        Assert.Equal(new DateOnly(2027, 3, 25), (await tax.CalendarAsync(co, 2026)).Single(r => r.FormCode == "ISAPTI17").Deadline);
        Assert.Contains(Isapti17.Check(new Dictionary<string, string> { [Isapti17.FiscalCode] = "2000000000001", [Isapti17.Income] = "1.00", [Isapti17.Months] = "13" }),
            x => x.Blocking && x.Text.Contains("col.5"));
    }

    [Fact]
    public async Task Company_duplicate_copies_configuration_not_identity_or_data()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var companies = new CompanyService(t.Db, b.S);
        var src = await companies.GetAsync(b.CompanyId);
        src.FiscalCode = "1003600000009"; src.Cuatm = "0100"; src.Caem = "62.01"; src.TaxRegime = "it_park"; src.Locality = "Chișinău";
        await companies.SaveAsync(src);
        await new CompanySettingService(t.Db, b.S).SetAsync(b.CompanyId, CE.Platform.Companies.CompanySettingKeys.Director, new DateOnly(2026, 1, 1), "Director Test");
        await b.PostAsync(new DateOnly(2026, 3, 1), Books.L(b.A("241.1"), b.A("000"), 100));   // un document în firma sursă

        var dup = await companies.DuplicateAsync(b.CompanyId, "Firmă copie");
        Assert.NotEqual(b.CompanyId, dup.Id);
        Assert.Null(dup.FiscalCode);
        Assert.Equal(("0100", "62.01", "it_park", "Chișinău", true), (dup.Cuatm, dup.Caem, dup.TaxRegime, dup.Locality, dup.IsActive));
        Assert.Equal("Director Test", await new CompanySettingService(t.Db, b.S).GetAsync(dup.Id, CE.Platform.Companies.CompanySettingKeys.Director, new DateOnly(2026, 6, 1)));
        var docs = await new CE.Infrastructure.Accounting.DocumentJournal(t.Db, b.S).ListAsync(dup.Id, new DateOnly(2000, 1, 1), new DateOnly(2030, 1, 1), null);
        Assert.Empty(docs);   // documentele nu se copiază

        dup.IsActive = false;
        await companies.SaveAsync(dup);
        Assert.False((await companies.ListAsync(false)).Single(c => c.Id == dup.Id).IsActive);
        var bad = (await companies.GetAsync(dup.Id));
        bad.Cuatm = "12";
        await Assert.ThrowsAsync<ValidationException>(() => companies.SaveAsync(bad));
    }
}
