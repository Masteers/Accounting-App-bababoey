using System.Text.Json;
using CE.Application;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Infrastructure.Vat;
using CE.Platform.Common;
using CE.Platform.Documents;
using CE.Platform.Tax;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Tax;

/// <summary>
/// Declarațiile fiscale (D-069 … D-071): generare din contabilitate, valori manuale, formulele și verificările din instrucțiunile oficiale,
/// versiuni înghețate, stări. Nu transmite nimic către SFS: transmiterea se face de utilizator în sistemul oficial, iar aici se notează
/// doar referința primită.
/// </summary>
public sealed class TaxDeclarationService(Database db, AppSession session) : ITaxDeclarationService
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed class Row
    {
        public Guid Id { get; set; }
        public Guid CompanyId { get; set; }
        public string FormCode { get; set; } = "";
        public string FormVersion { get; set; } = "";
        public DateOnly PeriodStart { get; set; }
        public DateOnly PeriodEnd { get; set; }
        public int Version { get; set; }
        public string Status { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Data { get; set; } = "{}";
        public string Annexes { get; set; } = "{}";
        public string Issues { get; set; } = "[]";
        public string? SubmissionRef { get; set; }
        public string? Note { get; set; }
        public DateTime GeneratedAt { get; set; }
        public string? GeneratedBy { get; set; }
        public DateTime StatusAt { get; set; }

        public TaxDeclaration ToModel() => new()
        {
            Id = Id, CompanyId = CompanyId, FormCode = FormCode, FormVersion = FormVersion, PeriodStart = PeriodStart, PeriodEnd = PeriodEnd,
            Version = Version, Status = Status, Kind = Kind, SubmissionRef = SubmissionRef, Note = Note, GeneratedAt = GeneratedAt,
            GeneratedBy = GeneratedBy, StatusAt = StatusAt,
            Boxes = JsonSerializer.Deserialize<Dictionary<string, BoxValue>>(Data, Json) ?? [],
            Annexes = JsonSerializer.Deserialize<Dictionary<string, List<Dictionary<string, string>>>>(Annexes, Json) ?? [],
            Issues = JsonSerializer.Deserialize<List<DeclarationIssue>>(Issues, Json) ?? [],
        };
    }

    private const string Select = """
        select d.id, d.company_id, d.form_code, d.form_version, d.period_start, d.period_end, d.version, d.status, d.kind,
               d.data::text as data, d.annexes::text as annexes, d.issues::text as issues, d.submission_ref, d.note,
               d.generated_at, u.full_name as generated_by, d.status_at
          from tax.declaration d left join core.app_user u on u.id = d.generated_by
        """;

    private static void Demand(AppSession s, string p) => s.Demand(p);

    public async Task<IReadOnlyList<DeclarationListItem>> ListAsync(Guid companyId, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var rows = await c.QueryAsync<Row>(Select + " where d.company_id=@companyId order by d.period_start desc, d.form_code, d.version desc", new { companyId });
        return rows.Select(r => r.ToModel()).Select(d => new DeclarationListItem(d.Id, d.FormCode, d.PeriodStart, d.PeriodEnd, d.Version, d.Status, d.Kind,
            d.GeneratedAt, d.Issues.Count(i => i.Blocking), d.Issues.Count(i => !i.Blocking), d.SubmissionRef)).ToList();
    }

    public async Task<TaxDeclaration> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (await c.QuerySingleOrDefaultAsync<Row>(Select + " where d.id=@id and d.company_id=@companyId", new { id, companyId }))?.ToModel()
               ?? throw new NotFoundException("Declarația");
    }

    public async Task<TaxDeclaration?> PreviousAsync(Guid companyId, string formCode, DateOnly periodStart, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (await c.QueryFirstOrDefaultAsync<Row>(Select + """
             where d.company_id=@companyId and d.form_code=@formCode and d.period_start < @periodStart
             order by d.period_start desc, d.version desc limit 1
            """, new { companyId, formCode, periodStart }))?.ToModel();
    }

    // ------------------------------------------------------------------ generare

    public async Task<TaxDeclaration> GenerateAsync(Guid companyId, string formCode, DateOnly periodStart, bool correction = false, DateOnly? periodEnd = null,
        CancellationToken ct = default)
    {
        Demand(session, Permissions.GenerateDeclarations);
        var form = TaxForms.Get(formCode);
        if (!form.Implemented) throw new DomainException($"{form.Code}: {form.NotImplementedReason}");
        var start = form.EventBased ? periodStart : form.Monthly ? new DateOnly(periodStart.Year, periodStart.Month, 1) : new DateOnly(periodStart.Year, 1, 1);
        var end = form.EventBased ? periodEnd ?? periodStart : form.Monthly ? start.AddMonths(1).AddDays(-1) : new DateOnly(start.Year, 12, 31);
        if (end < start) throw new ValidationException(["Sfârșitul intervalului este anterior începutului."]);
        var user = session.RequireUser();

        var decl = new TaxDeclaration
        {
            Id = Ids.New(), CompanyId = companyId, FormCode = form.Code, FormVersion = form.Version, PeriodStart = start, PeriodEnd = end,
            Status = DeclarationStatus.Generated, Kind = correction ? "correction" : "primary", GeneratedAt = DateTime.UtcNow,
        };
        await using (var c = await db.OpenAsync(ct))
        {
            await Access.EnsureCompanyAsync(session, c, null, companyId);
            // valorile manuale se preiau din ultima versiune a aceleiași perioade (nu se pierd la recalculare)
            var last = (await c.QueryFirstOrDefaultAsync<Row>(Select + """
                 where d.company_id=@companyId and d.form_code=@formCode and d.period_start=@start order by d.version desc limit 1
                """, new { companyId, formCode = form.Code, start }))?.ToModel();
            if (last is not null && !correction && last.Status is DeclarationStatus.Submitted or DeclarationStatus.Accepted)
                throw new DomainException($"Declarația {form.Code} pentru această perioadă este deja transmisă. Pentru modificări generați o declarație de corectare.");
            decl.Version = (last?.Version ?? 0) + 1;
            foreach (var b in form.Boxes.Where(b => b.Kind == BoxKind.Manual))
                decl.Boxes[b.Code] = new BoxValue { Code = b.Code, Value = last?[b.Code] ?? 0m, Source = last is null ? "introdus manual" : $"introdus manual (preluat din versiunea {last.Version})" };

            switch (form.Code)
            {
                case "TVA12": await Tva12Async(c, decl, last is null); break;
                case "VEN12": await Ven12Async(c, decl); break;
                case "IPC21": await Ipc21Async(c, decl); break;
                case "IRM19": await Irm19Async(c, decl, last); break;
                case "IALS21": await Ials21Async(c, decl); break;
                case "IU17": await Iu17Async(c, decl, last is null); break;
                case "ISAPTI17": await Isapti17Async(c, decl); break;
            }
            // anexele cu rânduri introduse de utilizator (VEN12 4D, 6D, 10D) se preiau din versiunea precedentă, ca valorile manuale
            foreach (var a in RowAnnexes.For(form.Code))
                decl.Annexes[a.Name] = last?.Annexes.GetValueOrDefault(a.Name) ?? [];
            RowAnnexes.ApplyTotals(form.Code, decl.Boxes, decl.Annexes);
        }
        TaxForms.ApplyFormulas(form, decl.Boxes);
        decl.Issues = await CheckAsync(decl);

        await db.InTransactionAsync(async (c, tx) =>
        {
            await c.ExecuteAsync("""
                insert into tax.declaration (id, company_id, form_code, form_version, period_start, period_end, version, status, kind,
                       data, annexes, issues, generated_by, status_by)
                values (@Id, @CompanyId, @FormCode, @FormVersion, @PeriodStart, @PeriodEnd, @Version, @Status, @Kind,
                       @data::jsonb, @annexes::jsonb, @issues::jsonb, @uid, @uid)
                """, new
            {
                decl.Id, decl.CompanyId, decl.FormCode, decl.FormVersion, decl.PeriodStart, decl.PeriodEnd, decl.Version, decl.Status, decl.Kind,
                data = JsonSerializer.Serialize(decl.Boxes, Json), annexes = JsonSerializer.Serialize(decl.Annexes, Json),
                issues = JsonSerializer.Serialize(decl.Issues, Json), uid = user.Id,
            }, tx);
            if (correction)   // versiunile transmise anterior ale perioadei sunt înlocuite de corectare
                await c.ExecuteAsync("""
                    update tax.declaration set status='corrected', status_at=now(), status_by=@uid
                     where company_id=@CompanyId and form_code=@FormCode and period_start=@PeriodStart and id<>@Id and status in ('submitted','accepted','rejected')
                    """, new { decl.CompanyId, decl.FormCode, decl.PeriodStart, decl.Id, uid = user.Id }, tx);
            await Audit.WriteAsync(c, tx, user.Id, companyId, "generate", "tax_declaration", decl.Id.ToString(), null,
                new { form = decl.FormCode, period = decl.PeriodStart.ToString("yyyy-MM"), decl.Version, decl.Kind }, session.ClientInfo);
        }, ct: ct);
        return await GetAsync(companyId, decl.Id, ct);
    }

    private static BoxValue Box(TaxDeclaration d, string code, decimal value, string source, IEnumerable<Guid>? docs = null)
    {
        var b = new BoxValue { Code = code, Value = decimal.Round(value, 2, MidpointRounding.AwayFromZero), Source = source, Documents = docs?.Distinct().ToList() ?? [] };
        d.Boxes[code] = b;
        return b;
    }

    /// <summary>TVA12: boxele din registrele livrărilor și procurărilor (aceleași reguli ca registrele TVA), anexele TVA FACT / TVA LIVR.</summary>
    private async Task Tva12Async(NpgsqlConnection c, TaxDeclaration d, bool firstVersion)
    {
        var vat = new VatReports(db, session);
        var sum = await vat.SummaryAsync(d.CompanyId, d.PeriodStart, d.PeriodEnd);
        var sales = await vat.SalesRegisterAsync(d.CompanyId, d.PeriodStart, d.PeriodEnd);
        var purchases = await vat.PurchaseRegisterAsync(d.CompanyId, d.PeriodStart, d.PeriodEnd);
        Box(d, "1", sum.SalesBase20, "registrul livrărilor, cota 20%", sales.Where(r => r.Base20 != 0).Select(r => r.DocumentId));
        Box(d, "2", sum.SalesVat20, "registrul livrărilor, TVA 20%", sales.Where(r => r.Vat20 != 0).Select(r => r.DocumentId));
        Box(d, "3", sum.SalesBase8 + sum.SalesBaseOther, "registrul livrărilor, cote reduse", sales.Where(r => r.Base8 != 0 || r.BaseOther != 0).Select(r => r.DocumentId));
        Box(d, "4", sum.SalesVat8 + sum.SalesVatOther, "registrul livrărilor, TVA la cote reduse", sales.Where(r => r.Vat8 != 0 || r.VatOther != 0).Select(r => r.DocumentId));
        Box(d, "5", sum.SalesBase0, "registrul livrărilor, cota 0% (scutite cu drept de deducere)", sales.Where(r => r.Base0 != 0).Select(r => r.DocumentId));
        Box(d, "6", sum.SalesBaseExempt, "registrul livrărilor, rânduri scutite de TVA", sales.Where(r => r.BaseExempt != 0).Select(r => r.DocumentId));
        Box(d, "14", purchases.Sum(r => r.TotalBase), "registrul procurărilor, valoarea fără TVA", purchases.Select(r => r.DocumentId));
        Box(d, "15", sum.DeductibleVat, sum.IsVatPayer ? "registrul procurărilor, TVA spre deducere" : "neplătitor de TVA: fără drept de deducere",
            purchases.Where(r => r.TotalVat != 0).Select(r => r.DocumentId));
        if (firstVersion)   // boxa 19 = boxa 23 a declarației precedente (prima generare a perioadei)
        {
            var prev = await PreviousAsync(d.CompanyId, "TVA12", d.PeriodStart);
            if (prev is not null) Box(d, "19", prev["23"], $"boxa 23 din TVA12 {prev.PeriodStart:MM/yyyy} (versiunea {prev.Version})");
        }
        static (string Series, string Number) Split(string? n) => n is null ? ("", "") : JournalClassifier.SplitNumber(n);
        d.Annexes["TVA FACT — Lista facturilor fiscale primite"] = purchases.Select((r, i) =>
        {
            var (s, n) = Split(r.InvoiceNo);
            return new Dictionary<string, string>
            {
                ["Nr."] = (i + 1).ToString(), ["C/f al furnizorului"] = r.PartnerFiscalCode ?? "", ["Furnizor"] = r.Partner,
                ["Data eliberării"] = r.InvoiceDate?.ToString("dd.MM.yyyy") ?? "", ["Seria"] = s, ["Numărul"] = n,
                ["Valoarea fără TVA"] = r.TotalBase.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                ["Suma TVA"] = r.TotalVat.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), ["@doc"] = r.DocumentId.ToString(),
            };
        }).ToList();
        d.Annexes["TVA LIVR — Lista facturilor fiscale eliberate"] = sales.Select((r, i) =>
        {
            var (s, n) = Split(r.InvoiceNo);
            return new Dictionary<string, string>
            {
                ["Nr."] = (i + 1).ToString(), ["C/f al beneficiarului"] = r.PartnerFiscalCode ?? "", ["Beneficiar"] = r.Partner,
                ["Data eliberării"] = (r.InvoiceDate ?? r.Date).ToString("dd.MM.yyyy"), ["Seria"] = s, ["Numărul"] = n,
                ["Valoarea fără TVA"] = r.TotalBase.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                ["Suma TVA"] = r.TotalVat.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), ["@doc"] = r.DocumentId.ToString(),
            };
        }).ToList();
    }

    /// <summary>VEN12: veniturile și cheltuielile anului din rulajele claselor 6 și 7, fără închiderea prin 351 și fără cheltuiala cu impozitul pe venit (731).</summary>
    private static async Task Ven12Async(NpgsqlConnection c, TaxDeclaration d)
    {
        var (inc, exp) = await c.QuerySingleAsync<(decimal, decimal)>("""
            select coalesce(sum(case when ca.code like '6%' then e.amount else 0 end) - sum(case when da.code like '6%' then e.amount else 0 end), 0),
                   coalesce(sum(case when da.code like '7%' and da.code not like '731%' then e.amount else 0 end)
                          - sum(case when ca.code like '7%' and ca.code not like '731%' then e.amount else 0 end), 0)
              from acc.entry e
              join acc.account da on da.id = e.debit_account_id
              join acc.account ca on ca.id = e.credit_account_id
             where e.company_id = @co and e.entry_date between @from and @to
               and da.code not like '351%' and ca.code not like '351%'
            """, new { co = d.CompanyId, from = d.PeriodStart, to = d.PeriodEnd });
        Box(d, "0101", inc, $"rulajul net al clasei 6 în {d.PeriodStart.Year} (fără închiderea prin 351) — vezi balanța de verificare");
        Box(d, "0102", exp, $"rulajul net al clasei 7 în {d.PeriodStart.Year}, fără 731 și fără închiderea prin 351 — vezi balanța de verificare");
    }

    /// <summary>IPC21: tabelul 1 (codul SAL) și tabelul 2 (pe persoane asigurate) din calculele de salarii contabilizate ale lunii.</summary>
    private static async Task Ipc21Async(NpgsqlConnection c, TaxDeclaration d)
    {
        // Tabelul nr.1.1 col.6 = rândul 170 din VEN12 al anului respectiv (ultima versiune necorectată), dacă există și boxa e necompletată
        foreach (var y in new[] { 2023, 2024, 2025 })
        {
            if (d[$"T1.1.{y}.6"] != 0) continue;
            var ven = (await c.QueryFirstOrDefaultAsync<Row>(Select + """
                 where d.company_id=@co and d.form_code='VEN12' and d.period_start=@p and d.status <> 'corrected' order by d.version desc limit 1
                """, new { co = d.CompanyId, p = new DateOnly(y, 1, 1) }))?.ToModel();
            if (ven is not null && ven["170"] != 0)
                d.Boxes[$"T1.1.{y}.6"] = new BoxValue { Code = $"T1.1.{y}.6", Value = ven["170"], Source = $"rândul 170 din VEN12 {y} (versiunea {ven.Version}) — se poate modifica" };
        }
        var lines = (await c.QueryAsync<(Guid DocId, string Name, string? Idnp, string? Cpas, string? Category, string? Function, DateOnly? Hire, DateOnly? Dismiss,
            decimal Gross, decimal Tax, decimal Cnam, decimal Cnas)>("""
            select dd.id, a.name, e.idnp, e.cpas, e.insured_category, e.function_code, e.hire_date, e.dismissal_date,
                   l.gross, l.income_tax, l.cnam, l.cnas
              from doc.payroll_line l
              join doc.document dd on dd.id = l.document_id
              join doc.payroll_header h on h.document_id = dd.id
              join ref.analytic a on a.id = l.employee_id
              left join ref.employee e on e.id = l.employee_id
             where dd.company_id = @co and dd.doc_type = 'payroll' and dd.status = 'posted' and not dd.is_marked_deleted and h.month = @month
             order by a.name
            """, new { co = d.CompanyId, month = d.PeriodStart })).ToList();
        var docs = lines.Select(l => l.DocId).ToList();
        Box(d, "11.4", lines.Sum(l => l.Gross), "calculul salariului (contabilizat), venitul brut", docs);
        Box(d, "11.5", lines.Sum(l => l.Tax), "calculul salariului (contabilizat), impozitul pe venit reținut", docs);
        Box(d, "11.6", lines.Sum(l => l.Cnam), "calculul salariului (contabilizat), primele CNAM reținute", docs);
        Box(d, "T2.9", lines.Sum(l => l.Gross), "calculul salariului, baza de calcul CNAS", docs);
        Box(d, "T2.11", lines.Sum(l => l.Cnas), "calculul salariului, contribuția CNAS", docs);
        var rate = await c.ExecuteScalarAsync<decimal?>("""
            select value from core.payroll_param where company_id=@co and key='cnas_employer_rate' and valid_from <= @to order by valid_from desc limit 1
            """, new { co = d.CompanyId, to = d.PeriodEnd });
        d.Annexes["Tabelul nr.2 — persoanele asigurate"] = lines.Select((l, i) => new Dictionary<string, string>
        {
            ["Nr."] = (i + 1).ToString(), ["Numele, prenumele"] = l.Name, ["IDNP"] = l.Idnp ?? "", ["CPAS"] = l.Cpas ?? "",
            ["De la data"] = (l.Hire is { } h && h > d.PeriodStart ? h : d.PeriodStart).ToString("dd.MM.yyyy"),
            ["Până la data"] = (l.Dismiss is { } x && x < d.PeriodEnd ? x : d.PeriodEnd).ToString("dd.MM.yyyy"),
            ["Categoria"] = l.Category ?? "", ["Tariful (%)"] = rate?.ToString("0.##") ?? "", ["Codul funcției"] = l.Function ?? "",
            ["Baza de calcul"] = l.Gross.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), ["Indemnizația"] = "0.00",
            ["Contribuția calculată"] = l.Cnas.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), ["@doc"] = l.DocId.ToString(),
        }).ToList();
    }

    /// <summary>
    /// IRM19: înscrierile din fișele angajaților cu evenimente în interval (angajare → col.8 din fișă; eliberare → 02/08 și motivul;
    /// funcția cu condiții speciale → col.11/12), plus înscrierile introduse manual în versiunea precedentă (concedii, suspendări).
    /// </summary>
    private static async Task Irm19Async(NpgsqlConnection c, TaxDeclaration d, TaxDeclaration? last)
    {
        var emps = await c.QueryAsync<(Guid Id, string Name, string? Idnp, string? Cpas, DateOnly? Hire, DateOnly? Dismiss, string? EmploymentCode,
            string? DismissalReason, string? FunctionCode, DateOnly? FunctionDate)>("""
            select e.id, a.name, e.idnp, e.cpas, e.hire_date, e.dismissal_date, e.employment_code, e.dismissal_reason,
                   e.special_function_code, e.special_function_date
              from ref.employee e join ref.analytic a on a.id = e.id
             where a.company_id = @co and not a.is_marked_deleted
               and (e.hire_date between @f and @t or e.dismissal_date between @f and @t or e.special_function_date between @f and @t)
             order by a.name
            """, new { co = d.CompanyId, f = d.PeriodStart, t = d.PeriodEnd });
        bool In(DateOnly? x) => x is { } v && v >= d.PeriodStart && v <= d.PeriodEnd;
        var rows = new List<Dictionary<string, string>>();
        Dictionary<string, string> Row((Guid Id, string Name, string? Idnp, string? Cpas, DateOnly?, DateOnly?, string?, string?, string?, DateOnly?) e, string source) => new()
        {
            [Irm19.Name] = e.Name, [Irm19.Idnp] = e.Idnp ?? "", [Irm19.Cpas] = string.IsNullOrEmpty(e.Cpas) ? "0" : e.Cpas,
            [Irm19.Category] = "", [Irm19.From] = "", [Irm19.To] = "", [Irm19.Relation] = "", [Irm19.Reason] = "", [Irm19.RelationDate] = "",
            [Irm19.Function] = "", [Irm19.FunctionDate] = "", [Irm19.EmployeeKey] = e.Id.ToString(), [Irm19.SourceKey] = source,
        };
        foreach (var e in emps)
        {
            var functionDone = false;
            if (In(e.Hire))
            {
                var r = Row(e, "fișa angajatului: data angajării și codul raporturilor de muncă");
                r[Irm19.Relation] = e.EmploymentCode ?? ""; r[Irm19.RelationDate] = Irm19.Date(e.Hire);
                if (!string.IsNullOrEmpty(e.FunctionCode) && e.FunctionDate == e.Hire)
                { r[Irm19.Function] = e.FunctionCode; r[Irm19.FunctionDate] = Irm19.Date(e.FunctionDate); functionDone = true; }
                rows.Add(r);
            }
            if (In(e.FunctionDate) && !string.IsNullOrEmpty(e.FunctionCode) && !functionDone)
            {
                var r = Row(e, "fișa angajatului: funcția cu drept la pensie în condiții speciale");
                r[Irm19.Function] = e.FunctionCode; r[Irm19.FunctionDate] = Irm19.Date(e.FunctionDate);
                rows.Add(r);
            }
            if (In(e.Dismiss))
            {
                var r = Row(e, "fișa angajatului: data eliberării și motivul");
                r[Irm19.Relation] = Irm19.DismissalCodeFor(e.EmploymentCode); r[Irm19.Reason] = e.DismissalReason ?? ""; r[Irm19.RelationDate] = Irm19.Date(e.Dismiss);
                rows.Add(r);
            }
        }
        // înscrierile manuale nu se pierd la recalculare
        rows.AddRange((last?.Annexes.GetValueOrDefault(Irm19.Annex) ?? []).Where(r => r.GetValueOrDefault(Irm19.ManualKey) == "1"));
        d.Annexes[Irm19.Annex] = Irm19Number(rows);
    }

    /// <summary>
    /// IALS21: câte o înscriere pe angajat (sursa SAL) din calculele de salariu contabilizate ale lunilor anului: venitul (brutul), scutirile
    /// defalcate pe P / M / Sm / N după fișa angajatului și parametrii lunii, primele CNAM și impozitul reținut; anexa persoanelor întreținute.
    /// </summary>
    private static async Task Ials21Async(NpgsqlConnection c, TaxDeclaration d)
    {
        var lines = (await c.QueryAsync<Ials21Line>("""
            select dd.id as doc_id, h.month, l.employee_id, a.name, e.idnp, e.citizenship, e.spouse_fiscal_code, e.dependents_codes,
                   coalesce(e.personal_exemption, true) as personal, coalesce(e.increased_exemption, false) as increased,
                   coalesce(e.spouse_exemption, false) as spouse, coalesce(e.dependents, 0) as dependents,
                   l.gross, l.exemption, l.cnam, l.income_tax
              from doc.payroll_line l
              join doc.document dd on dd.id = l.document_id
              join doc.payroll_header h on h.document_id = dd.id
              join ref.analytic a on a.id = l.employee_id
              left join ref.employee e on e.id = l.employee_id
             where dd.company_id = @co and dd.doc_type = 'payroll' and dd.status = 'posted' and not dd.is_marked_deleted
               and h.month between @f and @t
             order by a.name, h.month
            """, new { co = d.CompanyId, f = d.PeriodStart, t = d.PeriodEnd })).ToList();
        var rates = new Dictionary<DateOnly, PayrollRates>();
        foreach (var m in lines.Select(l => l.Month).Distinct())
            rates[m] = await CE.Infrastructure.Payroll.PayrollService.RatesAtAsync(c, null, d.CompanyId, m);
        static string Money(decimal v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        var rows = new List<Dictionary<string, string>>();
        var dependents = new List<Dictionary<string, string>>();
        foreach (var g in lines.GroupBy(l => l.EmployeeId))
        {
            var f = g.First();
            decimal p = 0, mm = 0, sm = 0, n = 0; var exact = true;
            foreach (var l in g)
            {
                var x = Ials21.Split(l.Exemption, new EmployeeExemptions(l.Personal, l.Increased, l.Spouse, (int)l.Dependents), rates[l.Month]);
                p += x.P; mm += x.M; sm += x.Sm; n += x.N; exact &= x.Exact;
            }
            var total = g.Sum(l => l.Exemption);
            rows.Add(new Dictionary<string, string>
            {
                [Ials21.Nr] = (rows.Count + 1).ToString(), [Ials21.FiscalCode] = f.Idnp ?? "", [Ials21.Name] = f.Name,
                [Ials21.SpouseCode] = sm > 0 ? f.SpouseFiscalCode ?? "" : "", [Ials21.Source] = "SAL", [Ials21.Income] = Money(g.Sum(l => l.Gross)),
                [Ials21.Country] = f.Citizenship is null or "MDA" ? "" : f.Citizenship,
                [Ials21.P] = Money(p), [Ials21.M] = Money(mm), [Ials21.Sm] = Money(sm), [Ials21.N] = Money(n), [Ials21.H] = Money(0),
                [Ials21.Exemptions] = Money(total), [Ials21.Cnam] = Money(g.Sum(l => l.Cnam)), [Ials21.Cnas] = Money(0), [Ials21.Tax] = Money(g.Sum(l => l.IncomeTax)),
                ["@employee"] = g.Key.ToString(), ["@exact"] = exact ? "1" : "0", ["@dependents"] = ((int)g.Max(l => l.Dependents)).ToString(),
                ["@nCodes"] = string.Join(",", Ials21.SplitCodes(f.DependentsCodes)), ["@doc"] = g.Last().DocId.ToString(),
            });
            if (n > 0)
                foreach (var code in Ials21.SplitCodes(f.DependentsCodes))
                    dependents.Add(new Dictionary<string, string>
                    {
                        [Ials21.DNr] = (dependents.Count + 1).ToString(), [Ials21.DEmployee] = f.Idnp ?? "", [Ials21.DN] = code, [Ials21.DH] = "",
                    });
        }
        d.Annexes[Ials21.Annex] = rows;
        d.Annexes[Ials21.DependentsAnnex] = dependents;
        var docs = lines.Select(l => l.DocId).ToList();
        decimal Sum(string col) => rows.Sum(r => decimal.Parse(r[col], System.Globalization.CultureInfo.InvariantCulture));
        Box(d, "NR", rows.Count, "numărul angajaților cu salarii calculate și contabilizate în an", docs);
        Box(d, "T6", Sum(Ials21.Income), "calculele de salariu contabilizate (brutul), lunile anului", docs);
        Box(d, "T8", Sum(Ials21.P), "scutirea lunară din calculele de salariu, defalcată după fișa angajatului", docs);
        Box(d, "T9", Sum(Ials21.M), "scutirea lunară din calculele de salariu, defalcată după fișa angajatului", docs);
        Box(d, "T10", Sum(Ials21.Sm), "scutirea lunară din calculele de salariu, defalcată după fișa angajatului", docs);
        Box(d, "T11", Sum(Ials21.N), "scutirea lunară din calculele de salariu, defalcată după fișa angajatului", docs);
        Box(d, "T12", 0, "programul nu distinge persoanele întreținute cu dizabilități");
        Box(d, "T14", Sum(Ials21.Cnam), "calculele de salariu contabilizate, primele CNAM reținute", docs);
        Box(d, "T15", 0, "programul nu calculează contribuții individuale CNAS reținute de la angajat");
        Box(d, "T16", Sum(Ials21.Tax), "calculele de salariu contabilizate, impozitul pe venit reținut", docs);
    }

    /// <summary>
    /// IU17: venitul din vânzări = rulajul net creditor al contului 611 în lună (fără închiderea prin 351, instrucțiunea pct.9¹);
    /// numărul de salariați = angajații cu contract activ cel puțin o zi în lună (fișele angajaților); salariul mediu prognozat se preia
    /// din declarația lunii precedente a aceluiași an; venitul cumulat al anexei = 611 de la începutul anului + ajustările lunilor precedente.
    /// </summary>
    private async Task Iu17Async(NpgsqlConnection c, TaxDeclaration d, bool firstVersion)
    {
        const string sales = """
            select coalesce(sum(case when ca.code like '611%' then e.amount else 0 end) - sum(case when da.code like '611%' then e.amount else 0 end), 0)
              from acc.entry e
              join acc.account da on da.id = e.debit_account_id
              join acc.account ca on ca.id = e.credit_account_id
             where e.company_id = @co and e.entry_date between @from and @to and da.code not like '351%' and ca.code not like '351%'
            """;
        var docs = (await c.QueryAsync<Guid>("""
            select distinct e.document_id from acc.entry e join acc.account da on da.id = e.debit_account_id join acc.account ca on ca.id = e.credit_account_id
             where e.company_id = @co and e.entry_date between @from and @to and (ca.code like '611%' or da.code like '611%')
               and da.code not like '351%' and ca.code not like '351%' and e.document_id is not null
            """, new { co = d.CompanyId, from = d.PeriodStart, to = d.PeriodEnd })).ToList();
        Box(d, "011.3", await c.ExecuteScalarAsync<decimal>(sales, new { co = d.CompanyId, from = d.PeriodStart, to = d.PeriodEnd }),
            "rulajul net creditor al contului 611 în lună (fără închiderea prin 351)", docs);
        var staff = await c.ExecuteScalarAsync<int>("""
            select count(*) from ref.employee e join ref.analytic a on a.id = e.id
             where a.company_id = @co and not a.is_marked_deleted and e.hire_date <= @to and (e.dismissal_date is null or e.dismissal_date >= @from)
            """, new { co = d.CompanyId, from = d.PeriodStart, to = d.PeriodEnd });
        Box(d, "020.3", staff, "fișele angajaților: contract de muncă activ cel puțin o zi în lună");
        var yearStart = new DateOnly(d.PeriodStart.Year, 1, 1);
        var ytd = await c.ExecuteScalarAsync<decimal>(sales, new { co = d.CompanyId, from = yearStart, to = d.PeriodEnd });
        var prior = (await c.QueryAsync<Row>(Select + """
             where d.company_id=@co and d.form_code='IU17' and d.period_start >= @y and d.period_start < @start and d.status <> 'corrected'
               and d.version = (select max(x.version) from tax.declaration x where x.company_id=d.company_id and x.form_code=d.form_code and x.period_start=d.period_start)
            """, new { co = d.CompanyId, y = yearStart, start = d.PeriodStart })).Select(x => x.ToModel()).ToList();
        Box(d, "A1.4p", ytd + prior.Sum(x => x["012.3"]),
            $"contul 611 din {yearStart:dd.MM.yyyy} până la {d.PeriodEnd:dd.MM.yyyy}" + (prior.Count > 0 ? $" + ajustările (cod 012) din {prior.Count} declarații IU17 precedente ale anului" : ""));
        if (firstVersion)
        {
            var prev = await PreviousAsync(d.CompanyId, "IU17", d.PeriodStart);
            if (prev is not null && prev.PeriodStart.Year == d.PeriodStart.Year && prev["020.4"] != 0)
                Box(d, "020.4", prev["020.4"], $"preluat din IU17 {prev.PeriodStart:MM/yyyy} (versiunea {prev.Version}) — verificați valoarea în vigoare");
        }
    }

    /// <summary>
    /// ISAPTI17: câte o înscriere pe angajat din calculele de salariu contabilizate ale lunilor anului: col.4 = salariul brut,
    /// col.5 = numărul lunilor cu salariu calculat (lunile în care angajatul a activat la rezidentul parcului).
    /// </summary>
    private static async Task Isapti17Async(NpgsqlConnection c, TaxDeclaration d)
    {
        var lines = (await c.QueryAsync<Isapti17Line>("""
            select dd.id as doc_id, h.month, l.employee_id, a.name, e.idnp, l.gross
              from doc.payroll_line l
              join doc.document dd on dd.id = l.document_id
              join doc.payroll_header h on h.document_id = dd.id
              join ref.analytic a on a.id = l.employee_id
              left join ref.employee e on e.id = l.employee_id
             where dd.company_id = @co and dd.doc_type = 'payroll' and dd.status = 'posted' and not dd.is_marked_deleted
               and h.month between @f and @t
             order by a.name, h.month
            """, new { co = d.CompanyId, f = d.PeriodStart, t = d.PeriodEnd })).ToList();
        static string Money(decimal v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        var rows = lines.GroupBy(l => l.EmployeeId).Select((g, i) => new Dictionary<string, string>
        {
            [Isapti17.Nr] = (i + 1).ToString(), [Isapti17.FiscalCode] = g.First().Idnp ?? "", [Isapti17.Name] = g.First().Name,
            [Isapti17.Income] = Money(g.Sum(l => l.Gross)),
            [Isapti17.Months] = g.Where(l => l.Gross != 0).Select(l => l.Month).Distinct().Count().ToString(),
            ["@employee"] = g.Key.ToString(), ["@doc"] = g.Last().DocId.ToString(),
        }).ToList();
        d.Annexes[Isapti17.Annex] = rows;
        var docs = lines.Select(l => l.DocId).Distinct().ToList();
        Box(d, "NR", rows.Count, "numărul angajaților cu salarii calculate și contabilizate în an", docs);
        Box(d, "T4", rows.Sum(r => decimal.Parse(r[Isapti17.Income], System.Globalization.CultureInfo.InvariantCulture)),
            "calculele de salariu contabilizate (brutul), lunile anului", docs);
    }

    private sealed class Isapti17Line
    {
        public Guid DocId { get; set; }
        public DateOnly Month { get; set; }
        public Guid EmployeeId { get; set; }
        public string Name { get; set; } = "";
        public string? Idnp { get; set; }
        public decimal Gross { get; set; }
    }

    private sealed class Ials21Line
    {
        public Guid DocId { get; set; }
        public DateOnly Month { get; set; }
        public Guid EmployeeId { get; set; }
        public string Name { get; set; } = "";
        public string? Idnp { get; set; }
        public string? Citizenship { get; set; }
        public string? SpouseFiscalCode { get; set; }
        public string? DependentsCodes { get; set; }
        public bool Personal { get; set; }
        public bool Increased { get; set; }
        public bool Spouse { get; set; }
        public decimal Dependents { get; set; }
        public decimal Gross { get; set; }
        public decimal Exemption { get; set; }
        public decimal Cnam { get; set; }
        public decimal IncomeTax { get; set; }
    }

    /// <summary>Ordinea coloanelor oficiale, numerotarea (col.1) și termenul calculat pentru fiecare înscriere.</summary>
    private static List<Dictionary<string, string>> Irm19Number(IEnumerable<Dictionary<string, string>> rows) => rows
        .OrderBy(r => Irm19.EventDate(r) ?? DateOnly.MaxValue).ThenBy(r => r.GetValueOrDefault(Irm19.Name))
        .Select((r, i) =>
        {
            var o = new Dictionary<string, string>();
            foreach (var col in Irm19.Columns) o[col] = r.GetValueOrDefault(col)?.Trim() ?? "";
            o[Irm19.Nr] = (i + 1).ToString();
            o[Irm19.Deadline] = Irm19.EventDate(o) is { } ev ? Irm19.Date(Irm19.DeadlineFor(ev)) : "";
            foreach (var (k, v) in r.Where(x => x.Key.StartsWith('@'))) o[k] = v;
            return o;
        }).ToList();

    public async Task<TaxDeclaration> SaveRowsAsync(Guid companyId, Guid id, IReadOnlyList<Dictionary<string, string>> manualRows, string? note, CancellationToken ct = default)
    {
        Demand(session, Permissions.GenerateDeclarations);
        var d = await GetAsync(companyId, id, ct);
        if (d.FormCode != "IRM19") throw new DomainException($"{d.FormCode} nu are înscrieri introduse manual.");
        if (d.Status is not (DeclarationStatus.Draft or DeclarationStatus.Generated or DeclarationStatus.Validated))
            throw new DomainException($"Declarația este „{DeclarationStatus.NameOf(d.Status)}” și nu se mai modifică. Generați o versiune nouă sau o corectare.");
        var manual = manualRows.Select(r =>
        {
            var unknown = r.Keys.Where(k => !k.StartsWith('@') && !Irm19.Columns.Contains(k)).ToList();
            if (unknown.Count > 0) throw new ValidationException([$"Coloane necunoscute în IRM19: {string.Join(", ", unknown)}."]);
            var x = new Dictionary<string, string>(r) { [Irm19.ManualKey] = "1" };
            x[Irm19.SourceKey] = "introdus manual";
            return x;
        });
        var auto = (d.Annexes.GetValueOrDefault(Irm19.Annex) ?? []).Where(r => r.GetValueOrDefault(Irm19.ManualKey) != "1");
        d.Annexes[Irm19.Annex] = Irm19Number(auto.Concat(manual));
        d.Issues = await CheckAsync(d);
        d.Status = DeclarationStatus.Generated;
        await SaveAsync(d, "update_rows", note, ct);
        return await GetAsync(companyId, id, ct);
    }

    public async Task<TaxDeclaration> SaveAnnexRowsAsync(Guid companyId, Guid id, string annex, IReadOnlyList<Dictionary<string, string>> rows, string? note,
        CancellationToken ct = default)
    {
        Demand(session, Permissions.GenerateDeclarations);
        var d = await GetAsync(companyId, id, ct);
        var def = RowAnnexes.Get(d.FormCode, annex) ?? throw new DomainException($"{d.FormCode} nu are anexa „{annex}” completată în program.");
        if (d.Status is not (DeclarationStatus.Draft or DeclarationStatus.Generated or DeclarationStatus.Validated))
            throw new DomainException($"Declarația este „{DeclarationStatus.NameOf(d.Status)}” și nu se mai modifică. Generați o versiune nouă sau o corectare.");
        var (normalized, errors) = RowAnnexes.Normalize(def, rows);
        if (errors.Count > 0) throw new ValidationException(errors);
        d.Annexes[def.Name] = normalized;
        var form = TaxForms.Get(d.FormCode);
        RowAnnexes.ApplyTotals(d.FormCode, d.Boxes, d.Annexes);
        TaxForms.ApplyFormulas(form, d.Boxes);
        d.Issues = await CheckAsync(d);
        d.Status = DeclarationStatus.Generated;
        await SaveAsync(d, "update_rows", note, ct);
        return await GetAsync(companyId, id, ct);
    }

    // ------------------------------------------------------------------ verificări

    private async Task<List<DeclarationIssue>> CheckAsync(TaxDeclaration d)
    {
        var issues = new List<DeclarationIssue>();
        void Block(string t) => issues.Add(new DeclarationIssue(true, t));
        void Warn(string t) => issues.Add(new DeclarationIssue(false, t));
        var form = TaxForms.Get(d.FormCode);
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (d.PeriodStart > today && !form.EventBased) Block("Perioada fiscală este mai mare decât perioada fiscală curentă.");

        await using var c = await db.OpenAsync();
        var co = await c.QuerySingleAsync<(string Name, string? FiscalCode, string? Cuatm, string? Caem, string? CnasCode, bool IsVatPayer,
            string? Phone, string? Email, string? TaxInspectorate, string TaxRegime, string? ItParkCode)>(
            "select name, fiscal_code, cuatm, caem, cnas_code, is_vat_payer, phone, email, tax_inspectorate, tax_regime, it_park_code from core.company where id=@id",
            new { id = d.CompanyId });
        if (string.IsNullOrEmpty(co.FiscalCode)) Block("Firma nu are cod fiscal (IDNO).");
        var drafts = await c.ExecuteScalarAsync<int>("""
            select count(*) from doc.document where company_id=@co and doc_date between @f and @t and status='draft' and not is_marked_deleted
            """, new { co = d.CompanyId, f = d.PeriodStart, t = d.PeriodEnd });
        if (drafts > 0 && !form.EventBased) Warn($"În perioadă există {drafts} documente necontabilizate; ele nu intră în declarație.");

        switch (d.FormCode)
        {
            case "TVA12":
                if (!co.IsVatPayer) Warn("Firma nu este înregistrată ca plătitor de TVA: declarația se prezintă doar în cazurile art.94 lit.c), e), f) și art.103 alin.(1) pct.29) din Codul fiscal.");
                if (d["12"] != d["1"] + d["3"] + d["5"] + d["6"]) Block("Boxa 12 nu corespunde sumei boxelor 1, 3, 5 și 6.");
                if (d["13"] != d["2"] + d["4"] + d["8"] + d["11"]) Block("Boxa 13 nu corespunde sumei boxelor 2, 4, 8 și 11.");
                if (d["20"] != d["15"] + d["17"] + d["18"] + d["19"]) Block("Boxa 20 nu corespunde sumei boxelor 15, 17, 18 și 19.");
                foreach (var (annex, codeCol) in new[] { ("TVA FACT — Lista facturilor fiscale primite", "C/f al furnizorului"), ("TVA LIVR — Lista facturilor fiscale eliberate", "C/f al beneficiarului") })
                    foreach (var r in d.Annexes.GetValueOrDefault(annex) ?? [])
                    {
                        var miss = new[] { (codeCol, "codul fiscal"), ("Data eliberării", "data eliberării"), ("Seria", "seria"), ("Numărul", "numărul") }
                            .Where(x => string.IsNullOrWhiteSpace(r.GetValueOrDefault(x.Item1))).Select(x => x.Item2).ToList();
                        if (miss.Count > 0) Block($"{annex.Split(' ')[0]} {annex.Split(' ')[1]}, rândul {r["Nr."]}: nu este completat(ă) {string.Join(", ", miss)}.");
                    }
                {
                    var v = await new VatReports(db, session).SummaryAsync(d.CompanyId, d.PeriodStart, d.PeriodEnd);
                    if (v.OtherCredit != 0) Warn($"TVA calculată din alte documente (operații manuale, import): {v.OtherCredit:0.00} — verificați boxa 11 (ajustări).");
                    if (v.OtherDebit != 0) Warn($"TVA dedusă din alte documente (operații manuale, import): {v.OtherDebit:0.00} — verificați boxele 17/18.");
                    foreach (var n in v.Notes) Warn(n);
                }
                if (d["24"] > 0 && d["24"] > d["20"] - d["13"]) Block("Boxa 24 (TVA spre restituire) depășește excedentul TVA spre deducere (20 – 13).");
                break;
            case "VEN12":
                if (d["110"] == 0) Block("Rândul 110 (cota impozitului pe venit) nu este completat.");
                if (d["080"] > Math.Max(d["040"] - d["050"] - d["060"], 0)) Block("Rândul 080 depășește suma din rândul 070.");
                if (d["040"] > 0 && d["050"] > decimal.Round(d["040"] * 0.05m, 2)) Block("Rândul 050 depășește limita (rândul 040 × 5%).");
                if (d["040"] > 0 && d["060"] > decimal.Round(d["040"] * 0.002m, 2)) Block("Rândul 060 depășește limita (rândul 040 × 0,2%).");
                if (d["020"] == 0 && d["030"] == 0) Warn("Ajustările fiscale (rândurile 020, 030 — anexele 1D, 2D) sunt zero: verificați dacă nu există venituri/cheltuieli de ajustat (filele „Anexa 1D”, „Anexa 2D”).");
                if (d["2.1D.03045.4"] > d["2.1D.03043.4"])
                    Warn($"Anexa 2.1D: cheltuielile de reprezentanță ({d["2.1D.03045.4"]:N2}) depășesc limita de {d["2.1D.03043.3"]:0.##}% din venitul brut ({d["2.1D.03043.4"]:N2}); diferența se adaugă la venitul impozabil prin rândul 0304 din anexa 2D.");
                if (d["7D.16018"] > 0 && d["7D.16012"] == 0) Block("Anexa 7D: impozitul achitat în străinătate (16018) este completat, dar venitul obținut în străinătate (16012) nu.");
                if (d["7D.16012"] > 0)
                {
                    Warn("Anexa 7D: codul țării de unde a provenit venitul (rândul 16011) se indică direct în formularul oficial — programul nu îl păstrează; pentru mai multe țări programul calculează doar coloana „Total”.");
                    if (d["7D.16014"] > d["090"]) Block("Anexa 7D: venitul impozabil din străinătate (16014) depășește venitul impozabil total (rândul 090).");
                }
                foreach (var (blocking, text) in RowAnnexes.Check(d.FormCode, code => d[code], d.Annexes))
                    if (blocking) Block(text); else Warn(text);
                if (d["8D.1.2503"] + d["8D.1.2506"] + d["8D.1.2509"] + d["8D.1.2512"] + d["8D.2.2503"] + d["8D.2.2506"] + d["8D.2.2509"] + d["8D.2.2512"] == 0 && d["150"] > 0)
                    Warn("Anexa 8D (impozitul de achitat în rate în anul următor, art.84 CF) nu este completată.");
                if (d["0101"] == 0 && d["0102"] == 0) Warn("Nu există venituri și cheltuieli în anul declarat.");
                break;
            case "IPC21":
                foreach (var r in Ipc21Sources.Rows.Where(r => r.Tax))
                    if (d[$"{r.Row}.5"] > d[$"{r.Row}.4"]) Block($"Tabelul nr.1, codul {r.Row} ({r.Source}): impozitul reținut (col.5) depășește venitul (col.4).");
                foreach (var r in Ipc21Sources.Rows.Where(r => r.Tax && r.Row is not ("51" or "52" or "53" or "54" or "55" or "56")))
                    if (d[$"{r.Row}.4"] > 0 && d[$"{r.Row}.5"] == 0) Warn($"Tabelul nr.1, codul {r.Row} ({r.Source}): venit fără impozit reținut — verificați dacă reținerea nu se aplică.");
                foreach (var y in new[] { "2023", "2024", "2025" })
                {
                    if (d[$"T1.1.{y}.4"] > 0 && d[$"T1.1.{y}.3"] <= 0) Block($"Tabelul nr.1.1, anul {y}: lipsește profitul până la impozitare (col.3) pentru dividendele achitate.");
                    if (d[$"T1.1.{y}.4"] > 0 && d[$"T1.1.{y}.6"] == 0) Warn($"Tabelul nr.1.1, anul {y}: col.6 (rândul 170 din VEN12) nu este completată.");
                }
                if (co.TaxRegime == "it_park" && new[] { "2023", "2024", "2025" }.Any(y => d[$"T1.1.{y}.4"] != 0))
                    Block("Tabelul nr.1.1 nu se completează de rezidenții parcurilor IT (instrucțiunea, Tabelul nr.1.1; art.87 alin.(11) CF).");
                if (d["42.4"] + d["54.4"] > 0 && new[] { "2023", "2024", "2025" }.All(y => d[$"T1.1.{y}.4"] == 0) && co.TaxRegime != "it_park")
                    Warn("S-au declarat dividende (codurile 42, 54): dacă sunt din profitul anilor 2023–2025, completați Tabelul nr.1.1.");
                if (string.IsNullOrEmpty(co.Cuatm)) Warn("Firma nu are codul localității (CUATM) — Organizații → Date fiscale.");
                if (string.IsNullOrEmpty(co.Caem)) Warn("Firma nu are codul genului principal de activitate (CAEM).");
                if (string.IsNullOrEmpty(co.CnasCode)) Warn("Firma nu are codul CNAS.");
                var table = d.Annexes.GetValueOrDefault("Tabelul nr.2 — persoanele asigurate") ?? [];
                if (table.Count == 0) Warn("Nu există calcule de salarii contabilizate pentru luna declarată.");
                foreach (var r in table)
                {
                    if (string.IsNullOrEmpty(r["IDNP"])) Block($"Tabelul nr.2, {r["Numele, prenumele"]}: lipsește IDNP.");
                    var miss = new[] { ("CPAS", "CPAS"), ("Categoria", "categoria persoanei asigurate"), ("Codul funcției", "codul funcției") }
                        .Where(x => string.IsNullOrEmpty(r[x.Item1])).Select(x => x.Item2).ToList();
                    if (miss.Count > 0) Warn($"Tabelul nr.2, {r["Numele, prenumele"]}: lipsește {string.Join(", ", miss)} (fișa angajatului).");
                }
                break;
            case "IU17":
                if (co.TaxRegime != "it_park") Warn("Firma nu are regimul fiscal „rezident al parcului IT” (Organizații → Date fiscale); IU17 se prezintă de rezidenții parcurilor IT.");
                if (string.IsNullOrWhiteSpace(co.ItParkCode)) Block("Lipsește codul de înregistrare al rezidentului parcului (Organizații → Date fiscale).");
                if (string.IsNullOrEmpty(co.Cuatm)) Warn("Firma nu are codul localității (CUATM) — Organizații → Date fiscale.");
                if (string.IsNullOrEmpty(co.Caem)) Warn("Firma nu are genul principal de activitate (CAEM).");
                if (string.IsNullOrEmpty(co.TaxInspectorate)) Warn("Nu este indicată subdiviziunea Serviciului Fiscal de Stat (Organizații → inspectoratul fiscal).");
                if (d["020.4"] <= 0) Block("Codul 020 col.4: nu este indicat salariul mediu lunar pe economie prognozat pentru anul de gestiune.");
                if (d["010.3"] != d["011.3"] + d["012.3"]) Block("Codul 010 col.3 nu corespunde sumei codurilor 011 și 012.");
                if (d["030.6"] != Math.Max(d["010.6"], d["020.6"])) Block("Codul 030 col.6 nu este maximul dintre codurile 010 și 020 col.6.");
                if (d["010.3"] > 0 && d["A2.3"] == 0) Warn("Anexa, rândul 2: nu este indicat venitul din activitățile permise în parc (art.8 al Legii parcurilor IT).");
                if (d["A2.3"] > d["A1.3"] || d["A2.4"] > d["A1.4"]) Block("Anexa: venitul din activitățile permise în parc (rândul 2) depășește venitul din vânzări (rândul 1).");
                {
                    var paid = await c.ExecuteScalarAsync<int>("""
                        select count(distinct l.employee_id) from doc.payroll_line l join doc.document dd on dd.id = l.document_id
                          join doc.payroll_header h on h.document_id = dd.id
                         where dd.company_id = @co and dd.doc_type = 'payroll' and dd.status = 'posted' and not dd.is_marked_deleted and h.month = @m
                        """, new { co = d.CompanyId, m = d.PeriodStart });
                    if (paid > 0 && paid != (int)d["020.3"])
                        Warn($"Codul 020: {d["020.3"]:0} salariați după fișe, dar calculul salariului lunii are {paid} angajați — verificați datele de angajare / eliberare.");
                }
                break;
            case "ISAPTI17":
                if (co.TaxRegime != "it_park") Warn("Firma nu are regimul fiscal „rezident al parcului IT” (Organizații → Date fiscale); ISAPTI17 se prezintă de rezidenții parcurilor IT.");
                if (string.IsNullOrWhiteSpace(co.ItParkCode)) Block("Lipsește codul de înregistrare al rezidentului parcului (Organizații → Date fiscale).");
                if (string.IsNullOrEmpty(co.Cuatm)) Warn("Firma nu are codul localității (CUATM) — Organizații → Date fiscale.");
                if (string.IsNullOrEmpty(co.Caem)) Warn("Firma nu are genul principal de activitate (CAEM).");
                if (string.IsNullOrEmpty(co.TaxInspectorate)) Warn("Nu este indicată subdiviziunea Serviciului Fiscal de Stat (Organizații → inspectoratul fiscal).");
                var isa = d.Annexes.GetValueOrDefault(Isapti17.Annex) ?? [];
                if (isa.Count == 0) Warn("Nu există calcule de salarii contabilizate în anul declarat.");
                foreach (var r in isa)
                    foreach (var (blocking, text) in Isapti17.Check(r)) issues.Add(new DeclarationIssue(blocking, text));
                if (d["NR"] != isa.Count) Block("Numărul de înscrieri nu corespunde rândurilor notei.");
                if (d["CTRL"] != isa.Sum(r => decimal.Parse(r[Isapti17.Income], System.Globalization.CultureInfo.InvariantCulture)))
                    Block("Suma de control nu corespunde sumei col.4.");
                break;
            case "IALS21":
                if (string.IsNullOrEmpty(co.Cuatm)) Warn("Firma nu are codul localității (CUATM) — Organizații → Date fiscale.");
                if (string.IsNullOrEmpty(co.Caem)) Warn("Firma nu are codul genului principal de activitate (CAEM).");
                if (string.IsNullOrEmpty(co.TaxInspectorate)) Warn("Nu este indicată subdiviziunea Serviciului Fiscal de Stat (Organizații → inspectoratul fiscal).");
                var ials = d.Annexes.GetValueOrDefault(Ials21.Annex) ?? [];
                if (ials.Count == 0) Warn("Nu există calcule de salarii contabilizate în anul declarat.");
                foreach (var r in ials)
                {
                    var who = $"Rândul {r[Ials21.Nr]} ({r[Ials21.Name]})";
                    if (r[Ials21.FiscalCode] is not { Length: 13 } fc || !fc.All(char.IsDigit)) Block($"{who}: lipsește codul fiscal (IDNP) al angajatului (col.2).");
                    if (r[Ials21.Sm] != "0.00" && r[Ials21.SpouseCode].Length == 0)
                        Block($"{who}: beneficiază de scutirea pentru soț (soție) — se indică codul fiscal al soțului (soției) în col.4 (fișa angajatului).");
                    if (r[Ials21.Country] is { Length: > 0 } cc && !Ials21.CountryCodes.Contains(cc))
                        Block($"{who}: codul țării {cc} nu există în Clasificatorul codurilor țărilor (anexa nr.3).");
                    var nCodes = Ials21.SplitCodes(r.GetValueOrDefault("@nCodes")).Count;
                    if (r[Ials21.N] != "0.00" && nCodes < int.Parse(r.GetValueOrDefault("@dependents") ?? "0"))
                        Block($"{who}: scutirea pentru {r.GetValueOrDefault("@dependents")} persoane întreținute cere codurile lor fiscale în anexă ({nCodes} indicate în fișa angajatului).");
                    if (r.GetValueOrDefault("@exact") == "0")
                        Warn($"{who}: scutirile din calculele de salariu nu corespund fișei actuale a angajatului; defalcarea pe P / M / Sm / N trebuie verificată.");
                }
                if (d["T13"] != d["T8"] + d["T9"] + d["T10"] + d["T11"] + d["T12"]) Block("Col.13 nu corespunde sumei col.8–12.");
                if (d["CTRL"] != ials.Sum(r => decimal.Parse(r[Ials21.Tax], System.Globalization.CultureInfo.InvariantCulture)))
                    Block("Suma de control nu corespunde sumei col.16.");
                break;
            case "IRM19":
                if (string.IsNullOrWhiteSpace(co.Phone) && string.IsNullOrWhiteSpace(co.Email))
                    Block("Datele de contact (telefon, e-mail) sunt obligatorii (instrucțiunea, pct.8) — Organizații → telefonul și e-mailul firmei.");
                if (string.IsNullOrEmpty(co.CnasCode)) Warn("Firma nu are codul CNAS (antetul formularului).");
                if (string.IsNullOrEmpty(co.TaxInspectorate)) Warn("Nu este indicată subdiviziunea Serviciului Fiscal de Stat (Organizații → inspectoratul fiscal).");
                var irm = d.Annexes.GetValueOrDefault(Irm19.Annex) ?? [];
                if (irm.Count == 0) Warn("În interval nu există angajări, eliberări sau alte înscrieri (fișele angajaților; înscrierile manuale).");
                foreach (var r in irm)
                {
                    foreach (var (blocking, text) in Irm19.Check(r)) issues.Add(new DeclarationIssue(blocking, text));
                    if (Irm19.EventDate(r) is { } ev && Irm19.DeadlineFor(ev) < today && d.Status is not (DeclarationStatus.Submitted or DeclarationStatus.Accepted))
                        Warn($"Rândul {r[Irm19.Nr]} ({r[Irm19.Name]}): termenul de prezentare ({Irm19.Date(Irm19.DeadlineFor(ev))}) a expirat.");
                }
                // aceeași înscriere prezentată deja într-o altă informație IRM19 (ultima versiune necorectată a fiecărui interval)
                var others = (await c.QueryAsync<Row>(Select + """
                     where d.company_id=@co and d.form_code='IRM19' and d.period_start<>@start and d.status <> 'corrected'
                       and d.version = (select max(x.version) from tax.declaration x where x.company_id=d.company_id and x.form_code=d.form_code and x.period_start=d.period_start)
                    """, new { co = d.CompanyId, start = d.PeriodStart })).Select(x => x.ToModel()).ToList();
                static string Key(Dictionary<string, string> r) => string.Join('|', r.GetValueOrDefault(Irm19.Idnp), r.GetValueOrDefault(Irm19.Relation),
                    r.GetValueOrDefault(Irm19.RelationDate), r.GetValueOrDefault(Irm19.Category), r.GetValueOrDefault(Irm19.From), r.GetValueOrDefault(Irm19.Function));
                foreach (var r in irm)
                    if (others.FirstOrDefault(o => (o.Annexes.GetValueOrDefault(Irm19.Annex) ?? []).Any(x => Key(x) == Key(r))) is { } dup)
                        Warn($"Rândul {r[Irm19.Nr]} ({r[Irm19.Name]}) apare deja în IRM19 {dup.PeriodStart:dd.MM.yyyy}–{dup.PeriodEnd:dd.MM.yyyy} (versiunea {dup.Version}, {DeclarationStatus.NameOf(dup.Status)}).");
                break;
        }
        return issues;
    }

    // ------------------------------------------------------------------ modificări și stări

    public async Task<TaxDeclaration> SaveManualAsync(Guid companyId, Guid id, IReadOnlyDictionary<string, decimal> manual, string? note, CancellationToken ct = default)
    {
        Demand(session, Permissions.GenerateDeclarations);
        var d = await GetAsync(companyId, id, ct);
        if (d.Status is not (DeclarationStatus.Draft or DeclarationStatus.Generated or DeclarationStatus.Validated))
            throw new DomainException($"Declarația este „{DeclarationStatus.NameOf(d.Status)}” și nu se mai modifică. Generați o versiune nouă sau o corectare.");
        var form = TaxForms.Get(d.FormCode);
        foreach (var (code, value) in manual)
        {
            if (form.Boxes.FirstOrDefault(b => b.Code == code) is not { Kind: BoxKind.Manual })
                throw new DomainException($"Boxa {code} nu se completează manual.");
            d.Boxes[code] = new BoxValue { Code = code, Value = decimal.Round(value, 2, MidpointRounding.AwayFromZero), Source = "introdus manual" };
        }
        TaxForms.ApplyFormulas(form, d.Boxes);
        d.Issues = await CheckAsync(d);
        d.Status = DeclarationStatus.Generated;
        await SaveAsync(d, "update_manual", note, ct);
        return await GetAsync(companyId, id, ct);
    }

    public async Task<TaxDeclaration> ValidateAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        Demand(session, Permissions.ValidateDeclarations);
        var d = await GetAsync(companyId, id, ct);
        if (d.Status is not (DeclarationStatus.Generated or DeclarationStatus.Validated or DeclarationStatus.Draft))
            throw new DomainException($"Declarația este „{DeclarationStatus.NameOf(d.Status)}”.");
        d.Issues = await CheckAsync(d);
        d.Status = d.HasBlocking ? DeclarationStatus.Generated : DeclarationStatus.Validated;
        await SaveAsync(d, "validate", d.Note, ct);
        return await GetAsync(companyId, id, ct);
    }

    public async Task<TaxDeclaration> SetStatusAsync(Guid companyId, Guid id, string status, string? submissionRef, CancellationToken ct = default)
    {
        var d = await GetAsync(companyId, id, ct);
        var allowed = (d.Status, status) switch
        {
            (DeclarationStatus.Validated, DeclarationStatus.Ready) => Permissions.ValidateDeclarations,
            (DeclarationStatus.Ready, DeclarationStatus.Validated) => Permissions.ValidateDeclarations,
            (DeclarationStatus.Ready, DeclarationStatus.Submitted) => Permissions.SubmitDeclarations,
            (DeclarationStatus.Submitted, DeclarationStatus.Accepted) => Permissions.SubmitDeclarations,
            (DeclarationStatus.Submitted, DeclarationStatus.Rejected) => Permissions.SubmitDeclarations,
            _ => null,
        } ?? throw new DomainException($"Trecerea din „{DeclarationStatus.NameOf(d.Status)}” în „{DeclarationStatus.NameOf(status)}” nu este permisă.");
        Demand(session, allowed);
        if (status is DeclarationStatus.Submitted or DeclarationStatus.Accepted or DeclarationStatus.Rejected && string.IsNullOrWhiteSpace(submissionRef))
            throw new ValidationException(["Introduceți referința primită din sistemul SFS (numărul de înregistrare / confirmarea). Programul nu transmite declarația și nu o consideră transmisă fără confirmare."]);
        if (status == DeclarationStatus.Ready && d.HasBlocking) throw new DomainException("Declarația are erori blocante.");
        d.Status = status;
        if (!string.IsNullOrWhiteSpace(submissionRef)) d.SubmissionRef = submissionRef.Trim();
        await SaveAsync(d, "status_" + status, d.Note, ct);
        return await GetAsync(companyId, id, ct);
    }

    private async Task SaveAsync(TaxDeclaration d, string action, string? note, CancellationToken ct)
    {
        var user = session.RequireUser();
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, d.CompanyId);
            await c.ExecuteAsync("""
                update tax.declaration set data=@data::jsonb, annexes=@annexes::jsonb, issues=@issues::jsonb, status=@Status, submission_ref=@SubmissionRef, note=@note,
                       status_at=now(), status_by=@uid
                 where id=@Id and company_id=@CompanyId
                """, new
            {
                d.Id, d.CompanyId, d.Status, d.SubmissionRef, note, uid = user.Id,
                data = JsonSerializer.Serialize(d.Boxes, Json), annexes = JsonSerializer.Serialize(d.Annexes, Json), issues = JsonSerializer.Serialize(d.Issues, Json),
            }, tx);
            await Audit.WriteAsync(c, tx, user.Id, d.CompanyId, action, "tax_declaration", d.Id.ToString(), null,
                new { form = d.FormCode, period = d.PeriodStart.ToString("yyyy-MM"), d.Version, d.Status, d.SubmissionRef }, session.ClientInfo);
        }, ct: ct);
    }

    // ------------------------------------------------------------------ calendar

    public async Task<IReadOnlyList<TaxCalendarRow>> CalendarAsync(Guid companyId, int year, CancellationToken ct = default)
    {
        var company = await new CompanyService(db, session).GetAsync(companyId, ct);
        var list = await ListAsync(companyId, ct);
        var rows = new List<TaxCalendarRow>();
        foreach (var f in TaxForms.For(company))
        {
            if (f.EventBased)
            {
                rows.AddRange(await Irm19CalendarAsync(companyId, year, f, list, ct));
                continue;
            }
            var periods = f.Monthly ? Enumerable.Range(1, 12).Select(m => new DateOnly(year, m, 1)) : [new DateOnly(year, 1, 1)];
            foreach (var p in periods)
            {
                var end = f.Monthly ? p.AddMonths(1).AddDays(-1) : new DateOnly(year, 12, 31);
                var latest = list.Where(x => x.FormCode == f.Code && x.PeriodStart == p).OrderByDescending(x => x.Version).FirstOrDefault();
                rows.Add(new TaxCalendarRow(f.Code, f.Title, p, end, f.Deadline(end), f.Implemented, latest?.Status, latest?.Version, latest?.Id));
            }
        }
        return rows.OrderBy(r => r.Deadline).ThenBy(r => r.FormCode).ToList();
    }

    /// <summary>IRM19 în calendar: o zi cu evenimente (angajări, eliberări, funcții cu condiții speciale din fișele angajaților) = un rând,
    /// cu termenul de 10 zile lucrătoare; starea = ultima informație IRM19 al cărei interval cuprinde ziua.</summary>
    private async Task<IEnumerable<TaxCalendarRow>> Irm19CalendarAsync(Guid companyId, int year, TaxFormDef f, IReadOnlyList<DeclarationListItem> list, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        var days = await c.QueryAsync<DateOnly>("""
            select distinct x from ref.employee e join ref.analytic a on a.id = e.id,
                   unnest(array[e.hire_date, e.dismissal_date, e.special_function_date]) x
             where a.company_id = @co and not a.is_marked_deleted and x between @f and @t
            """, new { co = companyId, f = new DateOnly(year, 1, 1), t = new DateOnly(year, 12, 31) });
        return days.Select(day =>
        {
            var latest = list.Where(x => x.FormCode == f.Code && x.PeriodStart <= day && x.PeriodEnd >= day && x.Status != DeclarationStatus.Corrected)
                .OrderByDescending(x => x.GeneratedAt).FirstOrDefault();
            return new TaxCalendarRow(f.Code, f.Title, day, day, f.Deadline(day), true, latest?.Status, latest?.Version, latest?.Id);
        });
    }
}
