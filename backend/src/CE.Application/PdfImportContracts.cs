using CE.Platform.Documents;
using CE.Platform.PdfImport;

namespace CE.Application;

/// <summary>Rând în lista documentelor importate din PDF.</summary>
public sealed record PdfImportListItem(
    Guid Id, string FileName, DateTimeOffset ImportedAt, string? ImportedBy, string Status, string? DocKind,
    string? DocNumber, DateOnly? DocDate, string? PartnerName, string? PartnerFiscalCode,
    decimal? Amount, decimal? VatAmount, string? Currency, string? TextSource,
    int Errors, int Warnings, int Documents, int PostedDocuments, string? Category = null)
{
    public string CategoryName => PdfImportCategories.ShortName(Category);
    public string StatusName => PdfImportStatus.NameOf(Status);
    public string KindName => PdfDocKinds.NameOf(DocKind);

    /// <summary>Starea recunoașterii: Загружен / Распознан / Ошибка.</summary>
    public string RecognitionState => Status switch
    {
        PdfImportStatus.Loaded => PdfImportStatus.NameOf(PdfImportStatus.Loaded),
        PdfImportStatus.Error => PdfImportStatus.NameOf(PdfImportStatus.Error),
        _ => PdfImportStatus.NameOf(PdfImportStatus.Recognized) + (TextSource == "ocr" ? " (OCR)" : TextSource == "mixed" ? " (text+OCR)" : ""),
    };

    /// <summary>Starea verificării: Проверен / Требует проверки (cu numărul de erori și avertismente).</summary>
    public string VerificationState => Status switch
    {
        PdfImportStatus.Loaded or PdfImportStatus.Recognized or PdfImportStatus.Error => "—",
        _ when Errors > 0 => $"{PdfImportStatus.NameOf(PdfImportStatus.NeedsReview)}: {Errors} erori" + (Warnings > 0 ? $", {Warnings} avert." : ""),
        _ when Warnings > 0 => $"{PdfImportStatus.NameOf(PdfImportStatus.NeedsReview)}: {Warnings} avert.",
        _ => PdfImportStatus.NameOf(PdfImportStatus.Verified),
    };

    /// <summary>Starea în contabilitate: — / Создан / Проведен.</summary>
    public string AccountingState => Documents == 0 ? "—"
        : PostedDocuments == Documents ? PdfImportStatus.NameOf(PdfImportStatus.Posted) + (Documents > 1 ? $" ({Documents})" : "")
        : PdfImportStatus.NameOf(PdfImportStatus.Created) + (Documents > 1 ? $" ({Documents}, contabilizate {PostedDocuments})" : "");
}

/// <summary>Un document contabil creat din import.</summary>
public sealed record PdfLinkedDocument(Guid DocumentId, string DocType, string Number, DateOnly DocDate, decimal Total, bool Posted, bool MarkedDeleted)
{
    public string TypeName => DocumentTypes.NameOf(DocType);
}

public sealed record PdfImportDetail(PdfImportListItem Item, RecognitionResult? Recognition, IReadOnlyList<ImportCheck> Checks,
    string? Error, IReadOnlyList<PdfLinkedDocument> Documents, int PageCount);

/// <summary>
/// Documentul (documentele) pregătit(e) din PDF, încă nesalvat(e): aceleași obiecte ca la introducerea manuală.
/// Unresolved = ce trebuie completat de utilizator înainte de salvare (ex. contul de cheltuieli al unui serviciu).
/// </summary>
public sealed record PdfDraft(string DocType, IReadOnlyList<StockDocument> Stock, IReadOnlyList<BankStatement> Bank, PaymentOrder? PaymentOrder,
    IReadOnlyList<string> Unresolved, IReadOnlyList<string> CreatedCatalogItems);

/// <summary>Un rând al documentului propus: articolul sau tranzacția, cu conturile contabile.</summary>
public sealed record PdfPreviewLine(string Text, string? Unit, decimal? Quantity, decimal? Price, decimal Amount, decimal? VatRate, decimal Vat, decimal Total,
    string Accounts, string? Direction = null);

/// <summary>Un document contabil propus spre creare din PDF.</summary>
public sealed record PdfPreviewDocument(string DocType, string TypeName, string Journal, string Number, DateOnly Date, string? Partner, string? PartnerFiscalCode,
    string? Warehouse, string Accounts, decimal Net, decimal Vat, decimal Total, IReadOnlyList<PdfPreviewLine> Lines);

/// <summary>Ce se va crea din PDF (rezultatul lui <c>PreviewAsync</c>); sumele PDF-ului sunt alături pentru comparare.</summary>
public sealed record PdfCreationPreview(string? Category, string? Kind, string Target, IReadOnlyList<PdfPreviewDocument> Documents,
    IReadOnlyList<string> NewCatalogItems, IReadOnlyList<string> Unresolved, IReadOnlyList<string> Notes,
    IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings, decimal? PdfTotal, decimal? PdfVat, IReadOnlyList<string> Differences)
{
    public bool CanCreate => Errors.Count == 0 && Unresolved.Count == 0 && Documents.Count > 0;
}

/// <summary>Imaginea unei pagini PDF (BGRA, fond alb) pentru previzualizare și OCR.</summary>
public sealed record PdfPageImage(int Page, int Width, int Height, byte[] Bgra, double Scale, double PageWidthPt, double PageHeightPt);

/// <summary>Un cuvânt recunoscut prin OCR (coordonate în pixeli ai imaginii).</summary>
public sealed record OcrWord(string Text, double X0, double Y0, double X1, double Y1, int Line);

/// <summary>Motorul OCR local (Windows.Media.Ocr pe Windows). Documentele nu se trimit la servicii externe.</summary>
public interface IOcrEngine
{
    bool IsAvailable { get; }
    string Description { get; }
    Task<IReadOnlyList<OcrWord>> RecognizeAsync(byte[] bgra, int width, int height, CancellationToken ct = default);
}

/// <summary>Документы → Импорт из PDF: încărcare, recunoaștere, verificare, creare document, contabilizare.</summary>
public interface IPdfImportService
{
    string OcrDescription { get; }
    Task<IReadOnlyList<PdfImportListItem>> ListAsync(Guid companyId, CancellationToken ct = default);
    /// <summary>Importurile unei categorii (Банк / Поступления / Реализации).</summary>
    Task<IReadOnlyList<PdfImportListItem>> ListAsync(Guid companyId, string? category, CancellationToken ct = default);
    Task<PdfImportDetail> GetAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Salvează PDF-ul original (starea „Загружен”). Același fișier (SHA-256) nu se încarcă de două ori.</summary>
    Task<Guid> UploadAsync(Guid companyId, string fileName, byte[] data, CancellationToken ct = default);
    /// <summary>Încărcare în categoria aleasă de utilizator (<see cref="PdfImportCategories"/>): la verificare, un document de alt tip este eroare.</summary>
    Task<Guid> UploadAsync(Guid companyId, string fileName, byte[] data, string? category, CancellationToken ct = default);
    /// <summary>Citește textul (sau OCR), identifică tipul și extrage câmpurile. Poate fi reluată oricând; fișierul rămâne neschimbat.</summary>
    Task<PdfImportDetail> RecognizeAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Verifică firma, partenerii, sumele, datele și duplicatele.</summary>
    Task<PdfImportDetail> VerifyAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Pregătește documentul contabil (creează partenerii/articolele lipsă), fără a-l salva.</summary>
    Task<PdfDraft> BuildDraftAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Creează documentul (documentele) ca ciornă necontabilizată, prin serviciile obișnuite. Refuză dacă există erori sau date de completat.</summary>
    Task<PdfImportDetail> CreateDocumentsAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>
    /// Formularul de confirmare înainte de creare: documentele care s-ar crea (tip, jurnal, partener, număr, dată, rânduri, conturi, TVA, totaluri),
    /// partenerii și articolele noi propuse pentru nomenclator, datele lipsă și verificările. Nu salvează nimic.
    /// </summary>
    Task<PdfCreationPreview> PreviewAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Leagă de import un document salvat din formularul pregătit (când utilizatorul a completat datele lipsă).</summary>
    Task LinkDocumentAsync(Guid companyId, Guid id, Guid documentId, CancellationToken ct = default);
    /// <summary>„Провести”: contabilizează documentele create (cu dreptul de contabilizare), după confirmarea utilizatorului.</summary>
    Task<PdfImportDetail> PostAsync(Guid companyId, Guid id, CancellationToken ct = default);
    /// <summary>Șterge importul (și PDF-ul păstrat); refuzat cât timp există documente contabile nemarcate pentru ștergere.</summary>
    Task DeleteAsync(Guid companyId, Guid id, CancellationToken ct = default);
    Task<byte[]> GetFileAsync(Guid companyId, Guid id, CancellationToken ct = default);
    Task<Guid?> FindByDocumentAsync(Guid companyId, Guid documentId, CancellationToken ct = default);
    Task<PdfPageImage> RenderPageAsync(Guid companyId, Guid id, int page, double scale, CancellationToken ct = default);
}
