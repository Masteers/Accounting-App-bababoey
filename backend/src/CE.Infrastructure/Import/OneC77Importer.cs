using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Db;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Documents;
using Dapper;
using Npgsql;
using NpgsqlTypes;

namespace CE.Infrastructure.Import;

/// <summary>
/// Importă o infobază 1C:Предприятие 7.7 (configurațiile moldovenești „Бухгалтерия”, format DBF) într-o firmă nouă.
/// Sursa se citește exclusiv (FileAccess.Read). Structura se ia din 1Cv7.DD (nomenclatoare și atribute după nume, în toate
/// generațiile); tipurile de subconto se deduc din planul de conturi (aceleași conturi, aceleași poziții) și din potrivirea
/// identificatorilor folosiți în înregistrări. Documentele 1C devin documente „import_1c” contabilizate; la final se reconciliază.
/// </summary>
public sealed class OneC77Importer(Database db, AppSession session) : IImportService
{
    private static readonly Dictionary<string, (long New, long Old)> Consts = new()
    {
        ["name"] = (1869, 12), ["fiscal_code"] = (2665, 13), ["vat_code"] = (3790, 14), ["legal_address"] = (1871, 15),
        ["idno"] = (6260, -1), ["vat_payer"] = (6449, -1),
        // rechizitele complete ale firmei (doar configurația nouă; D-094)
        ["postal_address"] = (1998, -1), ["phone"] = (1872, -1), ["registration_date"] = (2664, -1), ["city"] = (6379, -1), ["country"] = (4782, -1),
        ["cuatm"] = (6055, -1), ["caem"] = (2003, -1), ["cnas"] = (2023, -1), ["legal_form_text"] = (11507, -1),
        ["director_ref"] = (1866, -1), ["director_position"] = (3410, -1), ["chief_accountant"] = (1867, -1), ["cashier"] = (1868, -1),
        ["main_bank_ref"] = (646, -1), ["bank_account_text"] = (5959, -1), ["bank_code_text"] = (5958, -1),
    };

    /// <summary>Forma juridică din denumire (sufixul / prefixul real), apoi din constanta 1C „ОрганизационоПравоваяФорма”.</summary>
    private static (string? Form, string? Conflict) LegalFormOf(string name, string? constant)
    {
        var n = CE.Platform.Matching.NameNormalizer.Basic(name);
        var t = " " + n + " ";
        string? fromName = t.Contains(" SRL ") ? "SRL" : t.Contains(" SA ") ? "SA" : t.EndsWith(" AO ") || t.StartsWith(" AO ") ? "AO"
            : t.EndsWith(" II ") ? "II" : t.Contains(" GT ") ? "GȚ" : t.Contains(" IS ") ? "ÎS" : null;
        var c = CE.Platform.Matching.NameNormalizer.Basic(constant);
        string? fromConst = c.Contains("RASPUNDERE LIMITATA") ? "SRL" : c.Contains("ACTIUNI") ? "SA" : c.Contains("INTREPRINDERE INDIVIDUALA") || c.Contains("INTREPRINDEREA INDIVIDUALA") ? "II"
            : c.Contains("OBSTEASCA") ? "AO" : null;
        if (fromName is not null && fromConst is not null && fromName != fromConst)
            return (fromName, $"Forma juridică din denumire ({fromName}) diferă de constanta 1C „{constant}” ({fromConst}); s-a păstrat cea din denumire.");
        return (fromName ?? fromConst, null);
    }

    /// <summary>ID-urile tipurilor de subconto din configurația 2022 (metadate decodate) — confirmare pentru generația nouă.</summary>
    private static readonly Dictionary<long, string> KnownKinds = new()
    {
        [156] = "counterparty", [6900] = "contract", [1240] = "item", [167] = "material", [148] = "low_value_item", [890] = "fixed_asset",
        [107] = "intangible", [7986] = "land", [309] = "employee", [1120] = "accountable", [1234] = "department", [1124] = "bank_account",
        [3627] = "cost_element", [6398] = "income", [4634] = "tax", [1794] = "fund", [3456] = "shareholder", [6570] = "investment_type",
        [6961] = "formation_year", [6666] = "vat_rate", [9566] = "vehicle", [9565] = "tires_batteries", [10185] = "tires_batteries",
        [5302] = "deferred_expense", [8449] = "strict_form", [6500] = "universal",
    };

    /// <summary>Numele nomenclatoarelor 1C (toate generațiile observate) → tipul nostru de subconto. Prefixe: numele din DD sunt trunchiate.</summary>
    private static readonly (string Prefix, string Kind)[] CatalogKinds =
    [
        ("Контрагенты", "counterparty"), ("Договор", "contract"), ("Номенклатура", "item"), ("Товары", "item"), ("ГотоваяПродукция", "item"),
        ("Материалы", "material"), ("МБП", "low_value_item"), ("ОсновныеСредства", "fixed_asset"), ("НематериальныеАктив", "intangible"),
        ("НематАктивы", "intangible"), ("ЗемельныеУчастки", "land"), ("Земля", "land"), ("Сотрудники", "employee"), ("Подотчетники", "accountable"),
        ("МОЛ", "accountable"), ("Подразделения", "department"), ("Банки", "bank_account"),
        ("ЭлементыЗатрат", "cost_element"), ("Затраты", "cost_element"), ("Доходы", "income"), ("Налоги", "tax"), ("Фонды", "fund"),
        ("Акционеры", "shareholder"), ("ВидыИнвестиций", "investment_type"), ("ГодФормирования", "formation_year"), ("СтавкиНДС", "vat_rate"),
        ("Автомобили", "vehicle"), ("ШиныИАккумуляторы", "tires_batteries"), ("ШиныИАкумуляторы", "tires_batteries"),
        ("ТекущРасхБудущихПериодов", "deferred_expense"), ("РасходыБудущихПериодов", "deferred_expense"),
        ("Склады", "accountable"), ("РасчетныеСчетаФирмы", "bank_account"), ("БланкиСтрОтч", "strict_form"), ("БланкиСтрогойОтчетн", "strict_form"),
    ];

    private static readonly Dictionary<string, string> DocNamesRo = new()
    {
        ["Операция"] = "Operație", ["ОбработкаБанка"] = "Extras bancar", ["ПоступлениеТМЦ"] = "Recepția mărfurilor",
        ["ТовароТрансНакл"] = "Factură", ["ПриходныйОрдер"] = "Dispoziție de încasare", ["РасходныйОрдер"] = "Dispoziție de plată",
        ["НачислениеИзносаОС"] = "Amortizarea mijloacelor fixe", ["ЗакрытиеКвартала"] = "Închiderea perioadei",
        ["КнигаПокупок"] = "Registrul cumpărărilor", ["КнигаПродаж"] = "Registrul vânzărilor", ["ВводВЭкплуатациюМБП"] = "Darea în exploatare OMVSD",
        ["АвансовыйОтчет"] = "Decont de avans", ["ЗарплатаНачисление"] = "Calculul salariului", ["ЗарплатаВыплата"] = "Plata salariului",
        ["НаклНаПеремещение"] = "Transfer", ["СписаниеТМЦ"] = "Casarea stocurilor", ["СчетК_Оплате"] = "Cont de plată",
    };

    private static readonly Dictionary<string, string> CurrencyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LEI"] = "MDL", ["MDL"] = "MDL", ["ЛЕЙ"] = "MDL", ["USD"] = "USD", ["EUR"] = "EUR", ["EURO"] = "EUR", ["ЕВРО"] = "EUR",
        ["RUB"] = "RUB", ["РУБ"] = "RUB", ["RON"] = "RON", ["UAH"] = "UAH",
    };

    private static readonly Lazy<Dictionary<long, string>> KnownDocTypes = new(() =>
    {
        using var s = typeof(OneC77Importer).Assembly.GetManifestResourceStream("OneC77Documents.json")!;
        var d = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(s)!;
        return d.ToDictionary(kv => long.Parse(kv.Key), kv => kv.Value["name"]);
    });

    private const int BatchSize = 400;

    // ------------------------------------------------------------------ citirea sursei

    private sealed class Source
    {
        public required string Folder { get; init; }
        public required DdSchema Dd { get; init; }
        public Dictionary<string, string> Constants { get; } = [];
        public string Lineage { get; set; } = "?";
        public List<Dictionary<string, string>> Journal { get; set; } = [];
        public List<Dictionary<string, string>> Entries { get; set; } = [];
        public List<Dictionary<string, string>> Accounts { get; set; } = [];
        public string? ContentColumn { get; set; }
    }

    private static Source Read(string folder, bool full)
    {
        if (!Directory.Exists(folder)) throw new DomainException($"Folderul nu există: {folder}");
        foreach (var t in new[] { "1SCONST", "1SACCS", "1SENTRY", "1SJOURN" })
            if (!DbfReader.Exists(folder, t))
                throw new DomainException($"Folderul nu pare o infobază 1C 7.7 în format DBF (lipsește {t}.DBF).");
        var src = new Source { Folder = folder, Dd = DdSchema.Load(folder) };
        var chunks = new Dictionary<(long Id, string Date, string Time), SortedList<int, string>>();
        foreach (var r in DbfReader.Open(folder, "1SCONST").Rows())
        {
            if (r["OBJID"] != "0") continue;
            var key = (DbfReader.Base36(r["ID"]), r["DATE"], r["TIME"]);
            if (!chunks.TryGetValue(key, out var parts)) chunks[key] = parts = new();
            parts[int.TryParse(r["PARTNO"], out var p) ? p : 0] = r["VALUE"];
        }
        var latest = chunks.GroupBy(kv => kv.Key.Id)
            .ToDictionary(g => g.Key, g => string.Concat(g.OrderBy(kv => kv.Key.Date + kv.Key.Time, StringComparer.Ordinal).Last().Value.Values).Trim());
        foreach (var gen in new[] { "new", "old" })
            foreach (var (k, ids) in Consts)
            {
                var id = gen == "new" ? ids.New : ids.Old;
                if (id > 0 && latest.TryGetValue(id, out var v) && v.Length > 0 && !src.Constants.ContainsKey(k))
                {
                    src.Constants[k] = v;
                    if (src.Lineage == "?") src.Lineage = gen;
                }
            }
        src.Journal = DbfReader.Open(folder, "1SJOURN").Rows().ToList();
        src.Entries = DbfReader.Open(folder, "1SENTRY").Rows().ToList();
        src.ContentColumn = src.Dd.Column("1SENTRY", "СодержаниеПроводки", "СодержаниеПроводк");
        if (full) src.Accounts = DbfReader.Open(folder, "1SACCS").Rows().ToList();
        return src;
    }

    private static string? Digits(string? s, int max)
    {
        var t = s?.Trim();
        return !string.IsNullOrEmpty(t) && t.Length <= max && t.All(char.IsAsciiDigit) ? t : null;
    }

    private static string CompanyFiscal(Source s) =>
        Digits(s.Constants.GetValueOrDefault("idno"), 13) is { Length: 13 } idno ? idno : Digits(s.Constants.GetValueOrDefault("fiscal_code"), 13) ?? "";

    public async Task<ImportPreview> PreviewAsync(string folder, CancellationToken ct = default)
    {
        session.Demand(Permissions.Import);
        var s = await Task.Run(() => Read(folder, full: false), ct);
        var dates = s.Entries.Select(e => DbfReader.Date(e["DATE"])).OfType<DateOnly>().ToList();
        var fiscal = CompanyFiscal(s);
        await using var c = await db.OpenAsync(ct);
        var existing = fiscal.Length == 0 ? null : await c.ExecuteScalarAsync<Guid?>(
            "select id from core.company where fiscal_code=@fiscal and not is_marked_deleted", new { fiscal });
        return new ImportPreview(folder, s.Constants.GetValueOrDefault("name") ?? Path.GetFileName(folder), fiscal.Length == 0 ? null : fiscal,
            Digits(s.Constants.GetValueOrDefault("vat_code"), 13), s.Lineage, s.Journal.Count,
            s.Entries.Select(e => e["DOCID"]).Distinct().Count(), s.Entries.Count,
            dates.Count == 0 ? null : dates.Min(), dates.Count == 0 ? null : dates.Max(), existing);
    }

    // ------------------------------------------------------------------ starea importului

    private sealed record Resolved(string Kind, string? Table);

    private sealed class State
    {
        public Guid CompanyId;
        public readonly Dictionary<string, Account> AccountBy1CId = [];
        public Dictionary<string, Account> AccountByCode = [];
        public readonly Dictionary<long, Resolved> Kinds = [];
        public readonly Dictionary<(string Kind, string Table, string Id), Guid> Analytics = [];
        public readonly Dictionary<string, string> Currencies = [];
        public readonly List<string> Warnings = [];
        public readonly HashSet<string> WarnedOnce = [];
        public int AnalyticCount;
        /// <summary>Elementele marcate pentru ștergere în 1C: se marchează după scrierea documentelor.</summary>
        public readonly List<Guid> MarkedIn1C = [];
        public bool SourceChart;   // generațiile vechi: planul de conturi se construiește din 1SACCS
        public Dictionary<string, (string? NameRu, string?[] Subconto)> Template = [];

        public void Warn(string w) { if (Warnings.Count < 500) Warnings.Add(w); }
        public void WarnOnce(string key, string w) { if (WarnedOnce.Add(key)) Warn(w); }
    }

    public Task<ImportReport> ImportAsync(string folder, IProgress<string>? progress = null, CancellationToken ct = default) =>
        ImportAsync(folder, new ImportOptions(), progress, ct);

    public async Task<ImportReport> ImportAsync(string folder, ImportOptions options, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        session.Demand(Permissions.Import);
        session.Demand(Permissions.PostDocuments);
        var user = session.RequireUser();
        var sw = Stopwatch.StartNew();
        progress?.Report("Citirea infobazei 1C…");
        var src = await Task.Run(() => Read(folder, full: true), ct);
        var st = new State();
        var name = src.Constants.GetValueOrDefault("name")?.Trim();
        var fiscal = CompanyFiscal(src);
        var archive = options.ArchiveOfFiscalCode is { Length: > 0 } ? await ArchiveTargetAsync(src, options.ArchiveOfFiscalCode, fiscal, st, ct) : null;
        if (archive is not null) (name, fiscal) = (archive.Name, archive.FiscalCode);
        if (string.IsNullOrEmpty(name)) throw new DomainException("Denumirea firmei nu a fost găsită în constantele 1C.");

        // 1. firma, planul de conturi, tipurile de subconto
        progress?.Report("Firma, planul de conturi și analitica…");
        await db.InTransactionAsync(async (c, tx) =>
        {
            // o firmă creată doar cu rechizitele (fără documente și înregistrări — de ex. din fișa firmei) nu blochează importul:
            // se marchează pentru ștergere și se înlocuiește cu firma importată; rechizitele se pot aplica din nou după import
            if (archive is null && fiscal.Length > 0)
            {
                var empty = await c.QueryAsync<Guid>("""
                    select co.id from core.company co
                     where co.fiscal_code=@fiscal and not co.is_marked_deleted
                       and not exists(select 1 from doc.document d where d.company_id=co.id)
                       and not exists(select 1 from acc.entry e where e.company_id=co.id)
                    """, new { fiscal }, tx);
                foreach (var id in empty)
                {
                    await c.ExecuteAsync("update core.company set is_marked_deleted=true, updated_at=now(), updated_by=@uid, row_version=row_version+1 where id=@id",
                        new { id, uid = user.Id }, tx);
                    await Audit.WriteAsync(c, tx, user.Id, id, "mark_deleted", "company", id.ToString(), null,
                        new { reason = "înlocuită de importul 1C (firmă fără documente)" }, session.ClientInfo);
                    progress?.Report("Firma existentă fără documente, cu același cod fiscal, a fost marcată pentru ștergere și se înlocuiește cu cea din 1C.");
                }
            }
            if (archive is null && fiscal.Length > 0 && await c.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from core.company where fiscal_code=@fiscal and not is_marked_deleted and archive_of is null)", new { fiscal }, tx))
                throw new DomainException($"Există deja o firmă activă cu codul fiscal {fiscal}. Pentru reimport, marcați-o mai întâi pentru ștergere.");
            string? K(string key) => src.Constants.GetValueOrDefault(key) is { Length: > 0 } v ? v.Trim() : null;
            var company = new Company
            {
                Name = archive?.ArchiveName ?? name, FullName = archive?.ArchiveName ?? name, FiscalCode = fiscal.Length > 0 ? fiscal : null,
                VatCode = Digits(src.Constants.GetValueOrDefault("vat_code"), 13) ?? archive?.VatCode, LegalAddress = src.Constants.GetValueOrDefault("legal_address"),
                PostalAddress = K("postal_address"), Phone = K("phone"), Locality = K("city"), Caem = K("caem"), CnasCode = K("cnas"),
                Cuatm = K("cuatm") is { Length: 4 } cu && cu.All(char.IsAsciiDigit) ? cu : null,
                RegistrationDate = DbfReader.Date(K("registration_date") ?? "") is { } rd && rd <= DateOnly.FromDateTime(DateTime.Today) ? rd : null,
            };
            if (K("country") is { } country && !CE.Platform.Matching.NameNormalizer.Basic(country).StartsWith("MOLDOVA"))
                st.Warn($"Constanta „țara” din 1C este „{country}”; firma a rămas cu țara MD — verificați.");
            if (K("cuatm") is { } badCuatm && company.Cuatm is null) st.Warn($"Codul CUATM din 1C „{badCuatm}” nu are 4 cifre și a fost omis.");
            company.IsVatPayer = company.VatCode is not null;
            if (archive is null && K("vat_payer") == "1" && company.VatCode is null)
                st.Warn("1C indică firma ca plătitor de TVA, dar codul TVA lipsește: firma s-a creat ca neplătitor — completați codul TVA în fișa firmei.");
            if (K("vat_payer") == "0" && company.VatCode is not null)
                st.Warn($"1C indică firma ca neplătitor de TVA, dar are codul TVA {company.VatCode}: firma s-a creat ca plătitor — verificați.");
            // forma juridică doar dacă baza 1C are un IDNO complet (bazele vechi pot avea codul fiscal de 7 cifre)
            var (form, formConflict) = LegalFormOf(name, K("legal_form_text"));
            if (form is not null && (company.FiscalCode is null || FiscalCodes.IsThirteenDigits(company.FiscalCode))) company.LegalForm = form;
            if (formConflict is not null) st.Warn(formConflict);
            if (company.FiscalCode is { Length: 13 } fc13 && fc13[0] is '0' or '2' && FiscalCodes.RequiresIdno(company.LegalForm))
                st.Warn($"Codul fiscal {fc13} începe cu {fc13[0]} (formă de IDNP al unei persoane fizice), dar firma este {company.LegalForm}: verificați IDNO-ul în certificatul de înregistrare.");
            if (FiscalCodes.CheckDigitWarning(company.FiscalCode) is { } cdw) st.Warn(cdw);
            company.EnsureValid();
            st.CompanyId = company.Id = Ids.New();
            await c.ExecuteAsync("""
                insert into core.company (id, name, full_name, legal_form, fiscal_code, vat_code, is_vat_payer, legal_address, created_by, external_ref,
                       postal_address, phone, locality, cuatm, caem, cnas_code, registration_date, archive_of)
                values (@Id, @Name, @FullName, @LegalForm, @FiscalCode, @VatCode, @IsVatPayer, @LegalAddress, @uid, @ext,
                       @PostalAddress, @Phone, @Locality, @Cuatm, @Caem, @CnasCode, @RegistrationDate, @archiveOf)
                """, new { archiveOf = archive?.Id, company.Id, company.Name, company.FullName, company.LegalForm, company.FiscalCode, company.VatCode,
                           company.IsVatPayer, company.LegalAddress, uid = user.Id, ext = "1C77:" + Path.GetFullPath(folder),
                           company.PostalAddress, company.Phone, company.Locality, company.Cuatm, company.Caem, company.CnasCode, company.RegistrationDate }, tx);
            if (!user.IsAdmin)
                await c.ExecuteAsync("insert into core.user_company values (@u, @c)", new { u = user.Id, c = company.Id }, tx);
            // generația nouă (configurația 2022) are exact planul RM din șablon; cele vechi au alt plan → se preia din sursă
            st.SourceChart = src.Lineage != "new";
            st.Template = (await c.QueryAsync<(string Code, string? NameRu, string? Sc1, string? Sc2, string? Sc3)>(
                    "select code, name_ru, sc1, sc2, sc3 from acc.chart_template", transaction: tx))
                .ToDictionary(x => x.Code, x => (x.NameRu, new[] { x.Sc1, x.Sc2, x.Sc3 }));
            if (!st.SourceChart)
            {
                await c.ExecuteAsync("select acc.copy_chart_template(@Id)", company, tx);
                st.AccountByCode = (await ChartService.LoadAsync(c, tx, company.Id)).ToDictionary(a => a.Code);
            }
            else st.Warn("Configurație veche: planul de conturi a fost preluat integral din 1C (coduri și denumiri ca în sursă, în limba rusă); " +
                         "rapoartele și modulele care folosesc conturile standard RM (TVA 534.4, salarii 531.1 etc.) pot necesita conturile corespunzătoare.");
            ResolveKinds(src, st);
            await ImportAccountsAsync(c, tx, src, st);
            await Audit.WriteAsync(c, tx, user.Id, company.Id, "import_1c_company", "company", company.Id.ToString(), null,
                new { folder, name = company.Name, fiscal, lineage = src.Lineage, archive_of = archive?.Id }, session.ClientInfo);
        }, ct);

        // 2. valute și nomenclatoare
        progress?.Report("Nomenclatoarele…");
        ImportCurrencies(src, st);
        await db.InTransactionAsync(async (c, tx) => await ImportCatalogsAsync(c, tx, src, st), ct);
        await db.InTransactionAsync(async (c, tx) => await ImportResponsibleAsync(c, tx, src, st, user.Id), ct);

        // 3. documentele
        var journal = src.Journal.GroupBy(j => j["IDDOC"]).ToDictionary(g => g.Key, g => g.First());
        var docNames = src.Dd.Documents;
        var docs = new List<PendingDoc>();
        var opening = new Dictionary<(Guid Acc, Guid? S1, Guid? S2, Guid? S3, string? Cur), (decimal Amt, decimal Qty, decimal Cur)>();
        var usedNumbers = new HashSet<(int, string)>();
        foreach (var g in src.Entries.GroupBy(e => e["DOCID"]).OrderBy(g => g.First()["DATE"]).ThenBy(g => g.First()["TIME"]))
        {
            var j = journal.GetValueOrDefault(g.Key);
            var date = DbfReader.Date(g.First()["DATE"]) ?? throw new DomainException($"Document 1C {g.Key}: dată lipsă.");
            var typeId = j is null ? -1 : DbfReader.Base36(j["IDDOCDEF"]);
            var tName = docNames.GetValueOrDefault(typeId) ?? KnownDocTypes.Value.GetValueOrDefault(typeId) ?? $"tip {typeId}";
            var typeRo = DocNamesRo.GetValueOrDefault(tName, tName);
            var no = (j?.GetValueOrDefault("DOCNO") ?? g.Key).Trim();
            var lines = g.OrderBy(e => int.TryParse(e.GetValueOrDefault("NUMBER"), out var n) ? n : 0).ThenBy(e => e.GetValueOrDefault("CORNO"))
                .Select(e => ToLine(e, src, st, $"{typeRo} nr. {no} din {date:dd.MM.yyyy}")).OfType<EntryLine>().ToList();
            if (options.OpeningDate is { } od && date < od)
            {
                foreach (var l in lines) AddOpening(opening, l, st);
                continue;
            }
            if (lines.Count == 0) { st.Warn($"{typeRo} nr. {no} din {date:dd.MM.yyyy}: nicio înregistrare utilizabilă."); continue; }
            var number = no;
            for (var k = 2; !usedNumbers.Add((date.Year, number)); k++) number = $"{no}/{k}";
            docs.Add(new PendingDoc(Ids.New(), date, number, $"1C: {typeRo} nr. {no}" + (j?.GetValueOrDefault("SP3862") is { Length: > 0 } a ? $" (autor: {a})" : ""),
                "1C77:DOC:" + g.Key, tName, lines));
        }
        if (options.OpeningDate is { } openDate)
        {
            var openLines = OpeningLines(opening, st);
            if (openLines.Count > 0)
                docs.Insert(0, new PendingDoc(Ids.New(), openDate.AddDays(-1), "SOLD-INITIAL", $"Solduri inițiale la {openDate.AddDays(-1):dd.MM.yyyy} (import 1C 7.7)",
                    "1C77:OPENING:" + openDate.ToString("yyyyMMdd"), "Solduri inițiale", openLines));
        }

        var (posted, entries, failed) = await PostDocumentsAsync(docs, st, user.Id, progress, ct);
        if (st.MarkedIn1C.Count > 0)
            await db.InTransactionAsync(async (c, tx) =>
            {
                await c.ExecuteAsync("update ref.analytic set is_marked_deleted=true where id = any(@ids)", new { ids = st.MarkedIn1C.ToArray() }, tx);
                var used = await c.QueryAsync<(string Name, long Docs)>("""
                    select a.name, count(distinct e.document_id) from ref.analytic a
                      join acc.entry e on e.company_id=@co and a.id in (e.dt_sc1, e.dt_sc2, e.dt_sc3, e.ct_sc1, e.ct_sc2, e.ct_sc3)
                     where a.id = any(@ids) group by a.name order by 2 desc
                    """, new { co = st.CompanyId, ids = st.MarkedIn1C.ToArray() }, tx);
                foreach (var (n, d) in used)
                    st.Warn($"„{n}” este marcat pentru ștergere în 1C, dar este folosit în {d} documente contabilizate: documentele s-au importat, elementul rămâne marcat (nu se poate șterge cât timp e folosit).");
            }, ct);

        // 4. rulajele (reconstruite o singură dată din înregistrări) și reconcilierea
        progress?.Report("Rulajele și reconcilierea…");
        await db.InTransactionAsync(async (c, tx) =>
        {
            await c.ExecuteAsync(PostingService.ExpectedTurnoverSql, new { companyId = st.CompanyId }, tx);
            await c.ExecuteAsync("""
                delete from acc.turnover where company_id=@co;
                insert into acc.turnover (company_id, account_id, period, sc1, sc2, sc3, currency_code, dt, ct, qty_dt, qty_ct, cur_dt, cur_ct)
                select company_id, account_id, period, sc1, sc2, sc3, currency_code, dt, ct, qty_dt, qty_ct, cur_dt, cur_ct from expected_turnover;
                """, new { co = st.CompanyId }, tx);
        }, ct);
        var recon = await ReconcileAsync(src, st, options.OpeningDate is not null);
        if (archive is not null) await CloseArchiveAsync(st, user.Id, progress, ct);
        await db.InTransactionAsync(async (c, tx) =>
            await Audit.WriteAsync(c, tx, user.Id, st.CompanyId, "import_1c", "company", st.CompanyId.ToString(), null,
                new { folder, posted, entries, failed, warnings = st.Warnings.Count, opening = options.OpeningDate?.ToString("yyyy-MM-dd"), reconciled = recon.All(r => r.Ok) },
                session.ClientInfo), ct);
        progress?.Report("Gata.");
        return new ImportReport(st.CompanyId, archive?.ArchiveName ?? name, st.AccountBy1CId.Count, st.AnalyticCount, posted, entries, failed, st.Warnings, recon, sw.Elapsed);
    }

    private sealed record ArchiveTarget(Guid Id, string Name, string FiscalCode, string? VatCode, string ArchiveName);

    /// <summary>
    /// Firma activă a cărei arhivă este baza (D-095). Baza veche poate să nu aibă constantele firmei (nume, cod fiscal);
    /// dacă le are, codul fiscal trebuie să fie același — altfel importul se refuză (nu se leagă două firme diferite).
    /// </summary>
    private async Task<ArchiveTarget> ArchiveTargetAsync(Source src, string archiveOf, string sourceFiscal, State st, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var t = await c.QuerySingleOrDefaultAsync<(Guid Id, string Name, string FiscalCode, string? VatCode)>(
            "select id, name, fiscal_code, vat_code from core.company where fiscal_code=@archiveOf and not is_marked_deleted and archive_of is null",
            new { archiveOf });
        if (t.Id == Guid.Empty) throw new DomainException($"Nu există o firmă activă cu codul fiscal {archiveOf} căreia să i se atașeze arhiva.");
        if (sourceFiscal.Length > 0 && sourceFiscal != t.FiscalCode)
            throw new DomainException($"Baza 1C are codul fiscal {sourceFiscal}, diferit de al firmei {t.Name.Trim()} ({t.FiscalCode}): nu este aceeași firmă.");
        if (sourceFiscal.Length == 0)
            st.Warn($"Baza 1C nu are codul fiscal în constante; a fost atașată ca arhivă a firmei {t.Name.Trim()} la cererea utilizatorului — verificați că este aceeași firmă.");
        var srcName = src.Constants.GetValueOrDefault("name")?.Trim();
        if (srcName is { Length: > 0 } && !string.Equals(srcName, t.Name.Trim(), StringComparison.OrdinalIgnoreCase))
            st.Warn($"Denumirea din baza veche este „{srcName}”, firma activă este „{t.Name.Trim()}”.");
        var years = src.Entries.Select(e => DbfReader.Date(e["DATE"])).OfType<DateOnly>().Select(d => d.Year).ToList();
        if (years.Count == 0) throw new DomainException("Baza 1C nu are înregistrări contabile: nu este nimic de arhivat.");
        var (from, to) = (years.Min(), years.Max());
        return new ArchiveTarget(t.Id, t.Name.Trim(), t.FiscalCode, t.VatCode,
            $"{t.Name.Trim()} — arhivă 1C {(from == to ? from.ToString() : $"{from}–{to}")}");
    }

    /// <summary>Firma-arhivă se închide până la luna ultimului document: documentele importate nu se mai pot modifica (redeschiderea rămâne a contabilului-șef).</summary>
    private async Task CloseArchiveAsync(State st, Guid userId, IProgress<string>? progress, CancellationToken ct) =>
        await db.InTransactionAsync(async (c, tx) =>
        {
            var last = await c.ExecuteScalarAsync<DateOnly?>(
                "select date_trunc('month', max(doc_date))::date from doc.document where company_id=@co", new { co = st.CompanyId }, tx);
            if (last is null) return;
            await c.ExecuteAsync("""
                insert into core.accounting_period (company_id, period, status, changed_by) values (@co, @last, 'closed', @userId)
                on conflict (company_id, period) do update set status='closed', changed_at=now(), changed_by=excluded.changed_by
                """, new { co = st.CompanyId, last, userId }, tx);
            await Audit.WriteAsync(c, tx, userId, st.CompanyId, "close_period", "accounting_period", last.Value.ToString("yyyy-MM"),
                null, new { closed_through = last.Value.ToString("yyyy-MM"), reason = "firmă-arhivă (import 1C)" }, session.ClientInfo);
            progress?.Report($"Firma-arhivă a fost închisă până la {last:MM.yyyy} inclusiv.");
        }, ct);

    /// <summary>
    /// Persoanele responsabile (conducător, contabil-șef, casier) ca setări ale firmei, valabile de la data înregistrării;
    /// contul bancar principal (constanta „ОсновнойБанк”) se raportează — el este deja în nomenclatorul conturilor bancare (D-094).
    /// </summary>
    private async Task ImportResponsibleAsync(NpgsqlConnection c, NpgsqlTransaction tx, Source src, State st, Guid userId)
    {
        string? K(string key) => src.Constants.GetValueOrDefault(key) is { Length: > 0 } v ? v.Trim() : null;
        Guid? Ref(string? id, params string[] kinds) => id is null ? null
            : st.Analytics.Where(kv => kinds.Contains(kv.Key.Kind) && kv.Key.Id.Trim() == id).Select(kv => (Guid?)kv.Value).FirstOrDefault();
        var from = await c.ExecuteScalarAsync<DateOnly?>("select registration_date from core.company where id=@id", new { id = st.CompanyId }, tx)
                   ?? new DateOnly(2000, 1, 1);
        var director = Ref(K("director_ref"), "accountable", "employee") is { } dId
            ? await c.ExecuteScalarAsync<string?>("select name from ref.analytic where id=@dId", new { dId }, tx) : null;
        if (K("director_ref") is { } dr && director is null) st.Warn($"Conducătorul firmei (constanta 1C, element „{dr}” din Подотчетники) nu a fost găsit în nomenclatoare.");
        foreach (var (key, value) in new[] { (CompanySettingKeys.Director, director), (CompanySettingKeys.ChiefAccountant, K("chief_accountant")), (CompanySettingKeys.Cashier, K("cashier")) })
            if (value is { Length: > 0 })
                await c.ExecuteAsync("""
                    insert into core.company_setting (company_id, key, valid_from, value, changed_by) values (@co, @key, @from, @json::jsonb, @uid)
                    on conflict (company_id, key, valid_from) do nothing
                    """, new { co = st.CompanyId, key, from, json = System.Text.Json.JsonSerializer.Serialize(value.Trim()), uid = userId }, tx);
        if (Ref(K("main_bank_ref"), "bank_account") is { } bankId)
        {
            var iban = await c.ExecuteScalarAsync<string?>("select iban from ref.bank_account where id=@bankId", new { bankId }, tx);
            if (iban is null) st.Warn("Contul bancar principal al firmei (constanta 1C „ОсновнойБанк”) nu are IBAN în 1C.");
        }
        else if (K("bank_account_text") is { } acc)
            st.Warn($"Contul bancar principal din constantele 1C: „{acc}” (fără element în nomenclatorul conturilor) — verificați în Nomenclatoare → Conturi bancare.");
    }

    private sealed record PendingDoc(Guid Id, DateOnly Date, string Number, string Comment, string ExternalRef, string SourceType, List<EntryLine> Lines);

    // ------------------------------------------------------------------ tipurile de subconto (fără metadatele 1C)

    private static string NormalizeCode(string schkod) => string.Join('.', schkod.Trim().TrimEnd('.').Split('.').Select(p => p.Trim()));

    /// <summary>
    /// Tipul fiecărui subconto 1C: (1) ID-urile cunoscute ale configurației 2022; altfel (2) votul conturilor: același cod de cont și
    /// aceeași poziție în planul nostru. Nomenclatorul (tabelul SCnnn): după numele din DD și după potrivirea ID-urilor din înregistrări.
    /// </summary>
    private static void ResolveKinds(Source src, State st)
    {
        var votes = new Dictionary<long, Dictionary<string, int>>();
        var weak = new Dictionary<long, Dictionary<string, int>>();   // același cod și poziție în planul standard, fără verificarea denumirii
        foreach (var r in src.Accounts)
        {
            var code = NormalizeCode(r["SCHKOD"]);
            if (st.Template.TryGetValue(code, out var wt))
                for (var i = 0; i < 3; i++)
                    if (DbfReader.Base36(r.GetValueOrDefault("SC" + i) ?? "0") is > 0 and var wk && wt.Subconto[i] is { } wkind)
                    {
                        if (!weak.TryGetValue(wk, out var wv)) weak[wk] = wv = [];
                        wv[wkind] = wv.GetValueOrDefault(wkind) + 1;
                    }
            // votul planului standard e valabil doar dacă e același cont: același cod și (la configurațiile vechi) aceeași denumire
            string?[]? tpl = st.Template.TryGetValue(code, out var t) && (!st.SourceChart || SameName(t.NameRu, r["SCHIM"])) ? t.Subconto : null;
            for (var i = 0; i < 3; i++)
            {
                var kid = DbfReader.Base36(r.GetValueOrDefault("SC" + i) ?? "0");
                if (kid <= 0) continue;
                if (!votes.TryGetValue(kid, out var v)) votes[kid] = v = [];
                if (KnownKinds.TryGetValue(kid, out var known) && src.Lineage == "new") v[known] = 1000;
                else if (tpl?[i] is { } k) v[k] = v.GetValueOrDefault(k) + 1;
            }
        }
        // ID-urile valorilor folosite în înregistrări, pe tip
        var used = new Dictionary<long, HashSet<string>>();
        foreach (var e in src.Entries)
            foreach (var p in new[] { "DT", "KT" })
                for (var i = 0; i < 3; i++)
                {
                    var kid = DbfReader.Base36(e.GetValueOrDefault($"V{p}SC{i}") ?? "0");
                    var val = e.GetValueOrDefault($"{p}SC{i}") ?? "";
                    if (kid <= 0 || val.Length == 0 || val == "0") continue;
                    if (!used.TryGetValue(kid, out var set)) used[kid] = set = [];
                    set.Add(val);
                }
        foreach (var kid in used.Keys.Where(k => !votes.ContainsKey(k))) votes[kid] = [];

        var catalogs = src.Dd.Catalogs.ToList();
        var idCache = new Dictionary<string, HashSet<string>>();
        HashSet<string> Ids(string table)
        {
            if (idCache.TryGetValue(table, out var s)) return s;
            return idCache[table] = DbfReader.Exists(src.Folder, table)
                ? DbfReader.Open(src.Folder, table).Rows().Select(r => r.GetValueOrDefault("ID") ?? "").ToHashSet() : [];
        }
        // numele din DD sunt trunchiate la ~30 de caractere: potrivire în ambele sensuri pentru numele lungi
        string? KindOfCatalog(string name) => CatalogKinds.FirstOrDefault(x =>
            (name.StartsWith(x.Prefix, StringComparison.Ordinal) || (name.Length >= 12 && x.Prefix.StartsWith(name, StringComparison.Ordinal)))
            && !(x.Prefix == "Подотчетники" && name.Contains('_'))).Kind;

        if (st.SourceChart)
        {
            // configurațiile vechi (fără metadate): cel mai mic nomenclator care conține toate ID-urile folosite;
            // tipul nostru = după numele nomenclatorului, altfel tipul generic „other”. Fiecare asociere se raportează.
            var taken = new HashSet<string>();
            // întâi tipurile cu indiciu din planul standard, apoi celelalte; la egalitate se preferă nomenclatoarele încă neatribuite
            foreach (var (kid, ids) in used.OrderByDescending(u => votes.GetValueOrDefault(u.Key)?.Count > 0 || weak.ContainsKey(u.Key)).ThenBy(u => u.Key))
            {
                var vote = votes.GetValueOrDefault(kid) is { Count: > 0 } vv ? vv.MaxBy(x => x.Value).Key : null;
                var weakVote = weak.GetValueOrDefault(kid) is { Count: > 0 } wv2 ? wv2.MaxBy(x => x.Value).Key : null;
                var containing = catalogs.Where(c => ids.All(Ids(c.Table).Contains))
                    .OrderBy(c => Ids(c.Table).Count).ThenByDescending(c => KindOfCatalog(c.Catalog) == vote)
                    .ThenByDescending(c => KindOfCatalog(c.Catalog) == weakVote).ThenBy(c => taken.Contains(c.Table)).ToList();
                if (containing.Count == 0)
                {
                    st.WarnOnce("kind:" + kid, $"Tipul de subconto 1C {kid}: niciun nomenclator nu conține toate valorile folosite; valorile se omit.");
                    continue;
                }
                var best = containing.FirstOrDefault(c => vote is not null && KindOfCatalog(c.Catalog) == vote && Ids(c.Table).Count <= Ids(containing[0].Table).Count * 3);
                best = best.Table is null ? containing[0] : best;
                var kind = KindOfCatalog(best.Catalog) ?? "other";
                st.Kinds[kid] = new Resolved(kind, best.Table);
                taken.Add(best.Table);
                var accs = string.Join(", ", src.Accounts.Where(a => Enumerable.Range(0, 3).Any(i => DbfReader.Base36(a.GetValueOrDefault("SC" + i) ?? "0") == kid))
                    .Select(a => NormalizeCode(a["SCHKOD"])).Take(4));
                st.Warn($"Identificare automată (de verificat): subconto 1C {kid} pe conturile {accs} → nomenclatorul „{best.Catalog}” ({best.Table}), tip „{kind}”.");
            }
            return;
        }

        foreach (var (kid, v) in votes)
        {
            var kind = v.Count == 0 ? null : v.MaxBy(x => x.Value).Key;
            var ids = used.GetValueOrDefault(kid) ?? [];
            if (kind is null && ids.Count == 0) continue;
            // candidați după nume; dacă există valori, scorul = proporția ID-urilor găsite
            var named = catalogs.Where(c => KindOfCatalog(c.Catalog) == kind).Select(c => c.Table).ToList();
            string? table = null;
            if (ids.Count > 0)
            {
                double Score(string t) => ids.Count(Ids(t).Contains) / (double)ids.Count;
                var best = named.Select(t => (t, s: Score(t))).OrderByDescending(x => x.s).FirstOrDefault();
                if (best.t is not null && best.s >= 0.9) table = best.t;
                else
                {
                    var any = catalogs.Select(c => (c.Table, c.Catalog, s: Score(c.Table))).Where(x => x.s >= 0.98).OrderByDescending(x => x.s).ToList();
                    if (any.Count == 1)
                    {
                        table = any[0].Table;
                        kind ??= KindOfCatalog(any[0].Catalog);
                    }
                }
            }
            else table = named.FirstOrDefault();
            if (kind is null)
            {
                st.WarnOnce("kind:" + kid, $"Tipul de subconto 1C {kid} nu a putut fi identificat; valorile lui se omit.");
                continue;
            }
            if (table is null && ids.Count > 0)
                st.WarnOnce("table:" + kid, $"Nomenclatorul pentru tipul de subconto 1C {kid} („{kind}”) nu a putut fi identificat (poate fi o enumerare); valorile se omit.");
            st.Kinds[kid] = new Resolved(kind, table);
        }
    }

    private static bool SameName(string? a, string? b)
    {
        static string N(string? s) => new((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        return N(a).Length > 0 && N(a) == N(b);
    }

    private async Task ImportAccountsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Source src, State st)
    {
        foreach (var r in src.Accounts.OrderBy(r => NormalizeCode(r["SCHKOD"]).Length))
        {
            var code = NormalizeCode(r["SCHKOD"]);
            if (code.Length == 0) continue;
            if (!st.AccountByCode.TryGetValue(code, out var a))
            {
                var parentCode = Account.ParentCodeOf(code);
                var parent = parentCode is null ? null : st.AccountByCode.GetValueOrDefault(parentCode);
                a = new Account
                {
                    Id = CE.Platform.Common.Ids.New(), CompanyId = st.CompanyId, Code = code, ParentId = parent?.Id, NameRo = r["SCHIM"].Length > 0 ? r["SCHIM"] : code,
                    Kind = r.GetValueOrDefault("ACTIVE") switch { "1" => AccountKind.A, "2" => AccountKind.P, "3" => AccountKind.AP, _ => parent?.Kind ?? AccountKind.AP },
                    NameRu = r["SCHIM"].Length > 0 ? r["SCHIM"] : null,
                    IsCurrency = r["SCHV"] == "1", IsQuantity = r["SCHKOL"] == "1",
                    IsOffBalance = r["SCHSINGLE"] == "1", IsGroup = r["ISFOLDER"] == "1",
                };
                if (parentCode is not null && parent is null) st.Warn($"Contul {code}: părintele {parentCode} lipsește; creat la nivel superior.");
                await c.ExecuteAsync("""
                    insert into acc.account (id, company_id, code, parent_id, name_ro, name_ru, kind, is_currency, is_quantity, is_off_balance, is_group, sort_key, external_ref)
                    values (@Id, @CompanyId, @Code, @ParentId, @NameRo, @NameRu, @kind, @IsCurrency, @IsQuantity, @IsOffBalance, @IsGroup, @sk, @ext)
                    """, new { a.Id, a.CompanyId, a.Code, a.ParentId, a.NameRo, a.NameRu, kind = a.Kind.ToString(), a.IsCurrency, a.IsQuantity, a.IsOffBalance,
                               a.IsGroup, sk = Account.SortKey(code), ext = "1C77:ACC:" + r["ID"] }, tx);
                if (parent is { IsGroup: false })
                {
                    await c.ExecuteAsync("update acc.account set is_group = true where id = @Id", parent, tx);
                    parent.IsGroup = true;
                }
                for (var i = 0; i < 3; i++)
                    if (DbfReader.Base36(r.GetValueOrDefault("SC" + i) ?? "0") is > 0 and var kid && st.Kinds.TryGetValue(kid, out var k))
                    {
                        await c.ExecuteAsync("insert into acc.account_subconto values (@id, @pos, @kind)", new { id = a.Id, pos = (short)(i + 1), kind = k.Kind }, tx);
                        a.Subconto[i] = k.Kind;
                    }
                st.AccountByCode[code] = a;
                if (!st.SourceChart) st.Warn($"Contul {code} „{a.NameRo}” nu există în planul standard; a fost creat din 1C.");
            }
            else
            {
                for (var i = 0; i < 3; i++)
                {
                    var kid = DbfReader.Base36(r.GetValueOrDefault("SC" + i) ?? "0");
                    var theirs = kid > 0 && st.Kinds.TryGetValue(kid, out var k) ? k.Kind : null;
                    if (kid > 0 && theirs != a.Subconto[i])
                        st.WarnOnce($"acc:{code}:{i}", $"Contul {code}: subconto {i + 1} în 1C este „{theirs ?? "?"}”, în planul standard „{a.Subconto[i] ?? "—"}”; valorile incompatibile se omit.");
                }
            }
            st.AccountBy1CId[r["ID"]] = a;
        }
    }

    // ------------------------------------------------------------------ nomenclatoare (atributele după numele din DD)

    private static void ImportCurrencies(Source src, State st)
    {
        var table = src.Dd.Catalogs.FirstOrDefault(c => c.Catalog.StartsWith("Валют", StringComparison.Ordinal)).Table;
        if (table is null || !DbfReader.Exists(src.Folder, table)) return;
        foreach (var r in DbfReader.Open(src.Folder, table).Rows())
        {
            var code = r.Values.Select(v => CurrencyNames.GetValueOrDefault(v.Trim())).FirstOrDefault(v => v is not null);
            if (code is not null) st.Currencies[r["ID"]] = code;
            else st.Warn($"Valuta 1C „{r.GetValueOrDefault("DESCR")}” nu are corespondent ISO; sumele în această valută se importă fără valută.");
        }
    }

    private async Task ImportCatalogsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Source src, State st)
    {
        var codesByKind = new Dictionary<string, HashSet<string>>();
        foreach (var (kind, table) in st.Kinds.Values.Where(k => k.Table is not null).Select(k => (k.Kind, Table: k.Table!)).Distinct())
        {
            if (!DbfReader.Exists(src.Folder, table)) continue;
            var def = CatalogRegistry.Get(kind);
            string? Col(params string[] names) => src.Dd.Column(table, names);
            if (!codesByKind.TryGetValue(kind, out var codes)) codesByKind[kind] = codes = [];   // codurile sunt unice pe tip (mai multe nomenclatoare 1C pot avea același tip)
            foreach (var r in DbfReader.Open(src.Folder, table).Rows())
            {
                if (r.GetValueOrDefault("ISFOLDER") == "1") continue;   // grupele nu sunt valori de subconto
                string? V(params string[] names) => Col(names) is { } col ? Null(r.GetValueOrDefault(col)) : null;
                var item = new CatalogItem
                {
                    Base = new AnalyticItem
                    {
                        KindCode = kind, Name = r["DESCR"].Length > 0 ? r["DESCR"] : $"(fără denumire, 1C id {r["ID"]})",
                        // marcajul de ștergere se pune după importul documentelor: în 1C un element marcat rămâne folosit
                        // de documentele deja contabilizate (marcajul nu este ștergere) — D-094
                        IsMarkedDeleted = false,
                    },
                };
                var markedIn1C = r.GetValueOrDefault("ISMARK") == "*";
                var code = r.GetValueOrDefault("CODE") ?? "";
                if (code.Length == 0 || !codes.Add(code))
                {
                    if (code.Length > 0) st.WarnOnce("dupcode:" + table, $"{def.Title}: coduri duplicate în 1C (ex. {code}); s-au atribuit coduri noi.");
                    code = "";
                }
                item.Base.Code = code;
                switch (kind)
                {
                    case "counterparty":
                        item["full_name"] = V("ПолнНаим", "ПолнНаименование");
                        item["legal_address"] = V("ЮрАдрес");
                        item["postal_address"] = V("ФизическийАдрес", "ПочтАдрес");
                        item["phone"] = V("Телефоны");
                        item["bank_code"] = V("КодБанка");
                        item["director"] = V("Директор");
                        item["contact_person"] = V("КонтактноеЛицо", "Представитель");
                        item["iban"] = Iban(V("РасчетныйСчет"), st, item.Base.Name);
                        var idno = Digits(V("IDNO"), 13);
                        var fiscalRaw = V("ФискальныйКод", "ФискКод");
                        item["fiscal_code"] = idno is { Length: 13 } ? idno : Digits(fiscalRaw, 13);
                        if (item["fiscal_code"] is null && (fiscalRaw is not null || V("IDNO") is not null))
                            st.Warn($"Partenerul „{item.Base.Name}”: codul fiscal din 1C nu are formatul IDNO (doar cifre) și a fost omis.");
                        item["vat_code"] = Digits(V("ФискальныйКодНДС", "РегНомНДС"), 13);
                        break;
                    case "bank_account":
                        item["bic"] = V("Код1", "SWIFTПол", "КодБанка");
                        item["iban"] = Iban(V("Код2", "РасчетныйСчет", "ACCПол"), st, item.Base.Name) ?? IbanIn(item.Base.Name);
                        item["bank_name"] = item.Base.Name;
                        break;
                    case "item" or "material":
                        item["item_kind"] = kind == "material" ? "material" : "goods";
                        break;
                    case "vat_rate":
                        item["rate"] = Math.Clamp(DbfReader.Num(V("Процент", "Ставка") ?? "0"), 0, 100);
                        break;
                    case "employee":
                        if (DbfReader.Num(V("Оклад") ?? "0") is > 0 and var salary) item["base_salary"] = decimal.Round(salary, 2);
                        break;
                    case "fixed_asset":
                        var rate = DbfReader.Num(V("ГодовойПроцИзн", "ГодНормаАмортизации", "ГодНормаАмортизац") ?? "0");
                        item["method"] = "rate";
                        item["annual_rate"] = rate is > 0 and <= 100 ? rate : null;
                        item["inventory_no"] = V("ИнвНомер");
                        item["commissioning_date"] = DbfReader.Date(V("ДатаВвода") ?? "");
                        item["disposal_date"] = DbfReader.Date(V("ДатаВыбытия") ?? "");
                        item["residual_value"] = Math.Max(0m, DbfReader.Num(V("ПредпОстСтТЬ", "ЛиквСтоим") ?? "0"));
                        item["depreciation_account_id"] = AccountRef(V("СчетИзноса", "СчетАмортизации"), st);
                        item["expense_account_id"] = AccountRef(V("СчетЗатрат"), st);
                        item["no_depreciation"] = V("флНеначислятьИзнос") == "1";
                        item["start_rule"] = "same_month";
                        break;
                }
                await CatalogService.SaveCoreAsync(c, tx, st.CompanyId, def, item, "1C77:" + table + ":" + r["ID"]);
                if (markedIn1C) st.MarkedIn1C.Add(item.Base.Id);
                st.Analytics[(kind, table, r["ID"])] = item.Base.Id;
                st.AnalyticCount++;
            }
        }
    }

    /// <summary>Referință la cont: ID-ul 1C (generația nouă) sau codul contului ca text (generația veche).</summary>
    private static Guid? AccountRef(string? v, State st) =>
        v is null ? null : st.AccountBy1CId.GetValueOrDefault(v)?.Id ?? st.AccountByCode.GetValueOrDefault(NormalizeCode(v))?.Id;

    private static string? Null(string? s) => string.IsNullOrWhiteSpace(s) || s == "0" ? null : s.Trim();

    /// <summary>IBAN moldovenesc scris în denumirea elementului (ex. „IBAN MD00XX000000000000000000”), cum îl țin multe baze 1C.</summary>
    public static string? IbanIn(string? text)
    {
        var m = Regex.Match((text ?? "").ToUpperInvariant().Replace(" ", ""), "MD[0-9]{2}[A-Z0-9]{20}");
        return m.Success ? m.Value : null;
    }

    private static string? Iban(string? s, State st, string owner)
    {
        var t = s?.Replace(" ", "").Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(t)) return null;
        if (Regex.IsMatch(t, "^[A-Z0-9]{5,34}$")) return t;
        st.Warn($"„{owner}”: contul bancar „{s}” nu are format IBAN și a fost omis.");
        return null;
    }

    // ------------------------------------------------------------------ înregistrări

    private static EntryLine? ToLine(Dictionary<string, string> e, Source src, State st, string where)
    {
        var dt = st.AccountBy1CId.GetValueOrDefault(e["ACCDTID"]);
        var ct = st.AccountBy1CId.GetValueOrDefault(e["ACCKTID"]);
        if (dt is null && e["ACCDTID"] is not ("0" or "")) st.WarnOnce("acc:" + e["ACCDTID"], $"{where}: contul debitor 1C {e["ACCDTID"]} necunoscut.");
        if (ct is null && e["ACCKTID"] is not ("0" or "")) st.WarnOnce("acc:" + e["ACCKTID"], $"{where}: contul creditor 1C {e["ACCKTID"]} necunoscut.");
        if (dt is null && ct is null) return null;
        var line = new EntryLine
        {
            DebitAccountId = dt?.Id, CreditAccountId = ct?.Id,
            Amount = DbfReader.Num(e["SUM"]), Quantity = DbfReader.Num(e.GetValueOrDefault("AMOUNT") ?? "0"),
            CurrencyAmount = DbfReader.Num(e.GetValueOrDefault("CURSUM") ?? "0"),
            Content = src.ContentColumn is { } cc ? Null(e.GetValueOrDefault(cc)) : null,
        };
        for (var side = 0; side < 2; side++)
        {
            var acc = side == 0 ? dt : ct;
            var target = side == 0 ? line.DebitSubconto : line.CreditSubconto;
            var p = side == 0 ? "DT" : "KT";
            for (var i = 0; i < 3; i++)
            {
                var kindId = DbfReader.Base36(e.GetValueOrDefault($"V{p}SC{i}") ?? "0");
                var val = e.GetValueOrDefault($"{p}SC{i}") ?? "";
                if (kindId == 0 || val.Length == 0 || val == "0" || acc is null) continue;
                if (!st.Kinds.TryGetValue(kindId, out var k) || k.Table is null) continue;   // avertizat la identificare
                if (acc.Subconto[i] != k.Kind) { st.WarnOnce($"pos:{acc.Code}:{i}:{k.Kind}", $"Contul {acc.Code}: subconto „{k.Kind}” pe poziția {i + 1} nu corespunde planului; valorile se omit."); continue; }
                if (st.Analytics.TryGetValue((k.Kind, k.Table, val), out var id)) target[i] = id;
                else st.WarnOnce($"miss:{k.Table}:{val}", $"{where}: obiectul {k.Kind} cu id 1C {val} lipsește din nomenclator (șters în 1C); subconto omis.");
            }
        }
        var curAcc = dt?.IsCurrency == true || ct?.IsCurrency == true;
        var cur = st.Currencies.GetValueOrDefault(e.GetValueOrDefault("CURRID") ?? "0");
        if (curAcc)
        {
            line.CurrencyCode = cur ?? "MDL";
            if (cur is null) st.WarnOnce("curmissing", "Unele înregistrări pe conturi valutare nu au valută în 1C; s-a folosit MDL.");
        }
        else if (line.CurrencyAmount != 0 || (cur is not null && cur != "MDL"))
        {
            st.WarnOnce("curdrop", "Unele înregistrări aveau valută pe conturi fără evidență valutară; valuta a fost omisă (suma în lei se păstrează).");
            line.CurrencyAmount = 0;
        }
        if (line.Quantity != 0 && dt?.IsQuantity != true && ct?.IsQuantity != true)
        {
            st.WarnOnce("qtydrop", "Unele înregistrări aveau cantitate pe conturi fără evidență cantitativă; cantitatea a fost omisă.");
            line.Quantity = 0;
        }
        if (line.Amount == 0 && line.Quantity == 0 && line.CurrencyAmount == 0) { st.Warn($"{where}: înregistrare cu sumă zero omisă."); return null; }
        return line;
    }

    // ------------------------------------------------------------------ solduri inițiale

    private static void AddOpening(Dictionary<(Guid, Guid?, Guid?, Guid?, string?), (decimal Amt, decimal Qty, decimal Cur)> map, EntryLine l, State st)
    {
        void Add(Guid? acc, Guid?[] sc, int sign)
        {
            if (acc is not { } a) return;
            var key = (a, sc[0], sc[1], sc[2], l.CurrencyCode);
            var v = map.GetValueOrDefault(key);
            map[key] = (v.Amt + sign * l.Amount, v.Qty + sign * l.Quantity, v.Cur + sign * l.CurrencyAmount);
        }
        Add(l.DebitAccountId, l.DebitSubconto, 1);
        Add(l.CreditAccountId, l.CreditSubconto, -1);
    }

    private static List<EntryLine> OpeningLines(Dictionary<(Guid Acc, Guid? S1, Guid? S2, Guid? S3, string? Cur), (decimal Amt, decimal Qty, decimal Cur)> map, State st)
    {
        var byId = st.AccountByCode.Values.ToDictionary(a => a.Id);
        var aux = st.AccountByCode.GetValueOrDefault("000") ?? st.AccountByCode.GetValueOrDefault("00")
                  ?? throw new DomainException("Contul auxiliar (000 / 00) lipsește din planul de conturi.");
        var lines = new List<EntryLine>();
        foreach (var ((acc, s1, s2, s3, cur), v) in map.OrderBy(kv => byId[kv.Key.Acc].Code, StringComparer.Ordinal))
        {
            var a = byId[acc];
            if (a.Id == aux.Id) continue;   // contrapartida se formează automat
            var qty = a.IsQuantity ? v.Qty : 0;
            var curAmt = a.IsCurrency ? v.Cur : 0;
            if (v.Amt == 0 && qty == 0 && curAmt == 0) continue;
            var debit = v.Amt > 0 || (v.Amt == 0 && (qty > 0 || curAmt > 0));
            var sign = debit ? 1 : -1;
            var line = new EntryLine
            {
                Amount = sign * v.Amt, Quantity = sign * qty, CurrencyAmount = sign * curAmt, CurrencyCode = a.IsCurrency ? cur ?? "MDL" : null,
                Content = "Sold inițial (import 1C 7.7)",
            };
            Guid?[] sc = [s1, s2, s3];
            if (debit) { line.DebitAccountId = a.Id; line.DebitSubconto = sc; if (!a.IsOffBalance) line.CreditAccountId = aux.Id; }
            else { line.CreditAccountId = a.Id; line.CreditSubconto = sc; if (!a.IsOffBalance) line.DebitAccountId = aux.Id; }
            lines.Add(line);
        }
        return lines;
    }

    // ------------------------------------------------------------------ scrierea documentelor (în loturi)

    private async Task<(int Posted, int Entries, int Failed)> PostDocumentsAsync(List<PendingDoc> docs, State st, Guid userId, IProgress<string>? progress, CancellationToken ct)
    {
        int posted = 0, entries = 0, failed = 0;
        await using var c = await db.OpenAsync(ct);
        for (var i = 0; i < docs.Count; i += BatchSize)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Documente: {i} / {docs.Count}…");
            var batch = docs.Skip(i).Take(BatchSize).ToList();
            try
            {
                await using var tx = await c.BeginTransactionAsync(ct);
                await PostingEngine.ValidateAsync(c, tx, st.CompanyId, batch.SelectMany(d => d.Lines).ToList());
                await WriteBatchAsync(c, tx, batch, st, userId);
                await tx.CommitAsync(ct);
                posted += batch.Count;
                entries += batch.Sum(d => d.Lines.Count);
            }
            catch (Exception e) when (e is DomainException or PostgresException)
            {
                // lotul are documente cu probleme: le scriem unul câte unul, ca să aflăm care
                foreach (var d in batch)
                {
                    try
                    {
                        await using var tx = await c.BeginTransactionAsync(ct);
                        await PostingEngine.ValidateAsync(c, tx, st.CompanyId, d.Lines);
                        await WriteBatchAsync(c, tx, [d], st, userId);
                        await tx.CommitAsync(ct);
                        posted++;
                        entries += d.Lines.Count;
                    }
                    catch (Exception e2) when (e2 is DomainException or PostgresException)
                    {
                        failed++;
                        st.Warn($"{d.Comment} din {d.Date:dd.MM.yyyy} nu a fost importat: {e2.Message}");
                    }
                }
            }
        }
        return (posted, entries, failed);
    }

    /// <summary>Scrie documentele, rândurile și înregistrările prin COPY (rapid); rulajele se reconstruiesc la final.</summary>
    private static async Task WriteBatchAsync(NpgsqlConnection c, NpgsqlTransaction tx, List<PendingDoc> batch, State st, Guid userId)
    {
        await c.ExecuteAsync("select set_config('ce.posting', 'on', true)", transaction: tx);
        await using (var w = await c.BeginBinaryImportAsync(
            "copy doc.document (id, company_id, doc_type, number, doc_date, status, comment, total, created_by, external_ref, source_type) from stdin (format binary)"))
        {
            foreach (var d in batch)
            {
                await w.StartRowAsync();
                await w.WriteAsync(d.Id, NpgsqlDbType.Uuid);
                await w.WriteAsync(st.CompanyId, NpgsqlDbType.Uuid);
                await w.WriteAsync(DocumentTypes.Import1C, NpgsqlDbType.Text);
                await w.WriteAsync(d.Number, NpgsqlDbType.Text);
                await w.WriteAsync(d.Date, NpgsqlDbType.Date);
                await w.WriteAsync("draft", NpgsqlDbType.Text);
                await w.WriteAsync(d.Comment, NpgsqlDbType.Text);
                await w.WriteAsync(d.Lines.Sum(l => l.Amount), NpgsqlDbType.Numeric);
                await w.WriteAsync(userId, NpgsqlDbType.Uuid);
                await w.WriteAsync(d.ExternalRef, NpgsqlDbType.Text);
                await w.WriteAsync(d.SourceType, NpgsqlDbType.Text);
            }
            await w.CompleteAsync();
        }
        static async Task Opt<T>(NpgsqlBinaryImporter w, T? v, NpgsqlDbType t) where T : struct
        { if (v is { } x) await w.WriteAsync(x, t); else await w.WriteNullAsync(); }
        static async Task OptS(NpgsqlBinaryImporter w, string? v) { if (v is null) await w.WriteNullAsync(); else await w.WriteAsync(v, NpgsqlDbType.Text); }
        foreach (var table in new[] { "doc.manual_operation_line", "acc.entry" })
        {
            var entry = table == "acc.entry";
            var cols = entry
                ? "company_id, document_id, line_no, entry_date, debit_account_id, credit_account_id, dt_sc1, dt_sc2, dt_sc3, ct_sc1, ct_sc2, ct_sc3, amount, currency_code, currency_amount, quantity, content"
                : "document_id, line_no, debit_account_id, credit_account_id, dt_sc1, dt_sc2, dt_sc3, ct_sc1, ct_sc2, ct_sc3, amount, currency_code, currency_amount, quantity, content";
            await using var w = await c.BeginBinaryImportAsync($"copy {table} ({cols}) from stdin (format binary)");
            foreach (var d in batch)
            {
                var n = 0;
                foreach (var l in d.Lines)
                {
                    await w.StartRowAsync();
                    if (entry) await w.WriteAsync(st.CompanyId, NpgsqlDbType.Uuid);
                    await w.WriteAsync(d.Id, NpgsqlDbType.Uuid);
                    await w.WriteAsync(++n, NpgsqlDbType.Integer);
                    if (entry) await w.WriteAsync(d.Date, NpgsqlDbType.Date);
                    await Opt(w, l.DebitAccountId, NpgsqlDbType.Uuid);
                    await Opt(w, l.CreditAccountId, NpgsqlDbType.Uuid);
                    foreach (var s in l.DebitSubconto.Concat(l.CreditSubconto)) await Opt(w, s, NpgsqlDbType.Uuid);
                    await w.WriteAsync(l.Amount, NpgsqlDbType.Numeric);
                    await OptS(w, l.CurrencyCode);
                    await w.WriteAsync(l.CurrencyAmount, NpgsqlDbType.Numeric);
                    await w.WriteAsync(l.Quantity, NpgsqlDbType.Numeric);
                    await OptS(w, l.Content);
                }
            }
            await w.CompleteAsync();
        }
        await c.ExecuteAsync("update doc.document set status='posted', posted_at=now(), posted_by=@userId where id = any(@ids)",
            new { userId, ids = batch.Select(d => d.Id).ToArray() }, tx);
    }

    // ------------------------------------------------------------------ reconcilierea

    private async Task<List<ReconciliationRow>> ReconcileAsync(Source src, State st, bool balances)
    {
        var source = new Dictionary<string, (decimal Dt, decimal Ct)>();
        void Add(string? code, decimal dt, decimal ct)
        {
            if (code is null) return;
            var v = source.GetValueOrDefault(code);
            source[code] = (v.Dt + dt, v.Ct + ct);
        }
        foreach (var e in src.Entries)
        {
            var sum = DbfReader.Num(e["SUM"]);
            Add(st.AccountBy1CId.GetValueOrDefault(e["ACCDTID"])?.Code, sum, 0);
            Add(st.AccountBy1CId.GetValueOrDefault(e["ACCKTID"])?.Code, 0, sum);
        }
        await using var c = await db.OpenAsync();
        var target = (await c.QueryAsync<(string Code, decimal Dt, decimal Ct)>("""
            select a.code, sum(t.dt), sum(t.ct) from acc.turnover t join acc.account a on a.id = t.account_id
             where t.company_id = @co group by a.code
            """, new { co = st.CompanyId })).ToDictionary(x => x.Code, x => (x.Dt, x.Ct));
        static (decimal, decimal) Net((decimal Dt, decimal Ct) v) => v.Dt - v.Ct >= 0 ? (v.Dt - v.Ct, 0m) : (0m, v.Ct - v.Dt);
        return source.Keys.Union(target.Keys).Order(StringComparer.Ordinal)
            .Select(k =>
            {
                var s = source.GetValueOrDefault(k);
                var t = target.GetValueOrDefault(k);
                if (balances) { s = Net(s); t = Net(t); }   // cu solduri inițiale se compară soldurile finale
                return new ReconciliationRow(k, s.Dt, s.Ct, t.Dt, t.Ct);
            })
            .Where(r => r.SourceDt != 0 || r.SourceCt != 0 || r.TargetDt != 0 || r.TargetCt != 0)
            .ToList();
    }
}
