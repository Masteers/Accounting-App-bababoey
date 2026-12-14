using System.Text.RegularExpressions;
using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Db;
using CE.Platform.Accounting;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Documents;
using CE.Platform.Matching;
using CE.Platform.PdfImport;
using Dapper;
using Npgsql;
using static CE.Infrastructure.PdfImport.PdfValues;

namespace CE.Infrastructure.PdfImport;

/// <summary>
/// Transformă rezultatul recunoașterii în documentele obișnuite ale aplicației (recepție, factură de vânzare, extras bancar, ordin de plată).
/// Partenerii se caută după codul fiscal (niciodată doar după denumire); cei lipsă, articolele lipsă și contul bancar al firmei se creează
/// în nomenclatoare (doar cu dreptul de editare a nomenclatoarelor). Ce nu se poate decide sigur (contul de cheltuieli al unui serviciu,
/// plățile către persoane fizice etc.) se întoarce în Unresolved: documentul nu se creează automat până nu completează utilizatorul.
/// </summary>
internal sealed class PdfDocumentBuilder
{
    private readonly NpgsqlConnection _c;
    private readonly NpgsqlTransaction _tx;
    private readonly AppSession _session;
    private readonly CompanyFacts _co;
    private readonly bool _canCreate;
    private List<Account> _accounts = [];
    public List<string> Unresolved { get; } = [];
    public List<string> Created { get; } = [];
    public List<string> Notes { get; } = [];

    public PdfDocumentBuilder(NpgsqlConnection c, NpgsqlTransaction tx, AppSession session, CompanyFacts co)
    {
        _c = c; _tx = tx; _session = session; _co = co;
        _canCreate = session.Can(Permissions.EditAnalytics);
    }

    private Account? Acc(string code)
    {
        var a = _accounts.FirstOrDefault(x => x.Code == code && x.IsActive);
        if (a is null) return null;
        if (!a.IsGroup) return a;
        // cont-grup: primul subcont (ex. 533.1 → 533.1.1)
        return _accounts.Where(x => x.Code.StartsWith(code + ".") && !x.IsGroup && x.IsActive).OrderBy(x => Account.SortKey(x.Code)).FirstOrDefault();
    }

    private Guid? AccId(string code, string what)
    {
        var a = Acc(code);
        if (a is null) Unresolved.Add($"Contul {code} ({what}) nu există în planul de conturi al firmei.");
        return a?.Id;
    }

    /// <summary>Contul comisioanelor bancare: setarea firmei (Справочник → Организации → Date fiscale), altfel 714.7.</summary>
    private string CommissionAccount { get; set; } = "714.7";
    /// <summary>Contul impozitului reținut la sursa de plată: setarea firmei, altfel 534.3.</summary>
    private string SourceTaxAccount { get; set; } = "534.3";

    private string _fileName = "";

    public async Task<PdfDraft> BuildAsync(RecognitionResult r, string fileName)
    {
        _fileName = fileName;
        _accounts = await ChartService.LoadAsync(_c, _tx, _co.Id);
        async Task<string?> Setting(string key) => await _c.ExecuteScalarAsync<string?>("""
            select value #>> '{}' from core.company_setting where company_id=@co and key=@key and valid_from <= current_date
             order by valid_from desc limit 1
            """, new { co = _co.Id, key }, _tx);
        if (await Setting(CE.Platform.Companies.CompanySettingKeys.BankCommissionAccount) is { Length: > 0 } ca) CommissionAccount = ca.Trim();
        if (await Setting(CE.Platform.Companies.CompanySettingKeys.SourceTaxAccount) is { Length: > 0 } sa) SourceTaxAccount = sa.Trim();
        switch (r.Kind)
        {
            case PdfDocKinds.PurchaseInvoice:
            case PdfDocKinds.SalesInvoice:
                var doc = await InvoiceAsync(r, fileName);
                return new PdfDraft(doc.Header.DocType, [doc], [], null, Unresolved, Created);
            case PdfDocKinds.BankStatement:
                var bank = await StatementsAsync(r, fileName);
                return new PdfDraft(DocumentTypes.BankStatement, [], bank, null, Unresolved, Created);
            case PdfDocKinds.PaymentOrder when _co.Identity.IsCompany(r.Holder):
                var po = await PaymentOrderAsync(r, fileName);
                return new PdfDraft(DocumentTypes.PaymentOrder, [], [], po, Unresolved, Created);
            case PdfDocKinds.PaymentOrder:
                Unresolved.Add("Ordinul de plată este primit de firmă (firma este beneficiar): încasarea se înregistrează din extrasul bancar, nu din ordinul de plată.");
                break;
            case PdfDocKinds.Proforma:
                Unresolved.Add("Contul de plată (Счет на оплату / proforma) nu este document contabil: se înregistrează factura fiscală, iar plata din extrasul bancar.");
                break;
            default:
                Unresolved.Add("Documentul nu aparține firmei curente sau nu a fost recunoscut: nu se creează documente contabile.");
                break;
        }
        return new PdfDraft("", [], [], null, Unresolved, Created);
    }

    // ------------------------------------------------------------------ nomenclatoare

    private sealed class Cp
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
    }

    private List<PartyRecord>? _parties;

    /// <summary>Partenerii firmei cu toate IBAN-urile (contul principal + ref.counterparty_iban), încărcați o singură dată.</summary>
    private async Task<List<PartyRecord>> PartiesAsync()
    {
        if (_parties is not null) return _parties;
        var rows = await _c.QueryAsync<(Guid Id, string Code, string Name, string? FullName, string? FiscalCode, string? VatCode, string? Iban, string? Extra)>("""
            select a.id, a.code, a.name, p.full_name, p.fiscal_code, p.vat_code, p.iban,
                   (select string_agg(x.iban, ',') from ref.counterparty_iban x where x.counterparty_id = a.id) as extra
              from ref.analytic a join ref.counterparty p on p.id = a.id
             where a.company_id=@co and a.kind_code='counterparty' and not a.is_marked_deleted
            """, new { co = _co.Id }, _tx);
        return _parties = rows.Select(r => new PartyRecord(r.Id, r.Code, r.Name, r.FullName, r.FiscalCode, r.VatCode,
            new[] { r.Iban }.Concat((r.Extra ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)).Where(i => !string.IsNullOrEmpty(i)).Select(i => i!).ToList())).ToList();
    }

    /// <summary>
    /// Partenerul documentului, fără duplicate (D-091): IDNO → cod TVA → IBAN → denumirea normalizată (PartyMatcher).
    /// Contradicțiile opresc asocierea; o firmă cu adevărat nouă se creează doar cu cod fiscal (datele reale din document, nimic inventat).
    /// </summary>
    public async Task<Guid?> CounterpartyAsync(PartyInfo p, string role)
    {
        var all = await PartiesAsync();
        var m = PartyMatcher.Match(new PartyQuery(p.Name, p.FiscalCode, p.VatCode, p.Iban), all);
        foreach (var n in m.Notes) Notes.Add($"{role}: {n}");
        if (m.Conflicts.Count > 0)
        {
            foreach (var c in m.Conflicts) Unresolved.Add($"{role} „{p.Name}”: {c}");
            return null;
        }
        if (m.Match is { } found)
        {
            if (m.Basis == MatchBasis.Name && p.FiscalCode is null)
                Unresolved.Add($"{role} „{p.Name}” a fost asociat doar după denumire cu {found.Name} (cod {found.Code}); documentul nu are cod fiscal — confirmați partenerul în documentul pregătit.");
            await RememberIbanAsync(found, p);
            return found.Id;
        }
        if (m.Candidates.Count > 0)
        {
            Unresolved.Add($"{role} „{p.Name}”" + (p.FiscalCode is null ? "" : $" (IDNO {p.FiscalCode})") + ": nu este identificat sigur. Propuneri: " +
                           string.Join("; ", m.Candidates.Select(c => $"{c.Name} (cod {c.Code}{(c.FiscalCode is null ? "" : ", IDNO " + c.FiscalCode)})")) + ".");
            return null;
        }
        if (p.FiscalCode is null)
        {
            Unresolved.Add($"{role} „{p.Name}”: lipsește codul fiscal și nu există în nomenclator — partenerul nu se creează doar după denumire. Selectați-l sau creați-l manual.");
            return null;
        }
        if (!_canCreate)
        {
            Unresolved.Add($"{role} {p.Name} (IDNO {p.FiscalCode}) nu există în nomenclator, iar utilizatorul nu are dreptul de a crea parteneri.");
            return null;
        }
        var name = CleanName(p.Name ?? "") is { Length: > 0 } n2 ? n2 : $"Partener {p.FiscalCode}";
        var def = CatalogRegistry.Get("counterparty");
        var item = new CatalogItem { Base = new AnalyticItem { KindCode = "counterparty", Name = Trunc(name, 150) } };
        item["full_name"] = Trunc(name, 300);
        item["fiscal_code"] = p.FiscalCode;
        item["vat_code"] = p.VatCode is { } v && Regex.IsMatch(v, "^[0-9]{1,13}$") ? v : null;
        item["is_resident"] = true;
        item["legal_address"] = p.Address is null ? null : Trunc(p.Address, 300);
        var iban = NameNormalizer.Iban(p.Iban);
        item["iban"] = Regex.IsMatch(iban, "^[A-Z0-9]{5,34}$") ? iban : null;
        item["bank_name"] = p.BankName is null ? null : Trunc(p.BankName, 200);
        item["bank_code"] = p.BankCode is null ? null : Trunc(p.BankCode, 20);
        var errors = CatalogRegistry.Validate(def, item);
        if (errors.Count > 0) { Unresolved.Add($"{role} {name}: " + string.Join(" ", errors)); return null; }
        await CatalogService.SaveCoreAsync(_c, _tx, _co.Id, def, item, null);
        await Audit.WriteAsync(_c, _tx, _session.User!.Id, _co.Id, "create", "counterparty", item.Base.Id.ToString(), null,
            new { item.Base.Code, item.Base.Name, item.Values, source = "pdf_import" }, _session.ClientInfo);
        Created.Add($"Partener: {name} (IDNO {p.FiscalCode}, cod {item.Base.Code})");
        all.Add(new PartyRecord(item.Base.Id, item.Base.Code, item.Base.Name, name, p.FiscalCode, item["vat_code"] as string,
            item["iban"] is string ib ? [ib] : []));
        return item.Base.Id;
    }

    /// <summary>
    /// IBAN-ul din document se păstrează la partener fără a suprascrie contul principal: dacă partenerul nu are IBAN devine principal,
    /// altfel se adaugă în ref.counterparty_iban (cu sursa), auditat.
    /// </summary>
    private async Task RememberIbanAsync(PartyRecord partner, PartyInfo p)
    {
        var iban = NameNormalizer.Iban(p.Iban);
        if (!Regex.IsMatch(iban, "^[A-Z0-9]{5,34}$") || partner.Ibans.Any(i => NameNormalizer.Iban(i) == iban)) return;
        if (partner.Ibans.Count == 0)
            await _c.ExecuteAsync("update ref.counterparty set iban=@iban, bank_code=coalesce(bank_code, @bc), bank_name=coalesce(bank_name, @bn) where id=@id and iban is null",
                new { id = partner.Id, iban, bc = p.BankCode, bn = p.BankName }, _tx);
        else
            await _c.ExecuteAsync("""
                insert into ref.counterparty_iban (id, company_id, counterparty_id, iban, bank_code, bank_name, source, created_by)
                values (@id, @co, @cp, @iban, @bc, @bn, @src, @uid) on conflict (counterparty_id, iban) do nothing
                """, new { id = Ids.New(), co = _co.Id, cp = partner.Id, iban, bc = p.BankCode, bn = p.BankName, src = Trunc($"import PDF: {_fileName}", 200), uid = _session.User!.Id }, _tx);
        await Audit.WriteAsync(_c, _tx, _session.User!.Id, _co.Id, "add_iban", "counterparty", partner.Id.ToString(), null,
            new { iban, main = partner.Ibans.Count == 0, source = "pdf_import" }, _session.ClientInfo);
        Notes.Add($"IBAN-ul {iban} a fost adăugat la partenerul {partner.Name}" + (partner.Ibans.Count == 0 ? " (cont principal)." : " (cont suplimentar; contul principal rămâne neschimbat)."));
        ((List<string>)partner.Ibans).Add(iban);
    }

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n];

    private static readonly Regex ServiceRx = new(
        @"\b(SERVICI|SERVIC|PRESTAR|REPARA|DIAGNOST|MANOPER|MONTA|DEMONTA|VOPSI|TRANSPORT|CHIRI|ARENDA|ABONAMENT|CONSULT|DESERVIR|DESERVIRE|INSTALA|УСЛУГ|РЕМОНТ|ДИАГНОСТ|МОНТАЖ|ДЕМОНТАЖ|ПОКРАСК|ОБСЛУЖ|АРЕНД|ДОСТАВК|ТРАНСПОРТ|РАБОТ)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex FuelRx = new(@"\b(MOTORIN|BENZIN|COMBUSTIBIL|CARBURANT|GPL|PROPAN|DIESEL|ДИЗЕЛ|ДТ\b|БЕНЗИН|ТОПЛИВ|ГАЗ)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool LooksLikeService(ExtractedLine l) =>
        l.Unit is { } u && Regex.IsMatch(RemoveDiacritics(u).ToLowerInvariant(), @"^(serv|ser|услуг|усл|ora|ore|час|h)\.?") || ServiceRx.IsMatch(RemoveDiacritics(l.Name));

    public static bool LooksLikeFuel(ExtractedLine l) => FuelRx.IsMatch(RemoveDiacritics(l.Name));

    private sealed class ItemRow
    {
        public Guid Id { get; set; }
        public string ItemKind { get; set; } = "";
    }

    private readonly Dictionary<string, List<ItemRecord>> _items = [];

    private async Task<List<ItemRecord>> ItemsAsync(string catalog)
    {
        if (_items.TryGetValue(catalog, out var list)) return list;
        var rows = await _c.QueryAsync<(Guid Id, string Code, string Name, string? Article, string? Barcode, string? Unit, string ItemKind)>("""
            select a.id, a.code, a.name, i.article, i.barcode, i.unit, coalesce(i.item_kind, 'goods') as item_kind
              from ref.analytic a left join ref.item i on i.id = a.id
             where a.company_id=@co and a.kind_code=@kind and not a.is_marked_deleted
            """, new { co = _co.Id, kind = catalog }, _tx);
        return _items[catalog] = rows.Select(r => new ItemRecord(r.Id, r.Code, r.Name, r.Article, r.Barcode, r.Unit, r.ItemKind)).ToList();
    }

    /// <summary>
    /// Articolul din nomenclator, fără duplicate (D-091): codul furnizorului / codul de bare, apoi denumirea normalizată (ItemMatcher).
    /// Denumirile doar asemănătoare se propun, nu se unesc; se creează un articol nou doar când nu există nimic asemănător.
    /// Prețul din factură rămâne prețul documentului: prețul de bază din nomenclator nu se modifică.
    /// </summary>
    private async Task<(Guid? Id, string Kind)> ItemAsync(ExtractedLine l, string catalog, string itemKind)
    {
        var name = Regex.Replace(ItemMatcher.StripCode(l.Name, l.Code), @"\s+", " ").Trim();
        if (name.Length == 0) name = l.Code ?? "Articol";
        var all = await ItemsAsync(catalog);
        var m = ItemMatcher.Match(new ItemQuery(l.Name, l.Code, l.Unit), all);
        if (m.Match is { } found)
        {
            if (m.Basis == "denumire" && l.Code is { Length: > 0 } code && string.IsNullOrEmpty(found.Article))
            {
                // codul furnizorului se reține pentru importurile următoare (articolul nu avea cod)
                await _c.ExecuteAsync("update ref.item set article=@code where id=@id and article is null", new { id = found.Id, code = Trunc(code.Trim(), 50) }, _tx);
                all[all.IndexOf(found)] = found with { Article = code.Trim() };
            }
            return (found.Id, found.ItemKind);
        }
        if (m.Candidates.Count > 0)
        {
            Unresolved.Add($"Rândul „{l.Name}”: {m.Note} Alegeți articolul existent sau creați unul nou în documentul pregătit.");
            return (null, itemKind);
        }
        if (!_canCreate)
        {
            Unresolved.Add($"Articolul „{name}” nu există în nomenclator, iar utilizatorul nu are dreptul de a-l crea.");
            return (null, itemKind);
        }
        var def = CatalogRegistry.Get(catalog);
        var item = new CatalogItem { Base = new AnalyticItem { KindCode = catalog, Name = Trunc(name, 150) } };
        item["item_kind"] = itemKind;
        item["unit"] = l.Unit is null ? null : Trunc(l.Unit, 20);
        item["vat_rate"] = l.VatRate;
        item["price"] = null;
        item["barcode"] = null;
        item["article"] = l.Code is { Length: > 0 } c ? Trunc(c.Trim(), 50) : null;
        var errors = CatalogRegistry.Validate(def, item);
        if (errors.Count > 0) { Unresolved.Add($"Articolul „{name}”: " + string.Join(" ", errors)); return (null, itemKind); }
        await CatalogService.SaveCoreAsync(_c, _tx, _co.Id, def, item, null);
        await Audit.WriteAsync(_c, _tx, _session.User!.Id, _co.Id, "create", catalog, item.Base.Id.ToString(), null,
            new { item.Base.Code, item.Base.Name, item.Values, source = "pdf_import" }, _session.ClientInfo);
        Created.Add($"{(itemKind == "service" ? "Serviciu" : itemKind == "material" ? "Material" : "Marfă")}: {name} (cod {item.Base.Code})");
        all.Add(new ItemRecord(item.Base.Id, item.Base.Code, item.Base.Name, item["article"] as string, null, item["unit"] as string, itemKind));
        return (item.Base.Id, itemKind);
    }

    /// <summary>Contul folosit ultima dată pentru același articol în recepții (ex. contul de cheltuieli al unui serviciu).</summary>
    private Task<Guid?> PreviousAccountAsync(Guid itemId) =>
        _c.ExecuteScalarAsync<Guid?>("""
            select l.account_id from doc.stock_doc_line l join doc.document d on d.id = l.document_id
             where d.company_id=@co and d.doc_type='goods_receipt' and not d.is_marked_deleted and l.item_id=@itemId and l.account_id is not null
             order by d.doc_date desc, d.created_at desc limit 1
            """, new { co = _co.Id, itemId }, _tx);

    private async Task<Guid?> WarehouseAsync()
    {
        var list = (await _c.QueryAsync<Guid>("""
            select a.id from ref.analytic a left join ref.accountable x on x.id = a.id
             where a.company_id=@co and a.kind_code='accountable' and not a.is_marked_deleted and coalesce(x.place_kind, 'warehouse') <> 'person'
            """, new { co = _co.Id }, _tx)).ToList();
        return list.Count == 1 ? list[0] : null;
    }

    /// <summary>Prețul cu 6 zecimale astfel încât round(cantitate × preț, 2) = suma din document.</summary>
    public static decimal PriceFor(decimal quantity, decimal amount)
    {
        if (quantity == 0) return 0;
        var p = decimal.Round(amount / quantity, 6, MidpointRounding.AwayFromZero);
        for (var step = 0; step < 50 && decimal.Round(quantity * p, 2, MidpointRounding.AwayFromZero) != amount; step++)
            p += decimal.Round(quantity * p, 2, MidpointRounding.AwayFromZero) < amount ? 0.000001m : -0.000001m;
        return p;
    }

    // ------------------------------------------------------------------ facturi

    private async Task<StockDocument> InvoiceAsync(RecognitionResult r, string fileName)
    {
        var purchase = r.Kind == PdfDocKinds.PurchaseInvoice;
        var partner = purchase ? r.Supplier : r.Buyer;
        var date = (purchase ? r.DeliveryDate ?? r.DocDate : r.DocDate) ?? DateOnly.FromDateTime(DateTime.Today);
        var doc = new StockDocument
        {
            Header = new DocumentHeader
            {
                CompanyId = _co.Id, DocType = purchase ? DocumentTypes.GoodsReceipt : DocumentTypes.SalesInvoice, DocDate = date,
                Comment = Trunc($"Import PDF: {fileName}" + (r.DocNumber is null ? "" : $"; factura {r.DocNumber} din {Iso(r.DocDate)}"), 500),
            },
            CounterpartyId = await CounterpartyAsync(partner, purchase ? "Furnizorul" : "Cumpărătorul"),
            SettlementAccountId = AccId(purchase ? "521.1" : "221.1", purchase ? "datorii față de furnizori" : "creanțe ale clienților"),
            PricesIncludeVat = false,
        };
        if (purchase) { doc.PartnerDocNo = r.DocNumber; doc.PartnerDocDate = r.DocDate; }
        else doc.FiscalInvoiceNo = r.DocNumber;
        var anyVat = r.Lines.Any(l => l.VatAmount != 0);
        // firma neplătitoare de TVA: TVA din factura de intrare se include în costul achiziției (nu se deduce)
        var vatInCost = purchase && !_co.IsVatPayer;
        if (anyVat && !vatInCost) doc.VatAccountId = AccId("534.4", "TVA");
        if (vatInCost && anyVat) Notes.Add("Firma nu este plătitoare de TVA: TVA din factură este inclusă în costul articolelor.");

        Guid? warehouse = null;
        var warehouseAsked = false;
        for (var i = 0; i < r.Lines.Count; i++)
        {
            var x = r.Lines[i];
            var p = $"Rândul {i + 1} („{Trunc(x.Name, 40)}”)";
            var service = LooksLikeService(x);
            var fuel = !service && purchase && LooksLikeFuel(x);
            var catalog = fuel ? "material" : "item";
            var (itemId, kind) = await ItemAsync(x, catalog, service ? "service" : fuel ? "material" : "goods");
            service = kind == "service";
            var line = new StockLine { ItemId = itemId, Quantity = x.Quantity == 0 ? 1 : x.Quantity };
            var amount = vatInCost ? x.Total : x.Amount;
            line.Price = PriceFor(line.Quantity, amount);
            line.VatRate = vatInCost ? 0 : x.VatRate ?? 0;
            line.VatExempt = false;
            if (purchase)
            {
                if (service)
                {
                    line.AccountId = itemId is null ? null : await PreviousAccountAsync(itemId.Value);
                    if (line.AccountId is null) Unresolved.Add($"{p}: serviciu — alegeți contul de cheltuieli (ex. 712.x, 713.x, 714.x) în documentul pregătit.");
                }
                else
                {
                    line.AccountId = itemId is null ? null : await PreviousAccountAsync(itemId.Value) ?? AccId(fuel ? "211.4" : "217.1", fuel ? "combustibil" : "mărfuri");
                    if (!warehouseAsked)
                    {
                        warehouseAsked = true;
                        warehouse = await WarehouseAsync();
                        if (warehouse is null) Unresolved.Add("Indicați gestiunea (depozitul) pentru mărfuri/materiale: firma are zero sau mai multe gestiuni.");
                    }
                }
            }
            else
            {
                line.RevenueAccountId = AccId(service ? "611.3" : "611.2", service ? "venituri din servicii" : "venituri din vânzarea mărfurilor");
                if (!service) Notes.Add($"{p}: costul mărfii vândute nu se descarcă automat (indicați contul de stoc în factură, dacă marfa este evidențiată în stoc).");
            }
            doc.Lines.Add(line);
        }
        doc.WarehouseId = warehouse;
        doc.Recalculate();
        if (r.Total is not null && Math.Abs(doc.Total - r.Total.Value) > 0.01m * Math.Max(1, doc.Lines.Count))
            Unresolved.Add($"Totalul documentului pregătit ({Money(doc.Total)}) diferă de totalul facturii ({Money(r.Total)}): verificați rândurile.");
        else if (r.Total is not null && doc.Total != r.Total)
            Notes.Add($"Diferență de rotunjire a TVA: {Money(doc.Total - r.Total)} (documentul pregătit: {Money(doc.Total)}).");
        doc.Header.Total = doc.Total;
        return doc;
    }

    // ------------------------------------------------------------------ bancă

    private async Task<Guid?> BankItemAsync(PartyInfo holder)
    {
        if (holder.Iban is null) { Unresolved.Add("IBAN-ul contului firmei nu a fost găsit în document."); return null; }
        var id = await _c.ExecuteScalarAsync<Guid?>("""
            select a.id from ref.analytic a join ref.bank_account b on b.id = a.id
             where a.company_id=@co and not a.is_marked_deleted and upper(replace(b.iban,' ',''))=@iban limit 1
            """, new { co = _co.Id, iban = holder.Iban }, _tx);
        if (id is not null) return id;
        if (!_canCreate) { Unresolved.Add($"Contul bancar {holder.Iban} nu există în nomenclatorul conturilor bancare ale firmei."); return null; }
        var def = CatalogRegistry.Get("bank_account");
        var item = new CatalogItem { Base = new AnalyticItem { KindCode = "bank_account", Name = Trunc($"{holder.BankName ?? "Bancă"} {holder.Iban}", 150) } };
        item["iban"] = holder.Iban;
        item["bic"] = holder.BankCode;
        item["bank_name"] = holder.BankName;
        item["currency_code"] = "MDL";
        var errors = CatalogRegistry.Validate(def, item);
        if (errors.Count > 0) { Unresolved.Add("Contul bancar: " + string.Join(" ", errors)); return null; }
        await CatalogService.SaveCoreAsync(_c, _tx, _co.Id, def, item, null);
        await Audit.WriteAsync(_c, _tx, _session.User!.Id, _co.Id, "create", "bank_account", item.Base.Id.ToString(), null,
            new { item.Base.Code, item.Base.Name, item.Values, source = "pdf_import" }, _session.ClientInfo);
        Created.Add($"Cont bancar: {holder.Iban}");
        return item.Base.Id;
    }

    private static bool IsPerson(string? fiscalCode) => fiscalCode is { Length: 13 } f && f[0] is '0' or '2';

    /// <summary>Contul bugetului după destinația plății (propunere; utilizatorul o poate schimba în extras).</summary>
    private string? TreasuryAccount(string purpose)
    {
        var s = RemoveDiacritics(purpose).ToUpperInvariant();
        if (Regex.IsMatch(s, @"\bTVA\b|НДС")) return "534.4";
        if (Regex.IsMatch(s, @"ASIGURARI SOCIALE|CONTRIBUTI.{0,20}SOCIAL|\bCAS\b|BASS|СОЦ")) return "533.1";
        if (Regex.IsMatch(s, @"MEDICAL|\bAOAM\b|\bCNAM\b|\bFAOAM\b|МЕДИЦ")) return "533.2";
        if (Regex.IsMatch(s, @"IMPOZIT.{0,30}SALAR|IALS|SALARI")) return "534.2.1";
        // impozitul reținut la sursa de plată (alte venituri decât salariul): 534.3 „Datorii privind impozitul pe venit reținut la sursa de plată”
        if (Regex.IsMatch(s, @"SURS[AE]\s+DE\s+PLAT|LA\s+SURSA|У\s+ИСТОЧНИКА\s+ВЫПЛАТ")) return SourceTaxAccount;
        if (Regex.IsMatch(s, @"IMPOZIT.{0,20}VENIT|ПОДОХОДН")) return "534.1";
        if (Regex.IsMatch(s, @"AMEND|PENALIT|SANCTIU|ШТРАФ|ПЕН[ЯИ]")) return "534.7";
        if (Regex.IsMatch(s, @"IMOBIL|FUNCIAR|AMENAJAR|TAXA|ТАКС|ПАТЕНТ|PATENT")) return "534.6";
        return null;
    }

    private async Task<List<BankStatement>> StatementsAsync(RecognitionResult r, string fileName)
    {
        var bankItem = await BankItemAsync(r.Holder);
        if (r.Currency != "MDL") Unresolved.Add($"Extras în valută ({r.Currency}): alegeți contul valutar (243.x) și cursul în documentul pregătit.");
        var bankAcc = AccId("242.1", "cont curent în lei");
        var result = new List<BankStatement>();
        var bankFiscal = r.Supplier.FiscalCode;
        foreach (var day in r.Transactions.GroupBy(t => t.Date).OrderBy(g => g.Key))
        {
            var st = new BankStatement
            {
                Header = new DocumentHeader
                {
                    CompanyId = _co.Id, DocType = DocumentTypes.BankStatement, DocDate = day.Key,
                    Comment = Trunc($"Import PDF: {fileName}" + (r.DocNumber is null ? "" : $"; extras nr. {r.DocNumber}"), 500),
                },
                BankAccountId = bankAcc, BankItemId = bankItem,
            };
            foreach (var t in day.OrderBy(t => t.No))
            {
                if (await PdfImportVerifier.BankLineExistsAsync(_c, _tx, _co.Id, t, null))
                {
                    Notes.Add($"{Iso(t.Date)} {(t.Direction > 0 ? "încasare" : "plată")} {Money(t.Amount)} (doc. {t.DocNumber}): deja înregistrată, exclusă.");
                    continue;
                }
                var p = $"{Iso(t.Date)} {(t.Direction > 0 ? "încasare" : "plată")} {Money(t.Amount)} ({Trunc(t.CounterpartyName ?? t.Purpose ?? "", 40)})";
                var line = new BankLine
                {
                    Direction = t.Direction, Amount = t.Amount, PaymentNo = t.DocNumber is null ? null : Trunc(t.DocNumber, 50),
                    Content = Trunc(string.Join(" ", new[] { t.CounterpartyName, t.Purpose }.Where(s => !string.IsNullOrWhiteSpace(s))), 500),
                };
                switch (t.Category)
                {
                    case "commission":
                        line.CorrAccountId = AccId(CommissionAccount, "cheltuieli cu comisioanele bancare");
                        break;
                    case "salary":
                        // plata salariului: 531.1 „Datorii salariale”; angajații se asociază doar când extrasul îi identifică sigur (IDNP)
                        line.CorrAccountId = AccId("531.1", "datorii salariale");
                        if (IsPerson(t.CounterpartyFiscalCode) && await EmployeeByIdnpAsync(t.CounterpartyFiscalCode!) is { } emp) line.Subconto[0] = emp;
                        else Notes.Add($"{p}: plată salarială ({t.CategoryReason}); angajatul nu este identificat sigur din extras — se alege în document sau se lasă pe total.");
                        break;
                    case "treasury":
                        var code = TreasuryAccount(t.Purpose ?? "");
                        if (code is null) Unresolved.Add($"{p}: plată la buget — alegeți contul (533.x / 534.x) după destinația plății.");
                        else line.CorrAccountId = AccId(code, "datorii față de buget");
                        break;
                    case "partner" when IsPerson(t.CounterpartyFiscalCode):
                        Unresolved.Add($"{p}: persoană fizică (IDNP) — alegeți contul corespondent (ex. 531, 532, 544) în documentul pregătit.");
                        break;
                    case "partner" when t.CounterpartyFiscalCode is not null && t.CounterpartyFiscalCode == bankFiscal:
                        line.CorrAccountId = AccId("714.7", "alte cheltuieli operaționale");
                        break;
                    case "partner":
                        var cp = await CounterpartyAsync(new PartyInfo
                        {
                            Name = t.CounterpartyName, FiscalCode = t.CounterpartyFiscalCode, Iban = t.CounterpartyIban, BankCode = t.CounterpartyBankCode,
                        }, "Partenerul");
                        line.CorrAccountId = AccId(t.Direction < 0 ? "521.1" : "221.1", t.Direction < 0 ? "datorii față de furnizori" : "creanțe ale clienților");
                        line.Subconto[0] = cp;
                        break;
                    default:
                        Unresolved.Add($"{p}: alegeți contul corespondent.");
                        break;
                }
                st.Lines.Add(line);
            }
            if (st.Lines.Count > 0)
            {
                st.Header.Total = st.Lines.Sum(l => l.Amount);
                result.Add(st);
            }
        }
        if (result.Count == 0 && r.Transactions.Count > 0) Unresolved.Add("Toate tranzacțiile din extras sunt deja înregistrate: nu există nimic de creat.");
        if (r.Transactions.Count == 0) Unresolved.Add("Extrasul nu are tranzacții.");
        return result;
    }

    /// <summary>Angajatul cu IDNP-ul dat (identificare sigură); null dacă nu există sau dacă IDNP-ul apare la mai mulți angajați.</summary>
    private async Task<Guid?> EmployeeByIdnpAsync(string idnp)
    {
        var ids = (await _c.QueryAsync<Guid>("""
            select a.id from ref.analytic a join ref.employee e on e.id = a.id
             where a.company_id=@co and a.kind_code='employee' and not a.is_marked_deleted and e.idnp=@idnp
            """, new { co = _co.Id, idnp }, _tx)).ToList();
        return ids.Count == 1 ? ids[0] : null;
    }

    private async Task<PaymentOrder> PaymentOrderAsync(RecognitionResult r, string fileName)
    {
        var b = r.Beneficiary;
        Guid? beneficiaryId = null;
        if (b.FiscalCode is not null && !IsPerson(b.FiscalCode) && !(b.Iban?.Contains("TRG") ?? false))
            beneficiaryId = await CounterpartyAsync(b, "Beneficiarul");
        var number = r.DocNumber is { } n && Regex.IsMatch(n, @"^[0-9A-Za-z\-/]{1,20}$") ? n : "";
        var po = new PaymentOrder
        {
            Header = new DocumentHeader
            {
                CompanyId = _co.Id, DocType = DocumentTypes.PaymentOrder, Number = number, DocDate = r.DocDate ?? DateOnly.FromDateTime(DateTime.Today),
                Comment = Trunc($"Import PDF: {fileName}", 500), Total = r.Total ?? 0,
            },
            PayerBankItemId = await BankItemAsync(r.Holder),
            BeneficiaryId = beneficiaryId,
            BeneficiaryName = b.Name, BeneficiaryFiscalCode = b.FiscalCode, BeneficiaryIban = b.Iban, BeneficiaryBank = b.BankName, BeneficiaryBankCode = b.BankCode,
            Amount = r.Total ?? 0,
            VatAmount = r.VatTotal ?? 0,
            Purpose = r.Field("purpose")?.Value ?? "",
            Urgent = r.Field("urgent")?.Value == "URGENT",
        };
        if (po.Amount <= 0) Unresolved.Add("Suma ordinului de plată lipsește.");
        if (string.IsNullOrWhiteSpace(po.Purpose)) Unresolved.Add("Destinația plății lipsește.");
        return po;
    }
}
