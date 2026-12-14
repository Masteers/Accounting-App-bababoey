using System.Text.RegularExpressions;

namespace CE.Platform.Matching;

/// <summary>
/// Clasificarea unei operațiuni din extrasul bancar (D-092): comision bancar, plată salarială, plată la buget, partener sau alta.
/// Fiecare termen recunoscut este din dicționarul de mai jos (sinonime și abrevieri din extrasele MAIB / Victoriabank / Moldindconbank),
/// iar rezultatul păstrează termenul găsit și motivul — clasificarea se poate verifica.
/// Un comision bancar este o cheltuială bancară: nu este salariu, nu este achiziție de marfă și nu este plată către furnizor.
/// </summary>
public static class BankOperationClassifier
{
    public const string Commission = "commission", Salary = "salary", Treasury = "treasury", Partner = "partner", Other = "other";

    /// <summary>Comisioane bancare: termenii se caută în destinația plății normalizată (majuscule, fără diacritice și punctuație).</summary>
    public static readonly string[] CommissionTerms =
    [
        "COM BANCAR", "COMIS BANC", "COMISION BANCAR", "COMISIOANE BANCARE", "COMISION PENTRU TRANSFER", "COMISION PENTRU DESERVIRE",
        "COMISION DESERVIRE", "COMISION LUNAR", "COMISION RETRAGERE", "COMISION ELIBERARE", "COMISION PLATA", "COMISION PLATI", "COM PLATI",
        "COM PLATA", "COM TRANSFER", "TAXA DESERVIRE", "TAXA BANCARA", "TAXA PENTRU DESERVIRE", "DESERVIRE CONT", "DESERVIREA CONTULUI",
        "ABONAMENT BANCAR", "BANK FEE", "BANK FEES", "BANK COMMISSION", "BANK CHARGE", "BANK CHARGES", "SERVICE FEE",
        "КОМИССИЯ БАНКА", "КОМИССИЯ ЗА", "БАНКОВСКАЯ КОМИССИЯ", "КОМ БАНК",
    ];

    /// <summary>Plăți salariale (transfer pe carduri, plata salariului).</summary>
    public static readonly string[] SalaryTerms =
    [
        "SALARIU", "SALARIUL", "SALARII", "SALARIILE", "SALARIAL", "SALARIALE", "PLATA SALARIULUI", "TRANSFER SALARIAL", "PROIECT SALARIAL",
        "AVANS SALARIU", "AVANS SALARIAL", "CONCEDIU", "INDEMNIZATIE", "RETRIBUIRE", "REMUNERARE", "ЗАРПЛАТ", "ЗАРАБОТН", "ЗП ", "ОТПУСКН", "PAYROLL", "SALARY",
    ];

    /// <summary>Plăți salariale care sunt de fapt impozite / contribuții (merg la buget, nu la angajați).</summary>
    private static readonly string[] SalaryTaxTerms = ["IMPOZIT", "IALS", "CONTRIBUT", "ASIGURARI", "PRIMA", "CNAM", "CNAS", "BASS", "ПОДОХОД", "ВЗНОС"];

    public sealed record Result(string Category, string? Term, string Reason);

    /// <param name="direction">+1 încasare, −1 plată.</param>
    /// <param name="counterpartyIsBank">beneficiarul este banca titularului (același cod fiscal ca banca).</param>
    /// <param name="counterpartyIsTreasury">beneficiarul este Trezoreria de Stat (IBAN „TRG”, denumirea „TREZORERIA”).</param>
    public static Result Classify(int direction, string? purpose, string? counterpartyName, bool counterpartyIsBank, bool counterpartyIsTreasury,
        bool counterpartyKnown)
    {
        var p = " " + NameNormalizer.Basic(purpose) + " ";
        var n = NameNormalizer.Basic(counterpartyName);
        var salary = Find(p, SalaryTerms);
        var commission = Find(p, CommissionTerms) ?? (Regex.IsMatch(p, @" (COM|COMIS|COMISION|КОМИС\w*) ") ? "COMISION" : null);

        // ordinea contează: o plată salarială către bancă (proiect salarial) nu este un comision, chiar dacă destinatarul este banca;
        // un comision perceput pentru un transfer salarial („comision pentru transfer salariu”) rămâne comision.
        if (direction < 0 && counterpartyIsTreasury)
            return new(Treasury, null, "beneficiarul este Trezoreria de Stat (plată la buget)");
        if (direction < 0 && salary is not null && Find(p, SalaryTaxTerms) is { } tax)
            return new(Treasury, tax, $"plată de impozit / contribuție aferentă salariului („{tax.Trim()}”)");
        if (direction < 0 && commission is not null && (counterpartyIsBank || salary is null || Regex.IsMatch(p, @" COMISION (PENTRU|LA|DE) ")))
            return new(Commission, commission.Trim(), $"destinația conține „{commission.Trim()}”" + (counterpartyIsBank ? "; beneficiarul este banca" : ""));
        if (direction < 0 && salary is not null)
            return new(Salary, salary.Trim(), $"destinația conține „{salary.Trim()}” (plată salarială)");
        if (direction < 0 && counterpartyIsBank)
            return new(Commission, null, "plată către banca titularului fără altă destinație recunoscută — verificați (comision probabil)");
        if (n.Contains("TREZORERIA"))
            return new(Treasury, "TREZORERIA", "beneficiarul este Trezoreria de Stat");
        if (counterpartyIsBank) return new(Other, null, "încasare de la bancă (ex. decontarea plăților cu cardul)");
        return counterpartyKnown ? new(Partner, null, "plată / încasare cu un partener identificat prin cod fiscal sau IBAN") : new(Other, null, "partenerul nu are cod fiscal sau IBAN");
    }

    private static string? Find(string text, IEnumerable<string> terms) =>
        terms.FirstOrDefault(t => text.Contains(" " + NameNormalizer.Basic(t) + (t.EndsWith(' ') ? " " : ""), StringComparison.Ordinal)
                                  || (t.Length >= 6 && !t.Contains(' ') && Regex.IsMatch(text, @"\s" + Regex.Escape(NameNormalizer.Basic(t)))));
}
