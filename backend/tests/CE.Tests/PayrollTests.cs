using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Payroll;
using CE.Platform.Catalogs;
using CE.Platform.Common;
using CE.Platform.Documents;

namespace CE.Tests;

public class PayrollCalcTests
{
    private static readonly PayrollRates R = new(12m, 9m, 24m, 29700m, 34620m, 21780m, 9900m, 360000m);

    private static PayrollLine Calc(decimal salary, EmployeeExemptions e, decimal norm = 0, decimal worked = 0, decimal bonus = 0)
    {
        var l = new PayrollLine { BaseSalary = salary, NormDays = norm, WorkedDays = worked, Bonus = bonus };
        PayrollCalc.Compute(l, R, e);
        return l;
    }

    [Fact]
    public void Public_example_10000_gross_gives_8305_net()
    {
        var l = Calc(10000, new(true, false, false, 0));
        Assert.Equal((10000m, 900m, 2475m, 795m, 8305m, 2400m), (l.Gross, l.Cnam, l.Exemption, l.IncomeTax, l.Net, l.Cnas));
    }

    [Fact]
    public void Dependents_proration_and_income_limit()
    {
        var d = Calc(10000, new(true, false, false, 2));
        Assert.Equal((4125m, 597m, 8503m), (d.Exemption, d.IncomeTax, d.Net));   // (29 700 + 2 × 9 900) / 12
        var half = Calc(6000, new(true, false, false, 0), norm: 20, worked: 10, bonus: 500);
        Assert.Equal((3500m, 315m, 85.20m, 3099.80m), (half.Gross, half.Cnam, half.IncomeTax, half.Net));   // 6000 × 10/20 + 500; (3500 − 315 − 2475) × 12%
        var high = Calc(40000, new(true, false, false, 0));
        Assert.Equal((0m, 3600m, 4368m, 32032m), (high.Exemption, high.Cnam, high.IncomeTax, high.Net));   // peste plafonul de 360 000/an
    }
}

[Collection("pg")]
public class PayrollTests(PostgresFixture pg)
{
    [Fact]
    public async Task Parameters_calculation_posting_payment_and_rate_change()
    {
        await using var t = await pg.CreateDatabaseAsync();
        var b = await Books.CreateAsync(t);
        var svc = new PayrollService(t.Db, b.S);
        await Assert.ThrowsAsync<DomainException>(() => svc.RatesAtAsync(b.CompanyId, new DateOnly(2026, 2, 28)));
        Assert.Equal(8, await svc.EnsureDefaultsAsync(b.CompanyId));
        Assert.Equal(0, await svc.EnsureDefaultsAsync(b.CompanyId));
        Assert.All(await svc.ParamsAsync(b.CompanyId), p => Assert.Contains("DE VERIFICAT", p.Source));

        var cat = new CatalogService(t.Db, b.S);
        async Task<Guid> Emp(string name, decimal salary, decimal dependents = 0)
        {
            var e = new CatalogItem { Base = { KindCode = "employee", Name = name } };
            e["base_salary"] = salary; e["hire_date"] = new DateOnly(2025, 1, 1); e["dependents"] = dependents;
            return (await cat.SaveAsync(b.CompanyId, "employee", e)).Base.Id;
        }
        var ana = await Emp("Ana", 10000);
        var ion = await Emp("Ion", 6000, 2);

        var feb = new DateOnly(2026, 2, 1);
        var lines = await svc.FillAsync(b.CompanyId, feb);
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(20m, l.NormDays));   // februarie 2026: 20 de zile luni–vineri
        lines.Single(l => l.EmployeeId == ion).WorkedDays = 10;

        var doc = new PayrollDocument
        {
            Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = DocumentTypes.Payroll, DocDate = new DateOnly(2026, 2, 28) },
            Month = feb, Lines = lines.ToList(),
        };
        var saved = await svc.SaveAsync(doc, post: true);
        var ionLine = saved.Lines.Single(l => l.EmployeeId == ion);
        // Ion: 6000 × 10/20 = 3000; CNAM 270; scutire (29 700 + 19 800)/12 = 4125 > venit → impozit 0; net 2730; CNAS 720
        Assert.Equal((3000m, 270m, 0m, 2730m, 720m), (ionLine.Gross, ionLine.Cnam, ionLine.IncomeTax, ionLine.Net, ionLine.Cnas));

        var j = await b.Reports.EntryJournalAsync(b.CompanyId, new DateOnly(2026, 2, 28), new DateOnly(2026, 2, 28));
        Assert.Equal(13000m, j.Where(e => e.CreditAccount == "531.1").Sum(e => e.Amount));
        Assert.Equal(3120m, j.Where(e => e.CreditAccount == "533.1.1").Sum(e => e.Amount));
        Assert.Equal(795m, j.Where(e => e.CreditAccount == "534.2.1").Sum(e => e.Amount));
        Assert.Equal(1170m, j.Where(e => e.CreditAccount == "533.2").Sum(e => e.Amount));

        // dublarea lunii: refuzată
        var again = await svc.FillAsync(b.CompanyId, feb);
        await Assert.ThrowsAsync<ValidationException>(() => svc.SaveAsync(new PayrollDocument
        {
            Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = DocumentTypes.Payroll, DocDate = new DateOnly(2026, 2, 28) }, Month = feb, Lines = again.ToList(),
        }, post: true));

        // plata: datoria fiecărui angajat
        var pay = await svc.FillPaymentAsync(b.CompanyId, new DateOnly(2026, 3, 5));
        Assert.Equal((8305m, 2730m), (pay.Single(l => l.EmployeeId == ana).Net, pay.Single(l => l.EmployeeId == ion).Net));
        await svc.SaveAsync(new PayrollDocument
        {
            Header = new DocumentHeader { CompanyId = b.CompanyId, DocType = DocumentTypes.PayrollPayment, DocDate = new DateOnly(2026, 3, 5) },
            Month = feb, PaymentAccountId = b.A("244.2"), Lines = pay.ToList(),
        }, post: true);
        Assert.Empty(await svc.FillPaymentAsync(b.CompanyId, new DateOnly(2026, 3, 5)));

        var sum = await svc.SummaryAsync(b.CompanyId, feb);
        var a = sum.Single(r => r.EmployeeId == ana);
        Assert.Equal((10000m, 8305m, 0m, 8305m), (a.Gross, a.Net, a.Paid, a.Owed));   // plătit abia pe 5 martie
        var marchSum = (await svc.SummaryAsync(b.CompanyId, new DateOnly(2026, 3, 1))).Single(r => r.EmployeeId == ana);
        Assert.Equal((8305m, 0m), (marchSum.Paid, marchSum.Owed));

        // schimbarea unei cote de la 1 martie: se aplică doar lunilor următoare
        await svc.SetParamAsync(b.CompanyId, "income_tax_rate", new DateOnly(2026, 3, 1), 10m, "test");
        Assert.Equal(12m, (await svc.RatesAtAsync(b.CompanyId, new DateOnly(2026, 2, 28))).IncomeTaxRate);
        var mar = await svc.FillAsync(b.CompanyId, new DateOnly(2026, 3, 1));
        Assert.Equal(662.50m, mar.Single(l => l.EmployeeId == ana).IncomeTax);   // 6625 × 10%

        var tb = await b.Reports.TrialBalanceAsync(b.CompanyId, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31));
        Assert.Equal(tb.Total.ClosingDt, tb.Total.ClosingCt);
    }
}
