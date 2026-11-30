using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using CE.Application;

namespace CE.Desktop.Views;

/// <summary>Jurnalul de audit (ultimele 500 de evenimente pentru firma curentă sau toate).</summary>
public sealed class AuditView : ListViewBase<AuditView.Row>
{
    public sealed record Row(long Id, string At, string? User, string Action, string Object, string? Details);

    private readonly Workspace _ws;
    private readonly CheckBox _allCompanies = new() { Content = "Toate firmele / evenimente globale", Margin = new Thickness(8, 0) };

    public AuditView(Workspace ws)
    {
        _ws = ws;
        Title = "Jurnal de audit";
        Toolbar.Children.Add(Ui.FormBuilder.ToolButton("⟳ Actualizează", "Reîmprospătează (F5)", () => _ = RunAsync(ReloadAsync)));
        Toolbar.Children.Add(_allCompanies);
        _allCompanies.IsChecked = ws.Services.Session.CompanyId is null;
        _allCompanies.IsCheckedChanged += async (_, _) => await RunAsync(ReloadAsync);
        Grid.Columns.Add(new DataGridTextColumn { Header = "Nr.", Binding = new Binding(nameof(Row.Id)), Width = new DataGridLength(60) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Data și ora", Binding = new Binding(nameof(Row.At)), Width = new DataGridLength(140) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Utilizator", Binding = new Binding(nameof(Row.User)), Width = new DataGridLength(90) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Acțiune", Binding = new Binding(nameof(Row.Action)), Width = new DataGridLength(110) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Obiect", Binding = new Binding(nameof(Row.Object)), Width = new DataGridLength(160) });
        Grid.Columns.Add(new DataGridTextColumn { Header = "Detalii", Binding = new Binding(nameof(Row.Details)), Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 150 });
    }

    public override Size DefaultSize => new(900, 420);
    protected override bool CanEdit => false;

    protected override async Task<IReadOnlyList<Row>> LoadAsync()
    {
        var company = _allCompanies.IsChecked == true ? null : _ws.Services.Session.CompanyId;
        var items = await _ws.Services.AuditLog.RecentAsync(company, 500);
        return items.Select(a => new Row(a.Id, a.At.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"), a.UserLogin, a.Action,
            $"{a.ObjectType} {a.ObjectId}", a.NewValue)).ToList();
    }
}
