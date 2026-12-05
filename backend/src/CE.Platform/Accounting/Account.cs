using CE.Platform.Common;

namespace CE.Platform.Accounting;

/// <summary>Tipul contului: activ, pasiv, activ-pasiv (1C: Активный/Пассивный/Активно-пассивный).</summary>
public enum AccountKind { A, P, AP }

public sealed record SubcontoKind(string Code, string NameRo, string Name1C);

/// <summary>Cont din planul de conturi al firmei.</summary>
public sealed class Account
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public Guid? ParentId { get; set; }
    public string? ParentCode { get; set; }
    public string NameRo { get; set; } = "";
    public string? NameRu { get; set; }
    public AccountKind Kind { get; set; } = AccountKind.A;
    public bool IsCurrency { get; set; }
    public bool IsQuantity { get; set; }
    public bool IsOffBalance { get; set; }
    public bool IsGroup { get; set; }
    public bool IsActive { get; set; } = true;
    public int RowVersion { get; set; }
    /// <summary>Tipurile de subconto pe pozițiile 1..3 (null = fără).</summary>
    public string?[] Subconto { get; set; } = new string?[3];

    public bool IsNew => RowVersion == 0;
    public int Level => Code.Count(c => c == '.') + 1;
    public int SubcontoCount => Subconto.TakeWhile(s => s is not null).Count();
    public string Display => $"{Code} {NameRo}";

    public Account Clone()
    {
        var a = (Account)MemberwiseClone();
        a.Subconto = (string?[])Subconto.Clone();
        return a;
    }

    public IReadOnlyList<string> Validate()
    {
        var e = new List<string>();
        Code = Code.Trim();
        NameRo = NameRo.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(Code, @"^[0-9A-Za-zА-Яа-я]+(\.[0-9A-Za-zА-Яа-я]+)*$"))
            e.Add("Codul contului trebuie să fie de forma 211 sau 211.1 sau 211.1.2.");
        if (NameRo.Length == 0) e.Add("Denumirea contului este obligatorie.");
        var seen = false;
        for (var i = 0; i < 3; i++)
        {
            if (Subconto[i] is null) seen = true;
            else if (seen) e.Add("Tipurile de subconto se completează în ordine (1, 2, 3), fără goluri.");
        }
        if (Subconto.Where(s => s is not null).GroupBy(s => s).Any(g => g.Count() > 1))
            e.Add("Același tip de subconto nu poate apărea de două ori.");
        return e;
    }

    public static string SortKey(string code) =>
        string.Join('.', code.Split('.').Select(p => p.All(char.IsAsciiDigit) ? p.PadLeft(4, '0') : "~" + p));

    /// <summary>Codul părintelui implicit: „211.1” → „211”.</summary>
    public static string? ParentCodeOf(string code) => code.Contains('.') ? code[..code.LastIndexOf('.')] : null;
}

/// <summary>Obiect analitic (valoare de subconto): partener, angajat, articol... — ref.analytic.</summary>
public sealed class AnalyticItem
{
    public Guid Id { get; set; }
    public string KindCode { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsMarkedDeleted { get; set; }
    public int RowVersion { get; set; }
    public bool IsNew => RowVersion == 0;
    public string Display => $"{Name} ({Code})";
}

public static class Money
{
    /// <summary>Verifică că o sumă are cel mult 2 zecimale (numeric(18,2)) și încape în 16 cifre întregi.</summary>
    public static bool IsValidAmount(decimal v) => decimal.Round(v, 2) == v && Math.Abs(v) < 10_000_000_000_000_000m;
    public static bool IsValidQuantity(decimal v) => decimal.Round(v, 4) == v && Math.Abs(v) < 100_000_000_000_000m;
}
