namespace CE.Platform.Periods;

public enum PeriodStatus { Open, Closed }

public sealed record AccountingPeriod(DateOnly Period, PeriodStatus Status, DateTimeOffset? ChangedAt, string? ChangedBy);

public static class PeriodMath
{
    public static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);
    public static DateOnly MonthEnd(DateOnly d) => MonthStart(d).AddMonths(1).AddDays(-1);

    private static readonly string[] MonthNames =
        ["ianuarie", "februarie", "martie", "aprilie", "mai", "iunie",
         "iulie", "august", "septembrie", "octombrie", "noiembrie", "decembrie"];

    public static string MonthName(int month) => MonthNames[month - 1];
    public static string Describe(DateOnly period) => $"{MonthName(period.Month)} {period.Year}";
}
