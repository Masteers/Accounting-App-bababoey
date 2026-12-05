using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.BankCash;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Payroll;

public sealed class PayrollService(Database db, AppSession session) : IPayrollService
{
    /// <summary>
    /// Valorile implicite, marcate „de verificat”: cele mai citate în sursele publice consultate la 2026-11-30
    /// (12% impozit pe venit, 9% CNAM angajat, 24% CNAS angajator, scutire personală 29 700 lei/an, majorată 34 620, soț 21 780,
    /// persoană întreținută 9 900, plafon 360 000 lei/an). Sursele nu sunt texte oficiale și unele diferă (ex. 27 900) —
    /// utilizatorul trebuie să le confirme în Service → Parametrii de salarizare.
    /// </summary>
    public static readonly (string Key, string Name, decimal Value)[] Defaults =
    [
        ("income_tax_rate", "Cota impozitului pe venit, %", 12m),
        ("cnam_employee_rate", "Prima CNAM reținută de la angajat, %", 9m),
        ("cnas_employer_rate", "Contribuția CNAS a angajatorului, %", 24m),
        ("personal_exemption_year", "Scutirea personală, lei/an", 29700m),
        ("increased_exemption_year", "Scutirea personală majorată, lei/an", 34620m),
        ("spouse_exemption_year", "Scutirea pentru soț/soție, lei/an", 21780m),
        ("dependent_exemption_year", "Scutirea pentru o persoană întreținută, lei/an", 9900m),
        ("exemption_income_limit_year", "Plafonul venitului anual pentru scutiri, lei", 360000m),
    ];

    public const string DefaultSource = "valoare implicită — DE VERIFICAT cu Codul fiscal în vigoare";
    public const string Payable = "531.1", Cnas = "533.1.1", Cnam = "533.2", IncomeTax = "534.2.1";

    internal static async Task<PayrollRates> RatesAtAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, DateOnly date)
    {
        var rows = (await c.QueryAsync<(string Key, decimal Value)>("""
            select distinct on (key) key, value from core.payroll_param
             where company_id=@companyId and valid_from <= @date order by key, valid_from desc
            """, new { companyId, date }, tx)).ToDictionary(r => r.Key, r => r.Value);
        var missing = Defaults.Where(d => !rows.ContainsKey(d.Key)).Select(d => d.Name).ToList();
        if (missing.Count > 0)
            throw new DomainException($"Lipsesc parametrii de salarizare valabili la {date:dd.MM.yyyy}: {string.Join(", ", missing)}. " +
                                      "Completați-i în Service → Parametrii de salarizare.");
        return new PayrollRates(rows["income_tax_rate"], rows["cnam_employee_rate"], rows["cnas_employer_rate"], rows["personal_exemption_year"],
            rows["increased_exemption_year"], rows["spouse_exemption_year"], rows["dependent_exemption_year"], rows["exemption_income_limit_year"]);
    }

    public async Task<PayrollRates> RatesAtAsync(Guid companyId, DateOnly date, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await RatesAtAsync(c, null, companyId, date);
    }

    public async Task<IReadOnlyList<PayrollParam>> ParamsAsync(Guid companyId, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var rows = await c.QueryAsync<(string Key, DateOnly ValidFrom, decimal Value, string? Source)>(
            "select key, valid_from, value, source from core.payroll_param where company_id=@companyId order by key, valid_from desc", new { companyId });
        return rows.Select(r => new PayrollParam(r.Key, Defaults.FirstOrDefault(d => d.Key == r.Key).Name ?? r.Key, r.ValidFrom, r.Value, r.Source)).ToList();
    }

    public async Task SetParamAsync(Guid companyId, string key, DateOnly validFrom, decimal value, string? source, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditCompanies);
        if (Defaults.All(d => d.Key != key)) throw new ValidationException([$"Parametru necunoscut: {key}."]);
        if (value < 0 || decimal.Round(value, 4) != value) throw new ValidationException(["Valoarea trebuie să fie pozitivă, cu cel mult 4 zecimale."]);
        if (key.EndsWith("_rate") && value > 100) throw new ValidationException(["Cota nu poate depăși 100%."]);
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await c.ExecuteAsync("""
                insert into core.payroll_param (company_id, key, valid_from, value, source, changed_by) values (@companyId, @key, @validFrom, @value, @source, @uid)
                on conflict (company_id, key, valid_from) do update set value=excluded.value, source=excluded.source, changed_at=now(), changed_by=excluded.changed_by
                """, new { companyId, key, validFrom, value, source = string.IsNullOrWhiteSpace(source) ? null : source.Trim(), uid = session.User!.Id }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "set_payroll_param", "payroll_param", key, null,
                new { valid_from = validFrom.ToString("yyyy-MM-dd"), value, source }, session.ClientInfo);
        }, ct);
    }

    public async Task<int> EnsureDefaultsAsync(Guid companyId, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditCompanies);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            var n = 0;
            foreach (var (key, _, value) in Defaults)
                n += await c.ExecuteAsync("""
                    insert into core.payroll_param (company_id, key, valid_from, value, source, changed_by)
                    select @companyId, @key, date '2026-01-01', @value, @src, @uid
                     where not exists (select 1 from core.payroll_param where company_id=@companyId and key=@key)
                    """, new { companyId, key, value, src = DefaultSource, uid = session.User!.Id }, tx);
            if (n > 0)
                await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "payroll_defaults", "payroll_param", null, null, new { added = n }, session.ClientInfo);
            return n;
        }, ct: ct);
    }

    // ------------------------------------------------------------------ documente

    private sealed class HeaderRow
    {
        public DateOnly Month { get; set; }
        public Guid? PaymentAccountId { get; set; }
    }

    internal static async Task<PayrollDocument> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var type = await c.ExecuteScalarAsync<string?>("select doc_type from doc.document where id=@id and company_id=@companyId", new { id, companyId }, tx)
                   ?? throw new NotFoundException("Documentul");
        var h = await DocumentStore.LoadHeaderAsync(c, tx, companyId, id, type);
        var p = await c.QuerySingleAsync<HeaderRow>("select month, payment_account_id from doc.payroll_header where document_id=@id", new { id }, tx);
        var lines = await c.QueryAsync<PayrollLine>("""
            select employee_id, expense_account_id, norm_days, worked_days, base_salary, bonus, gross, cnam, exemption, income_tax, cnas, net
              from doc.payroll_line where document_id=@id order by line_no
            """, new { id }, tx);
        return new PayrollDocument { Header = h.ToHeader(), Month = p.Month, PaymentAccountId = p.PaymentAccountId, Lines = lines.AsList() };
    }

    public async Task<PayrollDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadAsync(c, null, companyId, id);
    }

    private sealed class EmpRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public decimal? BaseSalary { get; set; }
        public DateOnly? HireDate { get; set; }
        public DateOnly? DismissalDate { get; set; }
        public Guid? ExpenseAccountId { get; set; }
        public bool PersonalExemption { get; set; } = true;
        public bool IncreasedExemption { get; set; }
        public bool SpouseExemption { get; set; }
        public decimal Dependents { get; set; }
        public EmployeeExemptions Exemptions => new(PersonalExemption, IncreasedExemption, SpouseExemption, (int)Dependents);
    }

    private static async Task<Dictionary<Guid, EmpRow>> EmployeesAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId) =>
        (await c.QueryAsync<EmpRow>("""
            select a.id, a.name, e.base_salary, e.hire_date, e.dismissal_date, e.expense_account_id,
                   coalesce(e.personal_exemption, true) as personal_exemption, coalesce(e.increased_exemption, false) as increased_exemption,
                   coalesce(e.spouse_exemption, false) as spouse_exemption, coalesce(e.dependents, 0) as dependents
              from ref.analytic a left join ref.employee e on e.id = a.id
             where a.company_id=@companyId and a.kind_code='employee' and not a.is_marked_deleted
             order by a.name
            """, new { companyId }, tx)).ToDictionary(e => e.Id);

    public async Task<IReadOnlyList<PayrollLine>> FillAsync(Guid companyId, DateOnly month, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var first = new DateOnly(month.Year, month.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var rates = await RatesAtAsync(c, null, companyId, last);
        var norm = PayrollCalc.WeekdaysIn(first);
        var defaultExpense = await c.ExecuteScalarAsync<Guid?>("select id from acc.account where company_id=@companyId and code='713.1.1'", new { companyId });
        var list = new List<PayrollLine>();
        foreach (var e in (await EmployeesAsync(c, null, companyId)).Values)
        {
            if (e.HireDate is { } h && h > last) continue;
            if (e.DismissalDate is { } d && d < first) continue;
            var l = new PayrollLine
            {
                EmployeeId = e.Id, ExpenseAccountId = e.ExpenseAccountId ?? defaultExpense, NormDays = norm, WorkedDays = norm, BaseSalary = e.BaseSalary ?? 0,
            };
            PayrollCalc.Compute(l, rates, e.Exemptions);
            list.Add(l);
        }
        return list;
    }

    public async Task<IReadOnlyList<PayrollLine>> FillPaymentAsync(Guid companyId, DateOnly date, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var acc = await c.ExecuteScalarAsync<Guid?>("select id from acc.account where company_id=@companyId and code=@Payable", new { companyId, Payable })
                  ?? throw new DomainException($"Contul {Payable} lipsește din planul de conturi.");
        var owed = await c.QueryAsync<(Guid Emp, decimal Owed)>("""
            select emp, sum(amt) from (
              select ct_sc1 as emp, amount as amt from acc.entry where company_id=@companyId and credit_account_id=@acc and entry_date <= @date and ct_sc1 is not null
              union all
              select dt_sc1, -amount from acc.entry where company_id=@companyId and debit_account_id=@acc and entry_date <= @date and dt_sc1 is not null) x
             group by emp having sum(amt) > 0
            """, new { companyId, acc, date });
        return owed.Select(o => new PayrollLine { EmployeeId = o.Emp, Net = o.Owed }).ToList();
    }

    public async Task<PayrollDocument> SaveAsync(PayrollDocument doc, bool post, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        if (post) session.Demand(Permissions.PostDocuments);
        var h = doc.Header;
        if (!DocumentTypes.PayrollTypes.Contains(h.DocType)) throw new DomainException("Tip de document necunoscut.");
        doc.Month = new DateOnly(doc.Month == default ? h.DocDate.Year : doc.Month.Year, doc.Month == default ? h.DocDate.Month : doc.Month.Month, 1);
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, h.CompanyId);
            var e = new List<string>();
            if (doc.Lines.Count == 0) e.Add("Documentul nu are niciun rând.");
            if (doc.Lines.Select(l => l.EmployeeId).Distinct().Count() != doc.Lines.Count) e.Add("Același angajat apare de mai multe ori.");
            if (h.DocType == DocumentTypes.Payroll)
            {
                var rates = await RatesAtAsync(c, tx, h.CompanyId, doc.Month.AddMonths(1).AddDays(-1));
                var emps = await EmployeesAsync(c, tx, h.CompanyId);
                for (var i = 0; i < doc.Lines.Count; i++)
                {
                    var l = doc.Lines[i];
                    var p = $"Rândul {i + 1}: ";
                    if (l.EmployeeId is not { } eid || !emps.TryGetValue(eid, out var emp)) { e.Add(p + "indicați angajatul."); continue; }
                    if (l.ExpenseAccountId is null) e.Add(p + "indicați contul cheltuielilor salariale.");
                    if (l.WorkedDays < 0 || l.NormDays < 0 || (l.NormDays > 0 && l.WorkedDays > l.NormDays)) e.Add(p + "zilele lucrate nu pot depăși zilele normă.");
                    if (l.BaseSalary < 0 || l.Bonus < 0) e.Add(p + "sumele nu pot fi negative.");
                    PayrollCalc.Compute(l, rates, emp.Exemptions);   // calculul se refăce mereu pe server
                    if (l.Gross <= 0) e.Add(p + "salariul calculat este zero.");
                }
                // aceeași lună nu se calculează de două ori pentru un angajat
                var dup = await c.QueryAsync<string>("""
                    select a.name from doc.payroll_line l join doc.document d on d.id = l.document_id join doc.payroll_header ph on ph.document_id = d.id
                      join ref.analytic a on a.id = l.employee_id
                     where d.company_id=@co and d.doc_type='payroll' and d.status='posted' and ph.month=@m and d.id <> @id and l.employee_id = any(@emps)
                    """, new { co = h.CompanyId, m = doc.Month, id = h.IsNew ? Guid.Empty : h.Id, emps = doc.Lines.Where(l => l.EmployeeId is not null).Select(l => l.EmployeeId!.Value).ToArray() }, tx);
                e.AddRange(dup.Select(n => $"Salariul lui „{n}” pentru {doc.Month:MM.yyyy} este deja calculat în alt document."));
            }
            else
            {
                if (doc.PaymentAccountId is null) e.Add("Indicați contul din care se plătește (244.2 card, 241.1 casă, 242.1 bancă).");
                for (var i = 0; i < doc.Lines.Count; i++)
                {
                    var l = doc.Lines[i];
                    if (l.EmployeeId is null) e.Add($"Rândul {i + 1}: indicați angajatul.");
                    if (l.Net <= 0 || !Money.IsValidAmount(l.Net)) e.Add($"Rândul {i + 1}: suma plătită trebuie să fie pozitivă.");
                    l.Gross = l.Cnam = l.IncomeTax = l.Cnas = l.Exemption = 0;
                }
            }
            if (e.Count > 0) throw new ValidationException(e);

            var total = h.DocType == DocumentTypes.Payroll ? doc.Lines.Sum(l => l.Gross + l.Cnas) : doc.Lines.Sum(l => l.Net);
            var id = await DocumentStore.SaveHeaderAsync(c, tx, session, h, total, post);
            await c.ExecuteAsync("""
                delete from doc.payroll_line where document_id=@id;
                delete from doc.payroll_header where document_id=@id;
                insert into doc.payroll_header (document_id, month, payment_account_id) values (@id, @Month, @PaymentAccountId);
                """, new { id, doc.Month, doc.PaymentAccountId }, tx);
            var n = 0;
            foreach (var l in doc.Lines)
                await c.ExecuteAsync("""
                    insert into doc.payroll_line (document_id, line_no, employee_id, expense_account_id, norm_days, worked_days, base_salary, bonus, gross, cnam,
                           exemption, income_tax, cnas, net)
                    values (@id, @n, @EmployeeId, @ExpenseAccountId, @NormDays, @WorkedDays, @BaseSalary, @Bonus, @Gross, @Cnam, @Exemption, @IncomeTax, @Cnas, @Net)
                    """, new { id, n = ++n, l.EmployeeId, l.ExpenseAccountId, l.NormDays, l.WorkedDays, l.BaseSalary, l.Bonus, l.Gross, l.Cnam, l.Exemption,
                               l.IncomeTax, l.Cnas, l.Net }, tx);
            if (post) await PostingEngine.PostAsync(c, tx, session, h.CompanyId, id);
            return await LoadAsync(c, tx, h.CompanyId, id);
        }, ct: ct), h.Number, h.DocDate.Year);
    }

    public async Task<IReadOnlyList<PayrollSummaryRow>> SummaryAsync(Guid companyId, DateOnly month, CancellationToken ct = default)
    {
        session.Demand(Permissions.ViewReports);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var m = new DateOnly(month.Year, month.Month, 1);
        var end = m.AddMonths(1).AddDays(-1);
        var acc = await c.ExecuteScalarAsync<Guid?>("select id from acc.account where company_id=@companyId and code=@Payable", new { companyId, Payable });
        var rows = await c.QueryAsync<(Guid Emp, string Name, decimal Gross, decimal Cnam, decimal Tax, decimal Net, decimal Cnas, decimal Paid, decimal Owed)>("""
            with calc as (
              select l.employee_id, sum(l.gross) gross, sum(l.cnam) cnam, sum(l.income_tax) tax, sum(l.net) net, sum(l.cnas) cnas
                from doc.payroll_line l join doc.document d on d.id = l.document_id join doc.payroll_header h on h.document_id = d.id
               where d.company_id=@companyId and d.status='posted' and d.doc_type='payroll' and h.month=@m group by 1),
            paid as (
              select l.employee_id, sum(l.net) paid
                from doc.payroll_line l join doc.document d on d.id = l.document_id
               where d.company_id=@companyId and d.status='posted' and d.doc_type='payroll_payment' and d.doc_date between @m and @end group by 1),
            owed as (
              select emp, sum(amt) owed from (
                select ct_sc1 emp, amount amt from acc.entry where company_id=@companyId and credit_account_id=@acc and entry_date <= @end
                union all select dt_sc1, -amount from acc.entry where company_id=@companyId and debit_account_id=@acc and entry_date <= @end) x group by 1)
            select a.id, a.name, coalesce(c.gross,0), coalesce(c.cnam,0), coalesce(c.tax,0), coalesce(c.net,0), coalesce(c.cnas,0),
                   coalesce(p.paid,0), coalesce(o.owed,0)
              from ref.analytic a left join calc c on c.employee_id=a.id left join paid p on p.employee_id=a.id left join owed o on o.emp=a.id
             where a.company_id=@companyId and a.kind_code='employee' and (c.employee_id is not null or p.employee_id is not null or coalesce(o.owed,0) <> 0)
             order by a.name
            """, new { companyId, m, end, acc });
        return rows.Select(r => new PayrollSummaryRow(r.Emp, r.Name, r.Gross, r.Cnam, r.Tax, r.Net, r.Cnas, r.Paid, r.Owed)).ToList();
    }
}

/// <summary>Contabilizarea calculului și a plății salariului (conturile din înregistrările reale 1C).</summary>
internal sealed class PayrollPosting(string docType) : IPostingHandler
{
    public string DocType => docType;

    public async Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader h)
    {
        var d = await PayrollService.LoadAsync(c, tx, h.CompanyId, h.Id);
        var acc = (await ChartService.LoadAsync(c, tx, h.CompanyId)).ToDictionary(a => a.Code);
        var byId = acc.Values.ToDictionary(a => a.Id);
        Account A(string code) => acc.TryGetValue(code, out var a) ? a : throw new DomainException($"Contul {code} lipsește din planul de conturi.");
        var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where company_id=@CompanyId and kind_code='employee'", h, tx))
            .ToDictionary(x => x.Id, x => x.Name);
        Guid?[] Emp(Account a, Guid emp) => a.Subconto.Select(k => k == "employee" ? emp : (Guid?)null).ToArray();
        var payable = A(PayrollService.Payable);
        var result = new List<EntryLine>();
        var period = $"{d.Month:MM.yyyy}";
        foreach (var l in d.Lines)
        {
            var emp = l.EmployeeId!.Value;
            var name = names.GetValueOrDefault(emp, "");
            void Add(Account dt, Guid?[] dsc, Account ct, Guid?[] csc, decimal amount, string text)
            {
                if (amount != 0) result.Add(new EntryLine { DebitAccountId = dt.Id, DebitSubconto = dsc, CreditAccountId = ct.Id, CreditSubconto = csc, Amount = amount, Content = text });
            }
            if (h.DocType == DocumentTypes.Payroll)
            {
                var exp = byId[l.ExpenseAccountId!.Value];
                Add(exp, new Guid?[3], payable, Emp(payable, emp), l.Gross, $"Salariu calculat {period}: {name}");
                Add(exp, new Guid?[3], A(PayrollService.Cnas), new Guid?[3], l.Cnas, $"Contribuția CNAS a angajatorului {period}: {name}");
                Add(payable, Emp(payable, emp), A(PayrollService.IncomeTax), Emp(A(PayrollService.IncomeTax), emp), l.IncomeTax, $"Impozit pe venit reținut {period}: {name}");
                Add(payable, Emp(payable, emp), A(PayrollService.Cnam), new Guid?[3], l.Cnam, $"Prima CNAM reținută {period}: {name}");
            }
            else
            {
                var pay = byId[d.PaymentAccountId!.Value];
                Add(payable, Emp(payable, emp), pay, new Guid?[3], l.Net, $"Salariu plătit: {name}");
                // în planul 1C, 244.x (carduri) este cont valutar; plata salariilor se face în lei (MDL)
                if (pay.IsCurrency && result.Count > 0) { result[^1].CurrencyCode = "MDL"; result[^1].CurrencyAmount = l.Net; }
            }
        }
        return result;
    }
}
