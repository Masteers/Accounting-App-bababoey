using System.Text.RegularExpressions;
using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Db;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Closing;

/// <summary>
/// Situațiile financiare pe o structură configurabilă (acc.report_line). Structura implicită se generează din planul de conturi
/// al firmei (clase și conturi sintetice), deci nu reproduce rândurile formularelor oficiale MF — acestea se pot configura.
/// </summary>
public sealed partial class FinancialReports(Database db, AppSession session) : IFinancialReports
{
    [GeneratedRegex(@"^([+-]?)(BAL|CT|DT|L):([0-9A-Za-zА-Яа-я.]+)$")]
    private static partial Regex Term();

    public static IReadOnlyList<string> ValidateFormula(string formula)
    {
        var errors = new List<string>();
        var parts = formula.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) errors.Add("Formula este goală.");
        foreach (var p in parts.Where(p => !Term().IsMatch(p)))
            errors.Add($"Termen invalid „{p}” (exemple: BAL:211, -BAL:311, CT:611, DT:711, L:A).");
        return errors;
    }

    public async Task<IReadOnlyList<ReportLine>> LinesAsync(Guid companyId, string report, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (await c.QueryAsync<ReportLine>("select id, report, sort, code, name, formula, is_total from acc.report_line where company_id=@companyId and report=@report order by sort",
            new { companyId, report })).AsList();
    }

    public async Task<int> EnsureDefaultsAsync(Guid companyId, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditChart);
        return await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            if (await c.ExecuteScalarAsync<bool>("select exists(select 1 from acc.report_line where company_id=@companyId)", new { companyId }, tx)) return 0;
            var synth = (await ChartService.LoadAsync(c, tx, companyId))
                .Where(a => !a.Code.Contains('.') && !a.IsOffBalance && a.Code.All(char.IsAsciiDigit) && a.Code != "000").ToList();
            var lines = new List<ReportLine>();
            var sort = 0;
            void Add(string report, string code, string name, string formula, bool total = false) =>
                lines.Add(new ReportLine { Id = Ids.New(), Report = report, Sort = sort += 10, Code = code, Name = name, Formula = formula, IsTotal = total });
            void Section(string code, string title, char cls, bool negate, string? extraName = null, string? extraFormula = null)
            {
                var codes = new List<string>();
                foreach (var a in synth.Where(a => a.Code[0] == cls))
                {
                    Add("BS", a.Code, $"{a.Code} {a.NameRo}", $"{(negate ? "-" : "")}BAL:{a.Code}");
                    codes.Add(a.Code);
                }
                if (extraName is not null) { Add("BS", code + "X", extraName, extraFormula!); codes.Add(code + "X"); }
                Add("BS", code, title, codes.Count == 0 ? "L:" + code + "0" : string.Join(' ', codes.Select(x => "L:" + x)), true);
            }
            Section("A", "Total active imobilizate (clasa 1)", '1', false);
            Section("B", "Total active circulante (clasa 2, inclusiv costurile din clasa 8)", '2', false, "Costuri acumulate în conturile de gestiune (clasa 8)", "BAL:8");
            Add("BS", "TA", "TOTAL ACTIVE", "L:A L:B", true);
            Section("C", "Total capital propriu (clasa 3, inclusiv rezultatul neînchis)", '3', true, "Rezultatul perioadei încă neînchis (clasele 6 și 7)", "-BAL:6 -BAL:7");
            Section("D", "Total datorii pe termen lung (clasa 4)", '4', true);
            Section("E", "Total datorii curente (clasa 5)", '5', true);
            Add("BS", "TP", "TOTAL CAPITAL PROPRIU ȘI DATORII", "L:C L:D L:E", true);
            Add("BS", "DIF", "Control: diferența (sold neînchis pe contul auxiliar 000 etc.)", "L:TA -L:TP", true);

            sort = 0;
            var inc = synth.Where(a => a.Code[0] == '6').ToList();
            foreach (var a in inc) Add("PL", a.Code, $"{a.Code} {a.NameRo}", $"CT:{a.Code}");
            Add("PL", "V", "Total venituri", inc.Count == 0 ? "CT:6" : string.Join(' ', inc.Select(a => "L:" + a.Code)), true);
            var exp = synth.Where(a => a.Code[0] == '7' && a.Code != "731").ToList();
            foreach (var a in exp) Add("PL", a.Code, $"{a.Code} {a.NameRo}", $"DT:{a.Code}");
            Add("PL", "C", "Total cheltuieli (fără impozitul pe venit)", exp.Count == 0 ? "DT:7" : string.Join(' ', exp.Select(a => "L:" + a.Code)), true);
            Add("PL", "RB", "Rezultatul până la impozitare", "L:V -L:C", true);
            Add("PL", "731", "Cheltuieli privind impozitul pe venit", "DT:731");
            Add("PL", "RN", "Rezultatul net (profit + / pierdere −)", "L:RB -L:731", true);

            foreach (var l in lines)
                await c.ExecuteAsync("insert into acc.report_line (id, company_id, report, sort, code, name, formula, is_total) values (@Id, @companyId, @Report, @Sort, @Code, @Name, @Formula, @IsTotal)",
                    new { l.Id, companyId, l.Report, l.Sort, l.Code, l.Name, l.Formula, l.IsTotal }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "report_lines_defaults", "report_line", null, null, new { lines = lines.Count }, session.ClientInfo);
            return lines.Count;
        }, ct: ct);
    }

    public async Task<ReportLine> SaveLineAsync(Guid companyId, ReportLine line, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditChart);
        var errors = ValidateFormula(line.Formula).ToList();
        if (string.IsNullOrWhiteSpace(line.Code)) errors.Add("Codul liniei este obligatoriu.");
        if (string.IsNullOrWhiteSpace(line.Name)) errors.Add("Denumirea liniei este obligatorie.");
        if (line.Report is not ("BS" or "PL")) errors.Add("Raport necunoscut.");
        if (errors.Count > 0) throw new ValidationException(errors);
        try
        {
            return await db.InTransactionAsync(async (c, tx) =>
            {
                await Access.EnsureCompanyAsync(session, c, tx, companyId);
                if (line.Id == Guid.Empty) line.Id = Ids.New();
                await c.ExecuteAsync("""
                    insert into acc.report_line (id, company_id, report, sort, code, name, formula, is_total) values (@Id, @companyId, @Report, @Sort, @Code, @Name, @Formula, @IsTotal)
                    on conflict (id) do update set sort=excluded.sort, code=excluded.code, name=excluded.name, formula=excluded.formula, is_total=excluded.is_total
                    """, new { line.Id, companyId, line.Report, line.Sort, Code = line.Code.Trim(), Name = line.Name.Trim(), Formula = line.Formula.Trim(), line.IsTotal }, tx);
                await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "save_report_line", "report_line", line.Id.ToString(), null, line, session.ClientInfo);
                return line;
            }, ct: ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new ValidationException([$"Codul de linie {line.Code} există deja în raport."]);
        }
    }

    public async Task DeleteLineAsync(Guid companyId, Guid lineId, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditChart);
        await db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, companyId);
            await c.ExecuteAsync("delete from acc.report_line where id=@lineId and company_id=@companyId", new { lineId, companyId }, tx);
            await Audit.WriteAsync(c, tx, session.User!.Id, companyId, "delete_report_line", "report_line", lineId.ToString(), null, null, session.ClientInfo);
        }, ct);
    }

    /// <summary>Soldurile nete pe cont la sfârșitul zilei date; rulajele (fără corespondența cu 351) în interval.</summary>
    private static async Task<(Dictionary<string, decimal> Bal, Dictionary<string, (decimal Dt, decimal Ct)> Turn)> DataAsync(NpgsqlConnection c, Guid companyId, DateOnly from, DateOnly to)
    {
        var month = new DateOnly(to.Year, to.Month, 1);
        var bal = (await c.QueryAsync<(string Code, decimal Net)>("""
            with t as (
              select account_id a, dt - ct net from acc.turnover where company_id=@co and period < @month
              union all select debit_account_id, amount from acc.entry where company_id=@co and entry_date between @month and @to and debit_account_id is not null
              union all select credit_account_id, -amount from acc.entry where company_id=@co and entry_date between @month and @to and credit_account_id is not null)
            select ac.code, sum(net) from t join acc.account ac on ac.id = t.a group by ac.code
            """, new { co = companyId, month, to })).ToDictionary(x => x.Code, x => x.Net);
        var turn = (await c.QueryAsync<(string Code, decimal Dt, decimal Ct)>("""
            select ac.code, sum(case when e.debit_account_id = ac.id then e.amount else 0 end), sum(case when e.credit_account_id = ac.id then e.amount else 0 end)
              from acc.entry e join acc.account ac on ac.id in (e.debit_account_id, e.credit_account_id)
              left join acc.account d on d.id = e.debit_account_id left join acc.account k on k.id = e.credit_account_id
             where e.company_id=@co and e.entry_date between @from and @to
               and coalesce(d.code, '') not like '351%' and coalesce(k.code, '') not like '351%'
             group by ac.code
            """, new { co = companyId, from, to })).ToDictionary(x => x.Code, x => (x.Dt, x.Ct));
        return (bal, turn);
    }

    private static bool Match(string code, string prefix) => code == prefix || code.StartsWith(prefix + ".", StringComparison.Ordinal) || (prefix.Length < 3 && code.StartsWith(prefix, StringComparison.Ordinal));

    private static Dictionary<string, decimal> Evaluate(IReadOnlyList<ReportLine> lines, Dictionary<string, decimal> bal, Dictionary<string, (decimal Dt, decimal Ct)> turn, List<string> notes)
    {
        var byCode = lines.ToDictionary(l => l.Code);
        var values = new Dictionary<string, decimal>();
        var visiting = new HashSet<string>();
        decimal Value(string code)
        {
            if (values.TryGetValue(code, out var v)) return v;
            if (!byCode.TryGetValue(code, out var line)) { notes.Add($"Linia „{code}” referită într-o formulă nu există."); return 0; }
            if (!visiting.Add(code)) { notes.Add($"Referință circulară la linia „{code}”."); return 0; }
            decimal sum = 0;
            foreach (var part in line.Formula.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var m = Term().Match(part);
                if (!m.Success) { notes.Add($"Linia {code}: termen invalid „{part}”."); continue; }
                var sign = m.Groups[1].Value == "-" ? -1 : 1;
                var arg = m.Groups[3].Value;
                sum += sign * m.Groups[2].Value switch
                {
                    "BAL" => bal.Where(kv => Match(kv.Key, arg)).Sum(kv => kv.Value),
                    "CT" => turn.Where(kv => Match(kv.Key, arg)).Sum(kv => kv.Value.Ct - kv.Value.Dt),
                    "DT" => turn.Where(kv => Match(kv.Key, arg)).Sum(kv => kv.Value.Dt - kv.Value.Ct),
                    _ => Value(arg),
                };
            }
            visiting.Remove(code);
            return values[code] = sum;
        }
        foreach (var l in lines) Value(l.Code);
        return values;
    }

    public async Task<FinancialStatement> ComputeAsync(Guid companyId, string report, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        session.Demand(Permissions.ViewReports);
        if (from > to) throw new ValidationException(["Data de început este după data de sfârșit."]);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var lines = (await c.QueryAsync<ReportLine>("select id, report, sort, code, name, formula, is_total from acc.report_line where company_id=@companyId and report=@report order by sort",
            new { companyId, report })).AsList();
        var notes = new List<string>();
        if (lines.Count == 0) notes.Add("Structura raportului lipsește: folosiți „Structura implicită”.");
        Dictionary<string, decimal> cur, prev;
        if (report == "BS")
        {
            var (b1, t1) = await DataAsync(c, companyId, from, to);
            var (b0, t0) = await DataAsync(c, companyId, from.AddDays(-1), from.AddDays(-1));
            cur = Evaluate(lines, b1, t1, notes);
            prev = Evaluate(lines, b0, t0, []);
            if (cur.TryGetValue("DIF", out var dif) && dif != 0) notes.Add($"Totalul activelor diferă de total capital și datorii cu {dif:N2} lei (verificați contul auxiliar 000 și conturile 9xx).");
        }
        else
        {
            var (b1, t1) = await DataAsync(c, companyId, from, to);
            var (b0, t0) = await DataAsync(c, companyId, from.AddYears(-1), to.AddYears(-1));
            cur = Evaluate(lines, b1, t1, notes);
            prev = Evaluate(lines, b0, t0, []);
        }
        notes.Add("Structura implicită este generată din planul de conturi (clase și conturi sintetice); pentru depunere, adaptați liniile la formularul oficial în vigoare.");
        return new FinancialStatement(report, from, to,
            lines.Select(l => new FinancialRow(l.Code, l.Name, prev.GetValueOrDefault(l.Code), cur.GetValueOrDefault(l.Code), l.IsTotal)).ToList(), notes.Distinct().ToList());
    }

    public async Task<IReadOnlyList<LedgerRow>> GeneralLedgerAsync(Guid companyId, Guid accountId, int year, CancellationToken ct = default)
    {
        var rep = new ReportService(db, session);
        var list = new List<LedgerRow>();
        for (var m = 1; m <= 12; m++)
        {
            var first = new DateOnly(year, m, 1);
            var tb = await rep.TrialBalanceAsync(companyId, first, first.AddMonths(1).AddDays(-1), maxLevel: 9, ct: ct);
            var r = tb.Rows.FirstOrDefault(x => x.AccountId == accountId);
            list.Add(r is null ? new LedgerRow(m, 0, 0, 0, 0, 0, 0) : new LedgerRow(m, r.OpeningDt, r.OpeningCt, r.TurnoverDt, r.TurnoverCt, r.ClosingDt, r.ClosingCt));
        }
        return list;
    }

    public async Task<IReadOnlyList<CorrespondenceRow>> CorrespondenceAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        session.Demand(Permissions.ViewReports);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return (await c.QueryAsync<CorrespondenceRow>("""
            select coalesce(split_part(d.code, '.', 1), '—') as debit, coalesce(split_part(k.code, '.', 1), '—') as credit, sum(e.amount) as amount
              from acc.entry e left join acc.account d on d.id = e.debit_account_id left join acc.account k on k.id = e.credit_account_id
             where e.company_id=@companyId and e.entry_date between @from and @to
             group by 1, 2 order by 1, 2
            """, new { companyId, from, to })).AsList();
    }
}
