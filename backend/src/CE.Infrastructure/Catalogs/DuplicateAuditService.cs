using CE.Application;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Common;
using CE.Platform.Matching;
using Dapper;

namespace CE.Infrastructure.Catalogs;

/// <summary>
/// Auditul duplicatelor din nomenclatoare (D-093): parteneri cu același cod fiscal, aceeași denumire normalizată sau același IBAN,
/// articole cu aceeași denumire normalizată sau același cod. Doar citire: elementul principal și unificarea le decide contabilul
/// (unificarea reversibilă, cu audit, este un pas separat — docs/project-continuity/TODO_NEXT.md).
/// </summary>
public sealed class DuplicateAuditService(Database db, AppSession session) : IDuplicateAuditService
{
    private sealed class P
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string? FullName { get; set; }
        public string? FiscalCode { get; set; }
        public string? Iban { get; set; }
        public string? Extra { get; set; }
        public int Docs { get; set; }
    }

    private sealed class I
    {
        public Guid Id { get; set; }
        public string Kind { get; set; } = "";
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string? Article { get; set; }
        public string? Barcode { get; set; }
        public int Docs { get; set; }
    }

    public async Task<IReadOnlyList<DuplicateGroup>> AuditAsync(Guid companyId, CancellationToken ct = default)
    {
        session.Demand(Permissions.ViewReports);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        // numărul documentelor care folosesc elementul: în antet (partener), în rânduri de stoc / bancă, în înregistrări (subconto)
        var parties = (await c.QueryAsync<P>("""
            select a.id, a.code, a.name, p.full_name as FullName, p.fiscal_code as FiscalCode, p.iban,
                   (select string_agg(x.iban, ',') from ref.counterparty_iban x where x.counterparty_id = a.id) as Extra,
                   coalesce(u.docs, 0)::int as Docs
              from ref.analytic a join ref.counterparty p on p.id = a.id
              left join (select x.id, count(distinct x.document_id) as docs from (
                           select dt_sc1 as id, document_id from acc.entry where company_id=@companyId and dt_sc1 is not null
                           union all select ct_sc1, document_id from acc.entry where company_id=@companyId and ct_sc1 is not null) x
                         group by x.id) u on u.id = a.id
             where a.company_id=@companyId and a.kind_code='counterparty' and not a.is_marked_deleted
            """, new { companyId })).ToList();
        var items = (await c.QueryAsync<I>("""
            select a.id, a.kind_code as Kind, a.code, a.name, i.article, i.barcode,
                   coalesce(u.docs, 0)::int as Docs
              from ref.analytic a left join ref.item i on i.id = a.id
              left join (select x.id, count(distinct x.document_id) as docs from (
                           select l.item_id as id, l.document_id from doc.stock_doc_line l join doc.document d on d.id = l.document_id where d.company_id=@companyId
                           union all select dt_sc1, document_id from acc.entry where company_id=@companyId and dt_sc1 is not null
                           union all select ct_sc1, document_id from acc.entry where company_id=@companyId and ct_sc1 is not null) x
                         group by x.id) u on u.id = a.id
             where a.company_id=@companyId and a.kind_code in ('item', 'material') and not a.is_marked_deleted
            """, new { companyId })).ToList();

        var groups = new List<DuplicateGroup>();
        DuplicateMember M(P p) => new(p.Id, p.Code, p.Name, p.FiscalCode, p.Iban, p.Docs);
        DuplicateMember Mi(I i) => new(i.Id, i.Code, i.Name, i.Article ?? i.Barcode, null, i.Docs);

        foreach (var g in parties.Where(p => !string.IsNullOrEmpty(p.FiscalCode)).GroupBy(p => p.FiscalCode!).Where(g => g.Count() > 1))
            groups.Add(new("counterparty", "same_fiscal_code", g.Key,
                "Același cod fiscal la mai mulți parteneri: este aceeași firmă — se păstrează un element principal (de regulă cel cu mai multe documente).",
                g.OrderByDescending(p => p.Docs).ThenBy(p => p.Code).Select(M).ToList()));

        foreach (var g in parties.GroupBy(p => NameNormalizer.Company(p.Name)).Where(g => g.Key.Length > 0 && g.Count() > 1))
        {
            var codes = g.Select(p => p.FiscalCode).Where(f => !string.IsNullOrEmpty(f)).Distinct().ToList();
            if (codes.Count == 1 && g.All(p => p.FiscalCode == codes[0])) continue;   // deja raportat ca „același cod fiscal”
            var kind = codes.Count > 1 ? "same_name_other_code" : "same_name";
            var verdict = codes.Count > 1
                ? "Aceeași denumire, dar coduri fiscale diferite: firme diferite (sau un cod greșit) — NU se unesc fără verificare."
                : "Aceeași denumire normalizată (fără formă juridică, diacritice, punctuație); cel mult un cod fiscal — probabil aceeași firmă, de confirmat.";
            groups.Add(new("counterparty", kind, g.Key, verdict, g.OrderByDescending(p => p.Docs).ThenBy(p => p.Code).Select(M).ToList()));
        }

        var byIban = parties.SelectMany(p => new[] { p.Iban }.Concat((p.Extra ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                                                  .Where(i => !string.IsNullOrEmpty(i)).Select(i => (Iban: NameNormalizer.Iban(i), P: p)))
                            .GroupBy(x => x.Iban).Where(g => g.Select(x => x.P.Id).Distinct().Count() > 1);
        foreach (var g in byIban)
            groups.Add(new("counterparty", "same_iban", g.Key,
                "Același IBAN la mai mulți parteneri: un cont bancar aparține unei singure firme — verificați.",
                g.Select(x => x.P).DistinctBy(p => p.Id).Select(M).ToList()));

        foreach (var g in items.GroupBy(i => (i.Kind, Key: NameNormalizer.Item(ItemMatcher.StripCode(i.Name, i.Article)))).Where(g => g.Key.Key.Length > 0 && g.Count() > 1))
            groups.Add(new(g.Key.Kind, "item_same_name", g.Key.Key,
                "Aceeași denumire normalizată: probabil același articol — se păstrează unul principal (stocurile și documentele se verifică înainte de unificare).",
                g.OrderByDescending(i => i.Docs).ThenBy(i => i.Code).Select(Mi).ToList()));

        foreach (var g in items.Where(i => !string.IsNullOrEmpty(i.Article) || !string.IsNullOrEmpty(i.Barcode))
                               .GroupBy(i => NameNormalizer.Code(i.Article ?? i.Barcode)).Where(g => g.Key.Length >= 3 && g.Count() > 1))
            groups.Add(new("item", "item_same_code", g.Key, "Același cod de furnizor / cod de bare la mai multe articole.",
                g.OrderByDescending(i => i.Docs).Select(Mi).ToList()));
        return groups;
    }
}
