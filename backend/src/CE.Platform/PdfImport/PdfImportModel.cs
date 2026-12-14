namespace CE.Platform.PdfImport;

/// <summary>Tipurile de documente recunoscute la importul din PDF.</summary>
/// <summary>
/// Документы → Импорт документов: categoria aleasă de utilizator înainte de a selecta fișierele. Fiecare categorie acceptă doar
/// tipurile ei de document și creează documentele în jurnalul ei; un PDF de alt tip nu se transformă în document (eroare de verificare).
/// </summary>
public static class PdfImportCategories
{
    public const string Bank = "bank", Purchase = "purchase", Sales = "sales";
    public static readonly IReadOnlyList<string> All = [Bank, Purchase, Sales];

    public static string NameOf(string? c) => c switch
    {
        Bank => "Импорт банковских документов (documente bancare)",
        Purchase => "Импорт поступлений (achiziții / intrări)",
        Sales => "Импорт реализаций (vânzări / ieșiri)",
        _ => "fără categorie",
    };

    public static string ShortName(string? c) => c switch { Bank => "Банк", Purchase => "Поступления", Sales => "Реализации", _ => "—" };

    /// <summary>Unde ajung documentele create (formularul și jurnalul existente în program).</summary>
    public static string TargetOf(string? c) => c switch
    {
        Bank => "Банк → Банковские выписки (jurnalul Bancă): câte un extras pe zi, fiecare tranzacție pe rândul ei — Поступление на расчетный счет / Списание с расчетного счета",
        Purchase => "Покупка → Поступление товаров и услуг (jurnalul Achiziții)",
        Sales => "Продажа → Реализация товаров и услуг (jurnalul Vânzări)",
        _ => "",
    };

    public static IReadOnlyList<string> KindsOf(string? c) => c switch
    {
        Bank => [PdfDocKinds.BankStatement, PdfDocKinds.PaymentOrder],
        Purchase => [PdfDocKinds.PurchaseInvoice, PdfDocKinds.Proforma],
        Sales => [PdfDocKinds.SalesInvoice],
        _ => [],
    };

    public static bool Accepts(string? category, string? kind) => category is null || KindsOf(category).Contains(kind ?? "");

    /// <summary>Categoria potrivită unui tip recunoscut (pentru mesajul de avertizare).</summary>
    public static string? For(string? kind) => All.FirstOrDefault(c => KindsOf(c).Contains(kind ?? ""));

    public static bool IsValid(string? c) => c is null || All.Contains(c);
}

public static class PdfDocKinds
{
    public const string BankStatement = "bank_statement";
    public const string PaymentOrder = "payment_order";
    /// <summary>Document de intrare (Приход): factura furnizorului către firmă.</summary>
    public const string PurchaseInvoice = "purchase_invoice";
    /// <summary>Document de ieșire (Расход): factura emisă de firmă.</summary>
    public const string SalesInvoice = "sales_invoice";
    /// <summary>Cont de plată / Счет на оплату — nu este document fiscal, nu se contabilizează.</summary>
    public const string Proforma = "proforma";
    /// <summary>Documentul aparține altei firme (nici firma curentă nu apare ca parte).</summary>
    public const string Foreign = "foreign";
    public const string Unknown = "unknown";

    public static string NameOf(string? kind) => kind switch
    {
        BankStatement => "Выписка банка (extras bancar)",
        PaymentOrder => "Платежное поручение (ordin de plată)",
        PurchaseInvoice => "Приход (factură de intrare)",
        SalesInvoice => "Расход (factură de ieșire)",
        Proforma => "Счет на оплату (cont de plată)",
        Foreign => "Документ другой организации",
        Unknown => "Не распознан",
        null => "",
        _ => kind,
    };
}

/// <summary>Stările unui document importat.</summary>
public static class PdfImportStatus
{
    public const string Loaded = "loaded";
    public const string Recognized = "recognized";
    public const string NeedsReview = "needs_review";
    public const string Verified = "verified";
    public const string Error = "error";
    public const string Created = "created";
    public const string Posted = "posted";

    public static string NameOf(string status) => status switch
    {
        Loaded => "Загружен",
        Recognized => "Распознан",
        NeedsReview => "Требует проверки",
        Verified => "Проверен",
        Error => "Ошибка",
        Created => "Создан",
        Posted => "Проведен",
        _ => status,
    };
}

/// <summary>Nivelul de încredere afișat (derivat din scorul numeric).</summary>
public static class ConfidenceLevel
{
    public static string Of(double score) => score >= 0.9 ? "Ridicată" : score >= 0.6 ? "Medie" : score > 0 ? "Scăzută" : "—";
}

public static class FieldStatus
{
    public const string Verified = "verified";       // valoare confirmată de o verificare independentă (sumă, cod, nomenclator)
    public const string Ok = "ok";                   // citită clar, fără verificare încrucișată
    public const string Review = "review";           // necesită confirmarea utilizatorului
    public const string Missing = "missing";         // nu a fost găsită în document
    public const string Mismatch = "mismatch";       // contrazisă de o verificare

    public static string NameOf(string s) => s switch
    {
        Verified => "Verificat",
        Ok => "Citit",
        Review => "Necesită verificare",
        Missing => "Lipsește",
        Mismatch => "Nu corespunde",
        _ => s,
    };
}

/// <summary>Zona din pagină de unde provine o valoare (puncte PDF, originea în colțul stânga-sus).</summary>
public sealed record PdfBox(int Page, double X0, double Y0, double X1, double Y1)
{
    public PdfBox Union(PdfBox o) => o.Page != Page ? this : new(Page, Math.Min(X0, o.X0), Math.Min(Y0, o.Y0), Math.Max(X1, o.X1), Math.Max(Y1, o.Y1));
}

/// <summary>Un câmp extras: valoarea, încrederea (0..1, din metoda de citire și verificări), sursa și zona din PDF.</summary>
public sealed class ExtractedField
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string? Value { get; set; }
    public double Confidence { get; set; }
    /// <summary>text (stratul de text al PDF-ului), ocr, calc (calculat), catalog (din nomenclator), company (datele firmei).</summary>
    public string Source { get; set; } = "text";
    public PdfBox? Box { get; set; }
    public string Status { get; set; } = FieldStatus.Ok;
    public string? Note { get; set; }
}

public sealed class PartyInfo
{
    public string? Name { get; set; }
    public string? FiscalCode { get; set; }
    public string? VatCode { get; set; }
    public string? Address { get; set; }
    public string? Iban { get; set; }
    public string? BankName { get; set; }
    public string? BankCode { get; set; }
    public PdfBox? Box { get; set; }
    public bool IsEmpty => Name is null && FiscalCode is null && Iban is null;
}

/// <summary>Rând de factură (poziție din tabel).</summary>
public sealed class ExtractedLine
{
    public string Name { get; set; } = "";
    public string? Code { get; set; }
    public string? Unit { get; set; }
    public decimal Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal Discount { get; set; }
    /// <summary>Valoarea fără TVA.</summary>
    public decimal Amount { get; set; }
    /// <summary>Cota TVA; null = „-” (fără TVA / neplătitor / scutit).</summary>
    public decimal? VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal Total { get; set; }
    public double Confidence { get; set; }
    public PdfBox? Box { get; set; }
    public string? Note { get; set; }
}

/// <summary>Tranzacție dintr-un extras bancar sau ordin de plată.</summary>
public sealed class BankTransaction
{
    public int No { get; set; }
    public DateOnly Date { get; set; }
    public string? DocNumber { get; set; }
    /// <summary>+1 încasare (credit în extras), −1 plată (debit).</summary>
    public int Direction { get; set; }
    public decimal Amount { get; set; }
    public string? CounterpartyName { get; set; }
    public string? CounterpartyFiscalCode { get; set; }
    public string? CounterpartyIban { get; set; }
    public string? CounterpartyBankCode { get; set; }
    public string? Purpose { get; set; }
    /// <summary>commission (comision bancar), salary (plată salarială), treasury (plată la buget), partner, other (D-092).</summary>
    public string Category { get; set; } = "partner";
    /// <summary>De ce s-a ales categoria (termenul din dicționar găsit în destinație, beneficiarul) — se arată la verificare.</summary>
    public string? CategoryReason { get; set; }
    public double Confidence { get; set; }
    public PdfBox? Box { get; set; }
    public string? Note { get; set; }
}

/// <summary>Rezultatul complet al recunoașterii (se păstrează ca JSON în imp.pdf_import.recognition).</summary>
public sealed class RecognitionResult
{
    public string Kind { get; set; } = PdfDocKinds.Unknown;
    public double KindConfidence { get; set; }
    public string? KindReason { get; set; }
    /// <summary>Formatul recunoscut (ex. „e-Factura MD (Ordinul MF 118/2017)”, „Extras MAIB”).</summary>
    public string? Format { get; set; }
    public string TextSource { get; set; } = "text";
    public int Pages { get; set; }
    public List<ExtractedField> Fields { get; set; } = [];
    public PartyInfo Supplier { get; set; } = new();
    public PartyInfo Buyer { get; set; } = new();
    /// <summary>Titularul contului (extras) / plătitorul (ordin de plată).</summary>
    public PartyInfo Holder { get; set; } = new();
    public PartyInfo Beneficiary { get; set; } = new();
    public string? DocNumber { get; set; }
    public DateOnly? DocDate { get; set; }
    public DateOnly? DeliveryDate { get; set; }
    public string Currency { get; set; } = "MDL";
    public decimal? Rate { get; set; }
    public decimal? NetTotal { get; set; }
    public decimal? VatTotal { get; set; }
    public decimal? Total { get; set; }
    public decimal? Discount { get; set; }
    public string? PaymentTerms { get; set; }
    public List<ExtractedLine> Lines { get; set; } = [];
    public List<BankTransaction> Transactions { get; set; } = [];
    public decimal? OpeningBalance { get; set; }
    public decimal? ClosingBalance { get; set; }
    public decimal? TotalDebit { get; set; }
    public decimal? TotalCredit { get; set; }
    public DateOnly? PeriodFrom { get; set; }
    public DateOnly? PeriodTo { get; set; }
    public List<string> Warnings { get; set; } = [];

    public ExtractedField? Field(string key) => Fields.FirstOrDefault(f => f.Key == key);

    public ExtractedField SetField(string key, string label, string? value, double confidence, PdfBox? box = null, string source = "text", string? note = null)
    {
        var f = Field(key);
        if (f is null) Fields.Add(f = new ExtractedField { Key = key, Label = label });
        f.Value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        f.Confidence = f.Value is null ? 0 : confidence;
        f.Box = box;
        f.Source = source;
        f.Note = note;
        f.Status = f.Value is null ? FieldStatus.Missing : confidence >= 0.9 ? FieldStatus.Ok : FieldStatus.Review;
        return f;
    }
}

public static class CheckSeverity
{
    public const string Ok = "ok";
    public const string Info = "info";
    public const string Warning = "warning";
    /// <summary>Blochează crearea documentului până la corectare.</summary>
    public const string Error = "error";
}

/// <summary>Rezultatul unei verificări (companie, parteneri, sume, date, duplicate).</summary>
public sealed record ImportCheck(string Group, string Severity, string Message, string? Field = null);
