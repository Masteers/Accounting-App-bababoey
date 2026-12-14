using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Assets;
using CE.Infrastructure.BankCash;
using CE.Infrastructure.Catalogs;
using CE.Infrastructure.Closing;
using CE.Infrastructure.Db;
using CE.Infrastructure.Import;
using CE.Infrastructure.Payroll;
using CE.Infrastructure.Stock;
using CE.Infrastructure.Vat;
using CE.Infrastructure.Services;

namespace CE.Desktop.Services;

/// <summary>Rădăcina de compunere: UI-ul vede doar interfețele din CE.Application.</summary>
public sealed class AppServices : IAsyncDisposable
{
    public AppServices(string connectionString, ClientState? state = null)
    {
        Db = new Database(connectionString);
        Session = new AppSession();
        Companies = new CompanyService(Db, Session);
        Settings = new CompanySettingService(Db, Session);
        Users = new UserService(Db, Session);
        Periods = new PeriodService(Db, Session);
        Numbering = new NumberingService(Db, Session);
        AuditLog = new AuditQuery(Db, Session);
        Chart = new ChartService(Db, Session);
        Analytics = new AnalyticService(Db, Session);
        Documents = new DocumentJournal(Db, Session);
        ManualOperations = new ManualOperationService(Db, Session);
        Posting = new PostingService(Db, Session);
        Reports = new ReportService(Db, Session);
        Catalogs = new CatalogService(Db, Session);
        Duplicates = new DuplicateAuditService(Db, Session);
        Currencies = new CurrencyService(Db, Session);
        Import = new OneC77Importer(Db, Session);
        BankCash = new BankCashService(Db, Session);
        BankCashReports = new BankCashReports(Db, Session);
        Stock = new StockService(Db, Session);
        Vat = new VatReports(Db, Session);
        Tax = new CE.Infrastructure.Tax.TaxDeclarationService(Db, Session);
        Assets = new AssetService(Db, Session);
        Payroll = new PayrollService(Db, Session);
        Closing = new ClosingService(Db, Session);
        Financial = new FinancialReports(Db, Session);
        // PDF-urile se citesc local; OCR-ul este al Windows (fără servicii externe)
        PdfImport = new CE.Infrastructure.PdfImport.PdfImportService(Db, Session, new CE.Infrastructure.PdfImport.WindowsOcrEngine());
        State = state ?? ClientState.Load();
        var b = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        DatabaseLabel = $"{b.Database}@{b.Host}:{b.Port}";
    }

    internal Database Db { get; }
    public AppSession Session { get; }
    public ICompanyService Companies { get; }
    public ICompanySettingService Settings { get; }
    public IUserService Users { get; }
    public IPeriodService Periods { get; }
    public INumberingService Numbering { get; }
    public IAuditQuery AuditLog { get; }
    public IChartService Chart { get; }
    public IAnalyticService Analytics { get; }
    public IDocumentJournal Documents { get; }
    public IManualOperationService ManualOperations { get; }
    public IPostingService Posting { get; }
    public IReportService Reports { get; }
    public ICatalogService Catalogs { get; }
    public IDuplicateAuditService Duplicates { get; }
    public ICurrencyService Currencies { get; }
    public IImportService Import { get; }
    public IBankCashService BankCash { get; }
    public IBankCashReports BankCashReports { get; }
    public IStockService Stock { get; }
    public IVatReports Vat { get; }
    public ITaxDeclarationService Tax { get; }
    public IAssetService Assets { get; }
    public IPayrollService Payroll { get; }
    public IClosingService Closing { get; }
    public IFinancialReports Financial { get; }
    public IPdfImportService PdfImport { get; }
    public ClientState State { get; }
    public string DatabaseLabel { get; }

    public Task<IReadOnlyList<string>> MigrateAsync() => new MigrationRunner(Db).MigrateAsync();

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}
