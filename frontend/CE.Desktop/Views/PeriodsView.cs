using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using CE.Desktop.Ui;
using CE.Platform.Common;
using CE.Platform.Periods;

namespace CE.Desktop.Views;

/// <summary>Perioade contabile ale firmei curente: închidere până la o lună / redeschidere de la o lună (D-015).</summary>
public sealed class PeriodsView : ListViewBase<PeriodsView.Row>
{
    public sealed record Row(DateOnly Period, string Month, string Status, string? ChangedAt, string? ChangedBy, bool IsClosed);

    private readonly Workspace _ws;
    private readonly NumericUpDown _year = new() { Minimum = 1990, Maximum = 2999, Increment = 1, FormatString = "0", Width = 110 };
    private readonly TextBlock _boundary = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontWeight = Avalonia.Media.FontWeight.Bold };
    private Guid _companyId;

    public PeriodsView(Workspace ws)
    {
        _ws = ws;
        _companyId = ws.Services.Session.RequireCompany();
        Title = $"Perioade contabile — {ws.Services.Session.CompanyName}";
        _year.Value = ws.Services.Session.WorkingDate.Year;
        _year.ValueChanged += async (_, _) => await RunAsync(ReloadAsync);

        Toolbar.Children.Add(new TextBlock { Text = "Anul:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        Toolbar.Children.Add(_year);
        if (ws.Services.Session.Can(Permissions.ClosePeriods))
            Toolbar.Children.Add(FormBuilder.ToolButton("🔒 Închide până la luna selectată", "Închide luna selectată și toate lunile anterioare", () => _ = RunAsync(CloseAsync)));
        if (ws.Services.Session.Can(Permissions.ReopenPeriods))
            Toolbar.Children.Add(FormBuilder.ToolButton("🔓 Redeschide de la luna selectată", "Redeschide luna selectată și toate lunile ulterioare", () => _ = RunAsync(ReopenAsync)));
        Toolbar.Children.Add(_boundary);

        Grid.Columns.Add(new DataGridTextColumn { Header = "Luna", Binding = new Binding(nameof(Row.Month)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 150 });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Stare", Binding = new Binding(nameof(Row.Status)), Width = new DataGridLength(110) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Modificat la", Binding = new Binding(nameof(Row.ChangedAt)), Width = new DataGridLength(140) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "De către", Binding = new Binding(nameof(Row.ChangedBy)), Width = new DataGridLength(110) });
    }

    public override Size DefaultSize => new(760, 400);
    protected override bool CanEdit => false;
    protected override Func<Row, object>? KeyOf => r => r.Period;

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        var year = (int)(_year.Value ?? DateTime.Today.Year);
        var list = await _ws.Services.Periods.ListYearAsync(_companyId, year);
        var b = await _ws.Services.Periods.ClosedThroughAsync(_companyId);
        _boundary.Text = b is { } d ? $"Închis până la: {PeriodMath.Describe(d)} inclusiv" : "Nicio perioadă închisă";
        return list.Select(p => new Row(p.Period, $"{PeriodMath.MonthName(p.Period.Month)} {p.Period.Year}",
            p.Status == PeriodStatus.Closed ? "🔒 închisă" : "deschisă",
            p.ChangedAt?.ToLocalTime().ToString("dd.MM.yyyy HH:mm"), p.ChangedBy, p.Status == PeriodStatus.Closed)).ToList();
    }

    private async Task CloseAsync()
    {
        if (Selected is not { } r) return;
        if (!await Dialogs.ConfirmAsync(OwnerWindow,
                $"Închideți perioada până la {PeriodMath.Describe(r.Period)} inclusiv?\n\nDocumentele din lunile închise nu vor mai putea fi modificate sau contabilizate.")) return;
        await _ws.Services.Periods.CloseThroughAsync(_companyId, r.Period);
        await ReloadAsync();
    }

    private async Task ReopenAsync()
    {
        if (Selected is not { } r) return;
        if (!await Dialogs.ConfirmAsync(OwnerWindow,
                $"Redeschideți perioada începând cu {PeriodMath.Describe(r.Period)}?\n\nToate lunile ulterioare vor fi de asemenea redeschise. Operațiunea se înregistrează în jurnalul de audit.")) return;
        await _ws.Services.Periods.ReopenFromAsync(_companyId, r.Period);
        await ReloadAsync();
    }
}
