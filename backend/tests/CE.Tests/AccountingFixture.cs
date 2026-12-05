using CE.Application;
using CE.Infrastructure.Accounting;
using CE.Infrastructure.Services;
using CE.Platform.Accounting;
using CE.Platform.Companies;
using CE.Platform.Documents;

namespace CE.Tests;

/// <summary>Firmă de test cu planul de conturi RM și servicii contabile; ajută la construirea operațiilor.</summary>
public sealed class Books
{
    public required TestDb T { get; init; }
    public required AppSession S { get; init; }
    public required Guid CompanyId { get; init; }
    public required Dictionary<string, Account> Accounts { get; init; }
    public ChartService Chart => new(T.Db, S);
    public AnalyticService Analytics => new(T.Db, S);
    public ManualOperationService Ops => new(T.Db, S);
    public PostingService Posting => new(T.Db, S);
    public ReportService Reports => new(T.Db, S);
    public PeriodService Periods => new(T.Db, S);

    public static async Task<Books> CreateAsync(TestDb t, AppSession? s = null)
    {
        s ??= await t.SessionAsync();
        var co = await new CompanyService(t.Db, s).SaveAsync(new Company { Name = "Test Contabil SRL" });
        var accounts = (await new ChartService(t.Db, s).ListAsync(co.Id)).ToDictionary(a => a.Code);
        return new Books { T = t, S = s, CompanyId = co.Id, Accounts = accounts };
    }

    public Guid A(string code) => Accounts[code].Id;

    public Task<AnalyticItem> NewAnalyticAsync(string kind, string name) =>
        Analytics.SaveAsync(CompanyId, new AnalyticItem { KindCode = kind, Name = name });

    public static EntryLine L(Guid? dt, Guid? ct, decimal amount, Guid?[]? dsc = null, Guid?[]? csc = null,
        decimal qty = 0, string? cur = null, decimal curAmount = 0, string? content = null) => new()
    {
        DebitAccountId = dt, CreditAccountId = ct, Amount = amount, Quantity = qty, CurrencyCode = cur, CurrencyAmount = curAmount,
        DebitSubconto = Pad(dsc), CreditSubconto = Pad(csc), Content = content,
    };

    private static Guid?[] Pad(Guid?[]? x) { var r = new Guid?[3]; x?.CopyTo(r, 0); return r; }

    public ManualOperation Op(DateOnly date, params EntryLine[] lines) => new()
    {
        Header = new DocumentHeader { CompanyId = CompanyId, DocType = DocumentTypes.ManualOperation, DocDate = date },
        Lines = [.. lines],
    };

    public Task<ManualOperation> PostAsync(DateOnly date, params EntryLine[] lines) => Ops.SaveAndPostAsync(Op(date, lines));
}
