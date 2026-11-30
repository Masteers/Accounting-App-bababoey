namespace CE.Platform.Common;

/// <summary>Suma în litere, în limba română (pentru dispoziții de casă, ordine de plată, facturi): „o mie cinci sute de lei 00 bani”.</summary>
public static class AmountInWords
{
    private enum G { M, F, N }   // masculin (leu), feminin (mie), neutru (milion)

    private static readonly string[] Teens =
        ["zece", "unsprezece", "doisprezece", "treisprezece", "paisprezece", "cincisprezece", "șaisprezece", "șaptesprezece", "optsprezece", "nouăsprezece"];
    private static readonly string[] Tens = ["", "", "douăzeci", "treizeci", "patruzeci", "cincizeci", "șaizeci", "șaptezeci", "optzeci", "nouăzeci"];
    private static readonly string[] Units = ["", "unu", "doi", "trei", "patru", "cinci", "șase", "șapte", "opt", "nouă"];

    private static string Unit(int n, G g, bool standalone) => n switch
    {
        1 when standalone => g switch { G.M => "un", G.F => "o", _ => "un" },
        1 => g == G.F ? "una" : "unu",
        2 => g == G.M ? "doi" : "două",
        _ => Units[n],
    };

    /// <summary>0–999 cu genul dat. „whole” = triplet-ul este întregul număr (1 → un/o, nu unu/una).</summary>
    private static string Triplet(int n, G g, bool whole = false)
    {
        var parts = new List<string>();
        int h = n / 100, r = n % 100;
        if (h == 1) parts.Add("o sută");
        else if (h > 1) parts.Add((h == 2 ? "două" : Units[h]) + " sute");
        if (r >= 10 && r < 20)
            parts.Add(r == 12 && g != G.M ? "douăsprezece" : Teens[r - 10]);
        else if (r >= 20)
        {
            var u = r % 10;
            parts.Add(u == 0 ? Tens[r / 10] : $"{Tens[r / 10]} și {Unit(u, g, false)}");
        }
        else if (r > 0)
            parts.Add(Unit(r, g, whole && n == 1));
        return string.Join(' ', parts);
    }

    /// <summary>„de” înaintea substantivului: dacă ultimele două cifre sunt 00 sau ≥ 20 (20 de lei, 101 lei, 1 500 de lei).</summary>
    private static bool NeedsDe(long n) => n >= 20 && (n % 100 == 0 || n % 100 >= 20);

    private static string Group(long n, G g, string one, string many) =>
        n == 1 ? $"{Triplet(1, g, whole: true)} {one}" : $"{Triplet((int)n, g)} {(NeedsDe(n) ? "de " : "")}{many}";

    public static string Number(long n, bool masculine = true)
    {
        if (n == 0) return "zero";
        var parts = new List<string>();
        var bn = n / 1_000_000_000; n %= 1_000_000_000;
        var mil = n / 1_000_000; n %= 1_000_000;
        var th = n / 1000; var rest = (int)(n % 1000);
        if (bn > 0) parts.Add(Group(bn, G.N, "miliard", "miliarde"));
        if (mil > 0) parts.Add(Group(mil, G.N, "milion", "milioane"));
        if (th > 0) parts.Add(Group(th, G.F, "mie", "mii"));
        if (rest > 0) parts.Add(Triplet(rest, masculine ? G.M : G.F));
        return string.Join(' ', parts);
    }

    /// <summary>Suma în lei și bani, cu majusculă: „O mie cinci sute de lei 50 bani”.</summary>
    public static string Lei(decimal amount)
    {
        var neg = amount < 0;
        amount = Math.Abs(decimal.Round(amount, 2));
        var lei = (long)decimal.Truncate(amount);
        var bani = (int)((amount - lei) * 100);
        string text;
        if (lei == 1) text = "un leu";
        else if (lei == 0) text = "zero lei";
        else
        {
            text = $"{Number(lei)} {(NeedsDe(lei) ? "de " : "")}lei";
        }
        text = $"{(neg ? "minus " : "")}{text} {bani:00} bani";
        return char.ToUpper(text[0]) + text[1..];
    }
}
