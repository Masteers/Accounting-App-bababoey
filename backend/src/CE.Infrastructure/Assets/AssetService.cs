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

namespace CE.Infrastructure.Assets;

/// <summary>Datele unui mijloc fix necesare calculului (fișa din ref.fixed_asset + soldurile contabile).</summary>
internal sealed class AssetInfo
{
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? InventoryNo { get; set; }
    public DateOnly? CommissioningDate { get; set; }
    public string Method { get; set; } = "rate";
    public decimal? AnnualRate { get; set; }
    public decimal? UsefulLifeMonths { get; set; }
    public decimal ResidualValue { get; set; }
    public string StartRule { get; set; } = "next_month";
    public Guid? DepreciationAccountId { get; set; }
    public Guid? ExpenseAccountId { get; set; }
    public DateOnly? DisposalDate { get; set; }
    public bool NoDepreciation { get; set; }
    // din contabilitate
    public decimal Cost { get; set; }
    public decimal Accumulated { get; set; }
    public Guid? AssetAccountId { get; set; }
    public DateOnly? FirstDebit { get; set; }
}

internal static class AssetCalc
{
    /// <summary>Conturile mijloacelor fixe: 123.x (cu subconto „fixed_asset”); amortizarea: conturile de amortizare din fișe + 124.x.</summary>
    public static async Task<List<AssetInfo>> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, DateOnly through, Guid? excludeDocument = null)
    {
        var assets = (await c.QueryAsync<AssetInfo>("""
            select a.id, a.code, a.name, f.inventory_no, f.commissioning_date, coalesce(f.method, 'rate') as method, f.annual_rate, f.useful_life_months,
                   coalesce(f.residual_value, 0) as residual_value, coalesce(f.start_rule, 'next_month') as start_rule, f.depreciation_account_id,
                   f.expense_account_id, f.disposal_date, coalesce(f.no_depreciation, false) as no_depreciation
              from ref.analytic a left join ref.fixed_asset f on f.id = a.id
             where a.company_id = @companyId and a.kind_code = 'fixed_asset' and not a.is_marked_deleted
             order by a.code
            """, new { companyId }, tx)).ToDictionary(a => a.Id);
        // soldurile pe mijloace fixe: debit pe conturile 123.x (cost), credit pe conturile 124.x (amortizare); subconto 1 = mijlocul fix
        var rows = await c.QueryAsync<(Guid? Asset, string Root, Guid Account, decimal Net, DateOnly First)>("""
            select case when e.debit_account_id = a.id then e.dt_sc1 else e.ct_sc1 end as asset, left(a.code, 3) as root, a.id,
                   sum(case when e.debit_account_id = a.id then e.amount else -e.amount end), min(e.entry_date)
              from acc.entry e join acc.account a on a.id in (e.debit_account_id, e.credit_account_id)
             where e.company_id = @companyId and e.entry_date <= @through and left(a.code, 3) in ('123', '124')
               and (@ex::uuid is null or e.document_id <> @ex)
             group by 1, 2, 3
            """, new { companyId, through, ex = excludeDocument }, tx);
        foreach (var r in rows)
        {
            if (r.Asset is not { } assetId || !assets.TryGetValue(assetId, out var a)) continue;
            if (r.Root == "123")
            {
                a.Cost += r.Net;
                if (r.Net != 0) a.AssetAccountId ??= r.Account;
                a.FirstDebit = a.FirstDebit is { } f && f < r.First ? f : r.First;
            }
            else a.Accumulated -= r.Net;   // pasiv: soldul creditor
        }
        return assets.Values.ToList();
    }

    /// <summary>Amortizarea unei luni: liniar, (cost − valoarea reziduală) × rata / 12 sau ÷ durata; ultima lună = restul.</summary>
    public static decimal Monthly(AssetInfo a, DateOnly month)
    {
        if (a.NoDepreciation || a.Cost <= 0) return 0;
        var m = new DateOnly(month.Year, month.Month, 1);
        var start = a.CommissioningDate ?? a.FirstDebit;
        if (start is null) return 0;
        var startMonth = new DateOnly(start.Value.Year, start.Value.Month, 1);
        if (a.StartRule == "next_month") startMonth = startMonth.AddMonths(1);
        if (m < startMonth) return 0;
        if (a.DisposalDate is { } d && m > new DateOnly(d.Year, d.Month, 1)) return 0;
        var basis = a.Cost - a.ResidualValue;
        var remaining = basis - a.Accumulated;
        if (remaining <= 0) return 0;
        if (a.Method == "life")
        {
            if (a.UsefulLifeMonths is not > 0) return 0;
            // ultima lună a duratei de utilizare preia restul (fără „bani” rămași după rotunjiri)
            var elapsed = (m.Year - startMonth.Year) * 12 + m.Month - startMonth.Month;
            if (elapsed + 1 >= a.UsefulLifeMonths.Value) return remaining;
            return Math.Min(decimal.Round(basis / a.UsefulLifeMonths.Value, 2, MidpointRounding.AwayFromZero), remaining);
        }
        var amount = decimal.Round(basis * (a.AnnualRate ?? 0) / 100m / 12m, 2, MidpointRounding.AwayFromZero);
        return Math.Min(amount, remaining);
    }
}

public sealed class AssetService(Database db, AppSession session) : IAssetService
{
    internal static async Task<AssetDocument> LoadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, Guid id)
    {
        var type = await c.ExecuteScalarAsync<string?>("select doc_type from doc.document where id=@id and company_id=@companyId", new { id, companyId }, tx)
                   ?? throw new NotFoundException("Documentul");
        var h = await DocumentStore.LoadHeaderAsync(c, tx, companyId, id, type);
        var lines = await c.QueryAsync<AssetLine>("""
            select asset_id, asset_account_id, depreciation_account_id, expense_account_id, source_account_id, source_sc1, amount
              from doc.asset_line where document_id=@id order by line_no
            """, new { id }, tx);
        return new AssetDocument { Header = h.ToHeader(), Lines = lines.AsList() };
    }

    public async Task<AssetDocument> GetAsync(Guid companyId, Guid id, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        return await LoadAsync(c, null, companyId, id);
    }

    public async Task<IReadOnlyList<AssetLine>> CalculateDepreciationAsync(Guid companyId, DateOnly month, CancellationToken ct = default)
    {
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var end = new DateOnly(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);
        var done = (await AlreadyDepreciatedAsync(c, null, companyId, end, null)).ToHashSet();
        var list = new List<AssetLine>();
        foreach (var a in await AssetCalc.LoadAsync(c, null, companyId, end))
        {
            if (done.Contains(a.Id)) continue;
            var amount = AssetCalc.Monthly(a, end);
            if (amount <= 0) continue;
            list.Add(new AssetLine { AssetId = a.Id, DepreciationAccountId = a.DepreciationAccountId, ExpenseAccountId = a.ExpenseAccountId, Amount = amount });
        }
        return list;
    }

    /// <summary>Mijloacele fixe deja amortizate în luna datei (documente de amortizare contabilizate, altele decât cel dat).</summary>
    private static Task<IEnumerable<Guid>> AlreadyDepreciatedAsync(NpgsqlConnection c, NpgsqlTransaction? tx, Guid companyId, DateOnly date, Guid? except) =>
        c.QueryAsync<Guid>("""
            select distinct l.asset_id from doc.asset_line l join doc.document d on d.id = l.document_id
             where d.company_id=@companyId and d.doc_type='depreciation' and d.status='posted'
               and date_trunc('month', d.doc_date) = date_trunc('month', @date::date) and (@except::uuid is null or d.id <> @except)
            """, new { companyId, date, except }, tx);

    public async Task<AssetDocument> SaveAsync(AssetDocument doc, bool post, CancellationToken ct = default)
    {
        session.Demand(Permissions.EditDocuments);
        if (post) session.Demand(Permissions.PostDocuments);
        var h = doc.Header;
        if (!DocumentTypes.AssetTypes.Contains(h.DocType)) throw new DomainException("Tip de document necunoscut.");
        return await DocumentStore.RunAsync(() => db.InTransactionAsync(async (c, tx) =>
        {
            await Access.EnsureCompanyAsync(session, c, tx, h.CompanyId);
            var acc = (await ChartService.LoadAsync(c, tx, h.CompanyId)).ToDictionary(a => a.Id);
            var e = new List<string>();
            if (doc.Lines.Count == 0) e.Add("Documentul nu are niciun rând.");
            if (doc.Lines.Select(l => l.AssetId).Distinct().Count() != doc.Lines.Count) e.Add("Același mijloc fix apare de mai multe ori.");
            for (var i = 0; i < doc.Lines.Count; i++)
            {
                var l = doc.Lines[i];
                var p = $"Rândul {i + 1}: ";
                void Need(Guid? id, string what) { if (id is null || !acc.ContainsKey(id.Value)) e.Add(p + $"indicați {what}."); else if (acc[id.Value].IsGroup) e.Add(p + $"{what}: {acc[id.Value].Code} este cont-grup."); }
                if (l.AssetId is null) e.Add(p + "indicați mijlocul fix.");
                switch (h.DocType)
                {
                    case DocumentTypes.AssetCommissioning:
                        Need(l.AssetAccountId, "contul mijlocului fix (123.x)");
                        Need(l.SourceAccountId, "contul de proveniență");
                        if (l.AssetAccountId is { } aa && acc.TryGetValue(aa, out var a) && !a.Subconto.Contains("fixed_asset"))
                            e.Add(p + $"contul {a.Code} nu are analitică pe mijloace fixe.");
                        if (l.Amount <= 0) e.Add(p + "valoarea trebuie să fie pozitivă.");
                        break;
                    case DocumentTypes.Depreciation:
                        Need(l.DepreciationAccountId, "contul amortizării");
                        Need(l.ExpenseAccountId, "contul cheltuielilor");
                        if (l.Amount <= 0) e.Add(p + "suma trebuie să fie pozitivă.");
                        break;
                    case DocumentTypes.AssetDisposal:
                        Need(l.AssetAccountId, "contul mijlocului fix");
                        Need(l.DepreciationAccountId, "contul amortizării");
                        Need(l.ExpenseAccountId, "contul pentru valoarea contabilă (ex. 721.2)");
                        break;
                }
                if (!Money.IsValidAmount(l.Amount)) e.Add(p + "suma are cel mult 2 zecimale.");
            }
            if (h.DocType == DocumentTypes.Depreciation && e.Count == 0)
            {
                var done = (await AlreadyDepreciatedAsync(c, tx, h.CompanyId, h.DocDate, h.IsNew ? null : h.Id)).ToHashSet();
                var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where id = any(@ids)",
                    new { ids = doc.Lines.Select(l => l.AssetId!.Value).ToArray() }, tx)).ToDictionary(x => x.Id, x => x.Name);
                foreach (var l in doc.Lines.Where(l => done.Contains(l.AssetId!.Value)))
                    e.Add($"Amortizarea pentru „{names.GetValueOrDefault(l.AssetId!.Value)}” în luna {h.DocDate:MM.yyyy} a fost deja calculată în alt document.");
            }
            if (e.Count > 0) throw new ValidationException(e);

            var id = await DocumentStore.SaveHeaderAsync(c, tx, session, h, doc.Total, post);
            await c.ExecuteAsync("delete from doc.asset_line where document_id=@id", new { id }, tx);
            var n = 0;
            foreach (var l in doc.Lines)
                await c.ExecuteAsync("""
                    insert into doc.asset_line (document_id, line_no, asset_id, asset_account_id, depreciation_account_id, expense_account_id, source_account_id, source_sc1, amount)
                    values (@id, @n, @AssetId, @AssetAccountId, @DepreciationAccountId, @ExpenseAccountId, @SourceAccountId, @SourceSc1, @Amount)
                    """, new { id, n = ++n, l.AssetId, l.AssetAccountId, l.DepreciationAccountId, l.ExpenseAccountId, l.SourceAccountId, l.SourceSc1, l.Amount }, tx);
            if (post) await PostingEngine.PostAsync(c, tx, session, h.CompanyId, id);
            return await LoadAsync(c, tx, h.CompanyId, id);
        }, ct: ct), h.Number, h.DocDate.Year);
    }

    public async Task<IReadOnlyList<AssetRegisterRow>> RegisterAsync(Guid companyId, DateOnly date, CancellationToken ct = default)
    {
        session.Demand(Permissions.ViewReports);
        await using var c = await db.OpenAsync(ct);
        await Access.EnsureCompanyAsync(session, c, null, companyId);
        var accounts = (await ChartService.LoadAsync(c, null, companyId)).ToDictionary(a => a.Id);
        var monthEnd = new DateOnly(date.Year, date.Month, 1).AddMonths(1).AddDays(-1);
        var done = (await AlreadyDepreciatedAsync(c, null, companyId, date, null)).ToHashSet();
        return (await AssetCalc.LoadAsync(c, null, companyId, date)).Select(a =>
        {
            var status = a.Cost <= 0 && a.Accumulated == 0 ? (a.FirstDebit is null && a.DisposalDate is null ? "neînregistrat" : "ieșit")
                       : a.Cost <= 0 ? "ieșit" : a.NoDepreciation ? "nu se amortizează" : a.Cost - a.ResidualValue - a.Accumulated <= 0 ? "amortizat integral" : "în exploatare";
            var monthly = done.Contains(a.Id) ? 0 : AssetCalc.Monthly(a, monthEnd);
            return new AssetRegisterRow(a.Id, a.Code, a.Name, a.InventoryNo, a.AssetAccountId is { } x ? accounts[x].Code : null, a.CommissioningDate ?? a.FirstDebit,
                a.Cost, a.Accumulated, monthly, done.Contains(a.Id) ? status + " (luna amortizată)" : status);
        }).ToList();
    }
}

/// <summary>
/// Reguli (după înregistrările reale 1C ale firmei Alexcon Service): punere în funcțiune Dt 123.x Ct 121.x/521.x;
/// amortizare Dt 713.2 (sau contul din fișă) Ct 124.x; ieșire Dt 124.x Ct 123.x (amortizarea cumulată) + Dt 721.2 Ct 123.x (valoarea rămasă).
/// </summary>
internal sealed class AssetPosting(string docType) : IPostingHandler
{
    public string DocType => docType;

    public async Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader h)
    {
        var d = await AssetService.LoadAsync(c, tx, h.CompanyId, h.Id);
        var acc = (await ChartService.LoadAsync(c, tx, h.CompanyId)).ToDictionary(a => a.Id);
        var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where company_id=@CompanyId and kind_code='fixed_asset'", h, tx))
            .ToDictionary(x => x.Id, x => x.Name);
        Guid?[] Sc(Account a, Guid? asset, Guid? other = null)
        {
            var r = new Guid?[3];
            for (var i = 0; i < 3; i++)
                r[i] = a.Subconto[i] == "fixed_asset" ? asset : i == 0 && other is not null ? other : null;
            return r;
        }
        var result = new List<EntryLine>();
        var info = h.DocType == DocumentTypes.AssetDisposal
            ? (await AssetCalc.LoadAsync(c, tx, h.CompanyId, h.DocDate, h.Id)).ToDictionary(a => a.Id) : null;
        foreach (var l in d.Lines)
        {
            var name = names.GetValueOrDefault(l.AssetId!.Value, "");
            switch (h.DocType)
            {
                case DocumentTypes.AssetCommissioning:
                {
                    var a = acc[l.AssetAccountId!.Value];
                    var s = acc[l.SourceAccountId!.Value];
                    result.Add(new EntryLine
                    {
                        DebitAccountId = a.Id, DebitSubconto = Sc(a, l.AssetId), CreditAccountId = s.Id, CreditSubconto = Sc(s, l.AssetId, l.SourceSc1),
                        Amount = l.Amount, Quantity = a.IsQuantity ? 1 : 0, Content = $"Punere în funcțiune: {name}",
                    });
                    break;
                }
                case DocumentTypes.Depreciation:
                {
                    var dep = acc[l.DepreciationAccountId!.Value];
                    var exp = acc[l.ExpenseAccountId!.Value];
                    result.Add(new EntryLine
                    {
                        DebitAccountId = exp.Id, DebitSubconto = Sc(exp, l.AssetId), CreditAccountId = dep.Id, CreditSubconto = Sc(dep, l.AssetId),
                        Amount = l.Amount, Content = $"Amortizarea {h.DocDate:MM.yyyy}: {name}",
                    });
                    break;
                }
                case DocumentTypes.AssetDisposal:
                {
                    var a = acc[l.AssetAccountId!.Value];
                    var dep = acc[l.DepreciationAccountId!.Value];
                    var exp = acc[l.ExpenseAccountId!.Value];
                    var i = info!.GetValueOrDefault(l.AssetId.Value) ?? throw new DomainException($"Mijlocul fix „{name}” nu are valoare înregistrată.");
                    if (i.Cost <= 0) throw new DomainException($"Mijlocul fix „{name}” nu are valoare de intrare pe conturile 123 la {h.DocDate:dd.MM.yyyy}.");
                    var book = i.Cost - i.Accumulated;
                    if (i.Accumulated != 0)
                        result.Add(new EntryLine
                        {
                            DebitAccountId = dep.Id, DebitSubconto = Sc(dep, l.AssetId), CreditAccountId = a.Id, CreditSubconto = Sc(a, l.AssetId),
                            Amount = i.Accumulated, Quantity = book == 0 && a.IsQuantity ? 1 : 0, Content = $"Decontarea amortizării la ieșire: {name}",
                        });
                    if (book != 0)
                        result.Add(new EntryLine
                        {
                            DebitAccountId = exp.Id, DebitSubconto = Sc(exp, l.AssetId), CreditAccountId = a.Id, CreditSubconto = Sc(a, l.AssetId),
                            Amount = book, Quantity = a.IsQuantity ? 1 : 0, Content = $"Valoarea contabilă la ieșire: {name}",
                        });
                    break;
                }
            }
        }
        return result;
    }
}
