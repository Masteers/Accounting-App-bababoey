using CE.Desktop.Mdi;
using CE.Desktop.Services;

namespace CE.Desktop.Views;

/// <summary>Ce primesc ferestrele interioare: serviciile, zona MDI și notificări între ferestre.</summary>
public sealed class Workspace(AppServices services, MdiHost host)
{
    public AppServices Services { get; } = services;
    public MdiHost Host { get; } = host;

    /// <summary>O firmă a fost creată/modificată — listele și selectorul de firmă se reîncarcă.</summary>
    public event EventHandler? CompaniesChanged;
    public void NotifyCompaniesChanged() => CompaniesChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>Documente create/modificate/contabilizate — jurnalele și rapoartele deschise se pot reîncărca.</summary>
    public event EventHandler? DocumentsChanged;
    public void NotifyDocumentsChanged() => DocumentsChanged?.Invoke(this, EventArgs.Empty);

    public event EventHandler? ChartChanged;
    public void NotifyChartChanged() { _accounts = null; ChartChanged?.Invoke(this, EventArgs.Empty); }

    public event EventHandler<string>? AnalyticsChanged;
    public void NotifyAnalyticsChanged(string kind) { _analytics.Remove(kind); AnalyticsChanged?.Invoke(this, kind); }

    private IReadOnlyList<CE.Platform.Accounting.Account>? _accounts;
    private Guid? _accountsCompany;
    private readonly Dictionary<string, IReadOnlyList<CE.Platform.Accounting.AnalyticItem>> _analytics = [];
    private Guid? _analyticsCompany;

    /// <summary>Planul de conturi al firmei curente (cache, invalidat la modificări sau la schimbarea firmei).</summary>
    public async Task<IReadOnlyList<CE.Platform.Accounting.Account>> AccountsAsync()
    {
        var co = Services.Session.RequireCompany();
        if (_accounts is null || _accountsCompany != co)
        {
            _accounts = await Services.Chart.ListAsync(co);
            _accountsCompany = co;
        }
        return _accounts;
    }

    public async Task<IReadOnlyList<CE.Platform.Accounting.AnalyticItem>> AnalyticsAsync(string kind)
    {
        var co = Services.Session.RequireCompany();
        if (_analyticsCompany != co) { _analytics.Clear(); _analyticsCompany = co; }
        if (!_analytics.TryGetValue(kind, out var list))
            _analytics[kind] = list = await Services.Analytics.ListAsync(co, kind, false);
        return list;
    }

    /// <summary>Doar din cache (fără acces la bază) — pentru afișări sincrone.</summary>
    public IReadOnlyList<CE.Platform.Accounting.AnalyticItem> CachedAnalytics(string kind) =>
        _analytics.TryGetValue(kind, out var l) ? l : [];

    public IReadOnlyList<CE.Platform.Accounting.SubcontoKind> SubcontoKinds { get; set; } = [];

    public string KindName(string? code) => code is null ? "" : SubcontoKinds.FirstOrDefault(k => k.Code == code)?.NameRo ?? code;

    public event EventHandler? UsersChanged;
    public void NotifyUsersChanged() => UsersChanged?.Invoke(this, EventArgs.Empty);
}
