namespace CE.Platform.Documents;

/// <summary>Parametrii legali de salarizare valabili la o dată (cotele în procente, scutirile în lei pe an).</summary>
public sealed record PayrollRates(decimal IncomeTaxRate, decimal CnamEmployeeRate, decimal CnasEmployerRate, decimal PersonalExemptionYear,
    decimal IncreasedExemptionYear, decimal SpouseExemptionYear, decimal DependentExemptionYear, decimal ExemptionIncomeLimitYear);

public sealed class PayrollLine
{
    public Guid? EmployeeId { get; set; }
    public Guid? ExpenseAccountId { get; set; }
    public decimal NormDays { get; set; }
    public decimal WorkedDays { get; set; }
    public decimal BaseSalary { get; set; }
    public decimal Bonus { get; set; }
    public decimal Gross { get; set; }
    public decimal Cnam { get; set; }
    public decimal Exemption { get; set; }
    public decimal IncomeTax { get; set; }
    public decimal Cnas { get; set; }
    public decimal Net { get; set; }
    public PayrollLine Clone() => (PayrollLine)MemberwiseClone();
}

public sealed class PayrollDocument
{
    public DocumentHeader Header { get; set; } = new() { DocType = DocumentTypes.Payroll };
    public DateOnly Month { get; set; }
    public Guid? PaymentAccountId { get; set; }
    public List<PayrollLine> Lines { get; set; } = [];
}

/// <summary>Scutirile angajatului (din fișa lui).</summary>
public sealed record EmployeeExemptions(bool Personal, bool Increased, bool Spouse, int Dependents);

/// <summary>
/// Calculul salariului unui angajat pe o lună (o singură regulă, folosită de server și de interfață):
/// brut = salariu de bază × zile lucrate / zile normă + premii; CNAM = brut × cota; scutirea lunară = scutirile anuale / 12
/// (doar dacă venitul anual estimat brut × 12 nu depășește plafonul); impozit = (brut − CNAM − scutire)⁺ × cota; net = brut − CNAM − impozit;
/// CNAS angajator = brut × cota (nu se reține de la angajat).
/// </summary>
public static class PayrollCalc
{
    private static decimal R(decimal v) => decimal.Round(v, 2, MidpointRounding.AwayFromZero);

    public static void Compute(PayrollLine l, PayrollRates r, EmployeeExemptions e)
    {
        var accrued = l.NormDays > 0 ? R(l.BaseSalary * l.WorkedDays / l.NormDays) : l.BaseSalary;
        l.Gross = accrued + l.Bonus;
        l.Cnam = R(l.Gross * r.CnamEmployeeRate / 100);
        var yearly = (e.Personal ? (e.Increased ? r.IncreasedExemptionYear : r.PersonalExemptionYear) : 0)
                     + (e.Spouse ? r.SpouseExemptionYear : 0) + e.Dependents * r.DependentExemptionYear;
        var eligible = r.ExemptionIncomeLimitYear <= 0 || l.Gross * 12 <= r.ExemptionIncomeLimitYear;
        l.Exemption = eligible ? R(yearly / 12) : 0;
        var taxable = Math.Max(0, l.Gross - l.Cnam - l.Exemption);
        l.IncomeTax = R(taxable * r.IncomeTaxRate / 100);
        l.Net = l.Gross - l.Cnam - l.IncomeTax;
        l.Cnas = R(l.Gross * r.CnasEmployerRate / 100);
    }

    /// <summary>Zilele lucrătoare (luni–vineri) ale lunii; sărbătorile legale se scad manual din zilele normă.</summary>
    public static int WeekdaysIn(DateOnly month)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var n = 0;
        for (var d = first; d.Month == first.Month; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) n++;
        return n;
    }
}
