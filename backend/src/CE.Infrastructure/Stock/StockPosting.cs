using CE.Infrastructure.Accounting;
using CE.Platform.Accounting;
using CE.Platform.Common;
using CE.Platform.Documents;
using Dapper;
using Npgsql;

namespace CE.Infrastructure.Stock;

/// <summary>
/// Regulile de contabilizare ale documentelor de stoc (după înregistrările reale din bazele 1C analizate):
/// recepție Dt 217.1/211.x/… Ct 521.1 (+ TVA Dt 534.4 Ct 521.1); factură Dt 221.1 Ct 611.x, TVA Dt 221.1 Ct 534.4,
/// cost Dt 711.x Ct 217.1; transfer Dt 217.1 (gestiune nouă) Ct 217.1; casare Dt 714.x Ct 217.1;
/// inventariere: lipsuri Dt 714.4 Ct 217.1, plusuri Dt 217.1 Ct 612.4. Ieșirile se evaluează la cost mediu ponderat.
/// </summary>
internal sealed class StockPosting(string docType) : IPostingHandler, IPostingCheck
{
    public string DocType => docType;

    public async Task<IReadOnlyList<EntryLine>> BuildEntriesAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader h)
    {
        var d = await StockService.LoadAsync(c, tx, h.CompanyId, h.Id);
        var acc = (await ChartService.LoadAsync(c, tx, h.CompanyId)).ToDictionary(a => a.Id);
        var vatPayer = await c.ExecuteScalarAsync<bool>("select is_vat_payer from core.company where id=@CompanyId", h, tx);
        var names = (await c.QueryAsync<(Guid Id, string Name)>("select id, name from ref.analytic where company_id=@CompanyId and kind_code in ('item','material','universal','accountable')", h, tx))
            .ToDictionary(x => x.Id, x => x.Name);
        var stock = new Dictionary<(Guid Acc, Guid Item, Guid? Wh), (decimal Q, decimal A)>();
        var result = new List<EntryLine>();
        var where = $"{DocumentTypes.NameOf(d.Header.DocType)} nr. {d.Header.Number}";

        // costul unei ieșiri: media ponderată a soldului la data documentului (inclusiv ieșirile anterioare din același document)
        async Task<decimal> CostOutAsync(Account a, Guid item, Guid? wh, decimal qty)
        {
            var key = (a.Id, item, wh);
            if (!stock.TryGetValue(key, out var bal))
                bal = stock[key] = await StockQueries.BalanceAsync(c, tx, h.CompanyId, a, item, wh, h.DocDate);
            if (qty > bal.Q)
                throw new DomainException($"Stoc insuficient: „{names.GetValueOrDefault(item, "?")}”" +
                    (wh is { } w ? $" în gestiunea „{names.GetValueOrDefault(w, "?")}”" : "") +
                    $", cont {a.Code}, la {h.DocDate:dd.MM.yyyy}: disponibil {bal.Q:0.####}, necesar {qty:0.####}.");
            var cost = qty == bal.Q ? bal.A : decimal.Round(bal.A * qty / bal.Q, 2, MidpointRounding.AwayFromZero);
            stock[key] = (bal.Q - qty, bal.A - cost);
            return cost;
        }

        EntryLine E(Account dt, Guid?[] dsc, Account ct, Guid?[] csc, decimal amount, decimal qty, string content) => new()
        {
            DebitAccountId = dt.Id, DebitSubconto = dsc, CreditAccountId = ct.Id, CreditSubconto = csc,
            Amount = amount, Quantity = dt.IsQuantity || ct.IsQuantity ? qty : 0, Content = content,
        };

        switch (d.Header.DocType)
        {
            case DocumentTypes.GoodsReceipt:
            {
                var pay = acc[d.SettlementAccountId!.Value];
                var paySc = StockLayout.Fill(pay, counterparty: d.CounterpartyId, contract: d.ContractId);
                foreach (var l in d.Lines)
                {
                    var a = acc[l.AccountId!.Value];
                    // fără drept de deducere (neplătitor de TVA), TVA intră în costul bunurilor
                    var amount = l.Amount + (vatPayer ? 0 : l.VatAmount);
                    result.Add(E(a, StockLayout.Fill(a, l.ItemId, d.WarehouseId), pay, paySc, amount, l.Quantity,
                        $"Recepție: {names.GetValueOrDefault(l.ItemId ?? Guid.Empty, "servicii")}" + (d.PartnerDocNo is { } no ? $", factura {no}" : "")));
                }
                if (vatPayer && d.VatTotal != 0)
                {
                    var vat = acc[d.VatAccountId!.Value];
                    result.Add(E(vat, new Guid?[3], pay, paySc, d.VatTotal, 0, "TVA spre deducere" + (d.PartnerDocNo is { } no2 ? $", factura {no2}" : "")));
                }
                break;
            }
            case DocumentTypes.SalesInvoice:
            {
                var rec = acc[d.SettlementAccountId!.Value];
                var recSc = StockLayout.Fill(rec, counterparty: d.CounterpartyId, contract: d.ContractId);
                foreach (var l in d.Lines)
                {
                    var rev = acc[l.RevenueAccountId!.Value];
                    var itemName = names.GetValueOrDefault(l.ItemId ?? Guid.Empty, "");
                    result.Add(E(rec, recSc, rev, new Guid?[3], l.Amount, 0, $"Venit din vânzare: {itemName}"));
                    if (l.AccountId is { } sa && StockLayout.Of(acc[sa]) is not null)
                    {
                        var stockAcc = acc[sa];
                        var cost = await CostOutAsync(stockAcc, l.ItemId!.Value, d.WarehouseId, l.Quantity);
                        var costAcc = acc[l.CostAccountId!.Value];
                        result.Add(E(costAcc, new Guid?[3], stockAcc, StockLayout.Fill(stockAcc, l.ItemId, d.WarehouseId), cost, l.Quantity, $"Costul vânzării: {itemName}"));
                    }
                }
                if (d.VatTotal != 0)
                    result.Add(E(rec, recSc, acc[d.VatAccountId!.Value], new Guid?[3], d.VatTotal, 0, "TVA aferentă livrării"));
                break;
            }
            case DocumentTypes.StockTransfer:
                foreach (var l in d.Lines)
                {
                    var a = acc[l.AccountId!.Value];
                    var cost = await CostOutAsync(a, l.ItemId!.Value, d.WarehouseId, l.Quantity);
                    result.Add(E(a, StockLayout.Fill(a, l.ItemId, d.WarehouseToId), a, StockLayout.Fill(a, l.ItemId, d.WarehouseId), cost, l.Quantity,
                        $"Transfer: {names.GetValueOrDefault(l.ItemId!.Value, "")}"));
                }
                break;
            case DocumentTypes.StockWriteOff:
            {
                var exp = acc[d.CorrAccountId!.Value];
                foreach (var l in d.Lines)
                {
                    var a = acc[l.AccountId!.Value];
                    var cost = await CostOutAsync(a, l.ItemId!.Value, d.WarehouseId, l.Quantity);
                    result.Add(E(exp, new Guid?[3], a, StockLayout.Fill(a, l.ItemId, d.WarehouseId), cost, l.Quantity, $"Casare: {names.GetValueOrDefault(l.ItemId!.Value, "")}"));
                }
                break;
            }
            case DocumentTypes.InventoryCount:
            {
                var surplus = acc[d.CorrAccountId!.Value];
                var shortage = acc[d.ShortageAccountId!.Value];
                foreach (var l in d.Lines)
                {
                    var a = acc[l.AccountId!.Value];
                    var key = (a.Id, l.ItemId!.Value, d.WarehouseId);
                    var book = stock.TryGetValue(key, out var b) ? b : stock[key] = await StockQueries.BalanceAsync(c, tx, h.CompanyId, a, l.ItemId.Value, d.WarehouseId, h.DocDate);
                    var diff = l.Quantity - book.Q;   // scriptic recalculat la contabilizare
                    var name = names.GetValueOrDefault(l.ItemId.Value, "");
                    var sc = StockLayout.Fill(a, l.ItemId, d.WarehouseId);
                    if (diff < 0)
                    {
                        var cost = await CostOutAsync(a, l.ItemId.Value, d.WarehouseId, -diff);
                        result.Add(E(shortage, new Guid?[3], a, sc, cost, -diff, $"Lipsă la inventariere: {name}"));
                    }
                    else if (diff > 0)
                    {
                        var price = l.Price > 0 ? l.Price : book.Q > 0 ? book.A / book.Q : 0;
                        if (price <= 0) throw new ValidationException([$"{where}: pentru plusul de „{name}” indicați prețul (nu există sold din care să se calculeze costul mediu)."]);
                        var amount = decimal.Round(diff * price, 2, MidpointRounding.AwayFromZero);
                        result.Add(E(a, sc, surplus, new Guid?[3], amount, diff, $"Plus la inventariere: {name}"));
                        stock[key] = (book.Q + diff, book.A + amount);
                    }
                }
                if (result.Count == 0) throw new DomainException($"{where}: nu există diferențe între cantitatea scriptică și cea faptică; nu se generează înregistrări.");
                break;
            }
        }
        return result;
    }

    /// <summary>Dacă documentul e datat înaintea unor ieșiri deja contabilizate ale acelorași articole, se marchează granița secvenței.</summary>
    public async Task CheckAsync(NpgsqlConnection c, NpgsqlTransaction tx, DocumentHeader h)
    {
        var later = await c.ExecuteScalarAsync<bool>("""
            select exists (
              select 1 from acc.entry mine
                join acc.entry later on later.company_id = mine.company_id and later.entry_date > mine.entry_date and later.quantity <> 0
                 and later.credit_account_id = coalesce(mine.debit_account_id, mine.credit_account_id)
                 and (later.ct_sc1 is not distinct from coalesce(mine.dt_sc1, mine.ct_sc1))
               where mine.document_id = @Id and mine.quantity <> 0)
            """, h, tx);
        if (later)
            await c.ExecuteAsync("""
                insert into doc.stock_sequence (company_id, broken_from) values (@CompanyId, @DocDate)
                on conflict (company_id) do update set broken_from = least(doc.stock_sequence.broken_from, excluded.broken_from)
                """, h, tx);
    }
}
