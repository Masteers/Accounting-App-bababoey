using CE.Platform.Common;
using CE.Platform.Companies;
using CE.Platform.Periods;
using CE.Platform.Security;

namespace CE.Application;

/// <summary>Contextul de lucru al utilizatorului conectat: utilizator, firmă curentă, dată de lucru (1C: рабочая дата).</summary>
public sealed class AppSession
{
    public AppUser? User { get; private set; }
    public Guid? CompanyId { get; private set; }
    public string? CompanyName { get; private set; }
    public DateOnly WorkingDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    public string ClientInfo { get; init; } = Environment.MachineName;

    public event EventHandler? Changed;

    public AppUser RequireUser() => User ?? throw new DomainException("Nu sunteți autentificat.");
    public Guid RequireCompany() => CompanyId ?? throw new DomainException("Selectați firma curentă.");

    public void SignIn(AppUser user) { User = user; Changed?.Invoke(this, EventArgs.Empty); }
    public void SelectCompany(Guid? id, string? name) { CompanyId = id; CompanyName = name; Changed?.Invoke(this, EventArgs.Empty); }
    public void SetWorkingDate(DateOnly date) { WorkingDate = date; Changed?.Invoke(this, EventArgs.Empty); }

    public bool Can(string permission) => User is not null && Permissions.Has(User.Roles, permission);

    public void Demand(string permission)
    {
        RequireUser();
        if (!Can(permission)) throw new AccessDeniedException(permission);
    }
}

public sealed record CompanyListItem(Guid Id, string Name, string? LegalForm, string? FiscalCode, string? VatCode, bool IsVatPayer, bool IsMarkedDeleted,
    bool IsActive = true, string TaxRegime = "general");

public interface ICompanyService
{
    /// <summary>Firmele vizibile utilizatorului curent (administratorul le vede pe toate).</summary>
    Task<IReadOnlyList<CompanyListItem>> ListAsync(bool includeMarkedDeleted, CancellationToken ct = default);
    Task<Company> GetAsync(Guid id, CancellationToken ct = default);
    /// <summary>Creează sau actualizează; întoarce obiectul salvat (cu RowVersion nou).</summary>
    Task<Company> SaveAsync(Company company, CancellationToken ct = default);
    Task SetMarkedDeletedAsync(Guid id, bool marked, CancellationToken ct = default);
    /// <summary>Firmă nouă cu configurația celei sursă, fără cod fiscal, documente, solduri sau înregistrări.</summary>
    Task<Company> DuplicateAsync(Guid sourceId, string newName, CancellationToken ct = default);
}

public interface ICompanySettingService
{
    /// <summary>Valoarea valabilă la data dată (ultimul rând cu valid_from ≤ data).</summary>
    Task<string?> GetAsync(Guid companyId, string key, DateOnly at, CancellationToken ct = default);
    Task SetAsync(Guid companyId, string key, DateOnly validFrom, string? value, CancellationToken ct = default);
    Task<IReadOnlyList<(DateOnly ValidFrom, string? Value)>> HistoryAsync(Guid companyId, string key, CancellationToken ct = default);
}

public interface IUserService
{
    Task<bool> AnyUsersAsync(CancellationToken ct = default);
    /// <summary>Creează primul administrator; refuzat dacă există deja utilizatori.</summary>
    Task<AppUser> CreateInitialAdministratorAsync(string login, string fullName, string password, CancellationToken ct = default);
    /// <summary>Autentificare; null dacă login/parolă greșite sau utilizator inactiv. Scrie în audit.</summary>
    Task<AppUser?> AuthenticateAsync(string login, string password, CancellationToken ct = default);
    /// <summary>Pentru modul linie de comandă (acces direct la bază): utilizatorul activ cu login-ul dat; se scrie în audit.</summary>
    Task<AppUser?> FindActiveForCliAsync(string login, CancellationToken ct = default);
    Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken ct = default);
    Task<AppUser> GetAsync(Guid id, CancellationToken ct = default);
    /// <summary>Salvează utilizatorul; newPassword obligatoriu la creare, opțional la modificare.</summary>
    Task<AppUser> SaveAsync(AppUser user, string? newPassword, CancellationToken ct = default);
}

public interface IPeriodService
{
    Task<IReadOnlyList<AccountingPeriod>> ListYearAsync(Guid companyId, int year, CancellationToken ct = default);
    Task<bool> IsClosedAsync(Guid companyId, DateOnly date, CancellationToken ct = default);
    /// <summary>Ultima lună închisă (granița de interdicție) sau null.</summary>
    Task<DateOnly?> ClosedThroughAsync(Guid companyId, CancellationToken ct = default);
    /// <summary>Închide luna dată și toate lunile anterioare (D-015).</summary>
    Task CloseThroughAsync(Guid companyId, DateOnly month, CancellationToken ct = default);
    /// <summary>Redeschide luna dată și toate lunile ulterioare (D-015).</summary>
    Task ReopenFromAsync(Guid companyId, DateOnly month, CancellationToken ct = default);
}

public interface INumberingService
{
    /// <summary>Următorul număr de document, formatat: prefix + număr cu zerouri (ex. „FA-000017”).</summary>
    Task<string> NextAsync(Guid companyId, string docType, string prefix, int year, int width = 6, CancellationToken ct = default);
}

public sealed record AuditEntry(long Id, DateTimeOffset At, string? UserLogin, string Action, string ObjectType, string? ObjectId, string? NewValue);

public interface IAuditQuery
{
    Task<IReadOnlyList<AuditEntry>> RecentAsync(Guid? companyId, int limit, CancellationToken ct = default);
}
