using CE.Platform.Common;

namespace CE.Tests;

public class AmountInWordsTests
{
    [Theory]
    [InlineData("1", "Un leu 00 bani")]
    [InlineData("2", "Doi lei 00 bani")]
    [InlineData("12", "Doisprezece lei 00 bani")]
    [InlineData("19.99", "Nouăsprezece lei 99 bani")]
    [InlineData("20", "Douăzeci de lei 00 bani")]
    [InlineData("21", "Douăzeci și unu de lei 00 bani")]
    [InlineData("101", "O sută unu lei 00 bani")]
    [InlineData("120", "O sută douăzeci de lei 00 bani")]
    [InlineData("1000", "O mie de lei 00 bani")]
    [InlineData("1500.50", "O mie cinci sute de lei 50 bani")]
    [InlineData("2001", "Două mii unu lei 00 bani")]
    [InlineData("12000", "Douăsprezece mii de lei 00 bani")]
    [InlineData("21000", "Douăzeci și una de mii de lei 00 bani")]
    [InlineData("1000000", "Un milion de lei 00 bani")]
    [InlineData("2345678.90", "Două milioane trei sute patruzeci și cinci de mii șase sute șaptezeci și opt de lei 90 bani")]
    [InlineData("0.05", "Zero lei 05 bani")]
    public void Lei_in_words(string amount, string expected) =>
        Assert.Equal(expected, AmountInWords.Lei(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
}
