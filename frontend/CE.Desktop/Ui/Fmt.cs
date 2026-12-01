using System.Globalization;

namespace CE.Desktop.Ui;

/// <summary>Formatarea sumelor ca în documentele contabile din RM: 12 345,67.</summary>
public static class Fmt
{
    private static readonly NumberFormatInfo Nfi = new() { NumberGroupSeparator = " ", NumberDecimalSeparator = ",", NegativeSign = "-" };

    public static string Money(decimal v) => v == 0 ? "" : v.ToString("#,##0.00", Nfi);
    public static string MoneyZero(decimal v) => v.ToString("#,##0.00", Nfi);
    public static string Price(decimal v) => v.ToString("#,##0.00##", Nfi);
    public static string Qty(decimal v) => v == 0 ? "" : v.ToString("#,##0.####", Nfi);
    public static string Date(DateOnly d) => d.ToString("dd.MM.yyyy");

    /// <summary>Acceptă „1 234,56”, „1234.56”, „1.234,56”. Null dacă textul nu e un număr.</summary>
    public static decimal? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var s = text.Trim().Replace(" ", "").Replace(" ", "");
        var lastComma = s.LastIndexOf(',');
        var lastDot = s.LastIndexOf('.');
        if (lastComma >= 0 && lastDot >= 0)
            s = lastComma > lastDot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else
            s = s.Replace(',', '.');
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}
