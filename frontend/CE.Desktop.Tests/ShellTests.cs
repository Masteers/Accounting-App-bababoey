using CE.Platform.Tax;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CE.Desktop;
using CE.Desktop.Services;
using CE.Desktop.Views;
using CE.Platform.Companies;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AvaloniaTestApplication(typeof(CE.Desktop.Tests.TestAppBuilder))]

namespace CE.Desktop.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .WithInterFont();
}

/// <summary>Verifică shell-ul desktop pe o bază reală (Testcontainers) și salvează capturi de ecran.</summary>
public class ShellTests
{
    private static readonly Lazy<Task<PostgreSqlContainer>> Container = new(async () =>
    {
        var c = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await c.StartAsync();
        return c;
    });

    private static readonly string ScreenDir = Path.Combine(AppContext.BaseDirectory, "screens");

    private static readonly List<string> ShownDialogs = [];

    static ShellTests()
    {
        CE.Desktop.Ui.Dialogs.Interceptor = (title, text) =>
        {
            lock (ShownDialogs) ShownDialogs.Add($"{title}: {text}");
            return CE.Desktop.Ui.DialogResult.Yes;
        };
    }

    private static async Task<AppServices> NewServicesAsync()
    {
        // CE_TEST_PG: un server PostgreSQL existent (fără Docker), ca în CE.Tests
        var server = Environment.GetEnvironmentVariable("CE_TEST_PG") is { Length: > 0 } env ? env : (await Container.Value).GetConnectionString();
        var name = "ui_" + Guid.NewGuid().ToString("N");
        await using (var c = new NpgsqlConnection(server))
        {
            await c.OpenAsync();
            await new NpgsqlCommand($"create database {name}", c).ExecuteNonQueryAsync();
        }
        var cs = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        var services = new AppServices(cs, new ClientState());
        await services.MigrateAsync();
        return services;
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 10000)
    {
        var start = Environment.TickCount64;
        while (!condition())
        {
            if (Environment.TickCount64 - start > timeoutMs)
                throw new TimeoutException("Condiția UI nu a fost îndeplinită. Dialoguri: " + string.Join(" | ", ShownDialogs));
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(30);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Snap(Window w, string file)
    {
        Directory.CreateDirectory(ScreenDir);
        Dispatcher.UIThread.RunJobs();
        w.CaptureRenderedFrame()?.Save(Path.Combine(ScreenDir, file));
    }

    [AvaloniaFact]
    public async Task First_run_creates_admin_then_login_works()
    {
        var services = await NewServicesAsync();
        var first = new LoginWindow(services, firstRun: true);
        first.Show();
        Dispatcher.UIThread.RunJobs();
        Snap(first, "01_primul_administrator.png");
        var boxes = first.GetVisualDescendants().OfType<TextBox>().ToList();
        Assert.Equal(4, boxes.Count);
        boxes[1].Text = "Administrator test";
        boxes[2].Text = boxes[3].Text = "parola123";
        first.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Creează")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(() => first.User is not null);
        Assert.Equal("admin", first.User!.Login);
        Assert.True(first.User.IsAdmin);
    }

    [AvaloniaFact]
    public async Task Manual_operation_form_posts_and_reports_show_it()
    {
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL", FiscalCode = "1000000000001" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 1, 31));
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);
        var bank = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "bank_account", Name = "Cont curent (test)" });
        var client = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Client test" });

        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        await WaitUntil(() => main.Workspace.SubcontoKinds.Count > 0);

        var op = ManualOperationView.New(main.Workspace);
        op.Lines =
        [
            new CE.Platform.Documents.EntryLine { DebitAccountId = acc["242.1"].Id, CreditAccountId = acc["000"].Id, Amount = 10_000m, DebitSubconto = [bank.Id, null, null], Content = "Sold inițial (test)" },
            new CE.Platform.Documents.EntryLine { DebitAccountId = acc["221.1"].Id, CreditAccountId = acc["611.3"].Id, Amount = 1_500m, DebitSubconto = [client.Id, null, null], Content = "Servicii (test)" },
        ];
        var form = new ManualOperationView(main.Workspace, op);
        main.Host.Open(form);
        await WaitUntil(() => form.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is System.Collections.IEnumerable e && e.Cast<object>().Count() == 2);
        await WaitUntil(() => form.GetVisualDescendants().OfType<ComboBox>().Any(c => c.SelectedItem?.ToString()?.StartsWith("242.1") == true));
        main.Host.Active!.ToggleMaximize();
        Snap(main, "06_operatie_manuala.png");

        form.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Salvează")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(() => form.Title.StartsWith("Operație manuală nr. 000001"));
        lock (ShownDialogs) ShownDialogs.Clear();
        form.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Contabilizează")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(() => form.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "✔ Contabilizat"));
        Assert.Empty(ShownDialogs);
        await form.Frame!.CloseAsync();
        Assert.Empty(ShownDialogs);   // salvat → fără „Salvați modificările?”

        var tb = new TrialBalanceView(main.Workspace);
        main.Host.Open(tb);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => tb.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<TrialBalanceView.Row> r && r.Any());
        var rows = ((IEnumerable<TrialBalanceView.Row>)tb.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
        var total = rows.Single(r => r.IsTotal);
        Assert.Equal("11 500,00", total.TurnoverDt);
        Assert.Equal(total.TurnoverDt, total.TurnoverCt);
        Assert.Equal("1 500,00", rows.Single(r => r.Code == "221").ClosingDt);
        await Task.Delay(200);
        Snap(main, "07_balanta_de_verificare.png");

        var card = new AccountCardView(main.Workspace, acc["221"], new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));
        main.Host.Open(card);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => card.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<AccountCardView.Row> r && r.Count() == 3);
        await Task.Delay(200);
        Snap(main, "08_fisa_contului.png");

        var chart = new ChartView(main.Workspace);
        main.Host.Open(chart);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => chart.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<ChartView.Row> r && r.Count() == 536);
        await Task.Delay(200);
        Snap(main, "09_plan_de_conturi.png");

        var journal = new DocumentJournalView(main.Workspace);
        main.Host.Open(journal);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => journal.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<DocumentJournalView.Row> r && r.Count() == 1);
        await Task.Delay(200);
        Snap(main, "10_jurnal_operatii.png");
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    /// <summary>Textul vizibil al unui buton (simplu sau pictogramă + text).</summary>
    private static string Label(Button b) => b.Content switch
    {
        string s => s,
        StackPanel p => string.Join(" ", p.Children.OfType<TextBlock>().Select(t => t.Text)),
        _ => "",
    };

    private static bool HasButton(Control root, string text) =>
        root.GetVisualDescendants().OfType<Button>().Any(b => Label(b) == text || Label(b) == CE.Desktop.Ui.Icons.Split(text).Text);

    private static void Click(Control root, string text) =>
        root.GetVisualDescendants().OfType<Button>().First(b => Label(b) == text || Label(b) == CE.Desktop.Ui.Icons.Split(text).Text)
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task Bank_and_cash_forms_post_print_and_report()
    {
        CE.Desktop.Ui.Print.SuppressOpen = true;
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL", FiscalCode = "1000000000001" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 3, 2));
        await services.Settings.SetAsync(co.Id, CompanySettingKeys.Cashier, new DateOnly(2026, 1, 1), "Casier Test");
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);
        var bank = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "bank_account", Name = "Cont curent (test)" });
        var client = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Client test" });

        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        await WaitUntil(() => main.Workspace.SubcontoKinds.Count > 0);

        var st = new CE.Platform.Documents.BankStatement
        {
            Header = new CE.Platform.Documents.DocumentHeader { CompanyId = co.Id, DocType = "bank_statement", DocDate = new DateOnly(2026, 3, 2) },
            BankAccountId = acc["242.1"].Id, BankItemId = bank.Id,
            Lines = [new CE.Platform.Documents.BankLine { Direction = 1, CorrAccountId = acc["221.1"].Id, Subconto = [client.Id, null, null], Amount = 5000, PaymentNo = "17", Content = "Plata pentru servicii (test)" }],
        };
        var sv = new BankStatementView(main.Workspace, st);
        main.Host.Open(sv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => sv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Sold final: 5 000,00") == true));
        Snap(main, "14_extras_bancar.png");
        lock (ShownDialogs) ShownDialogs.Clear();
        Click(sv, "OK");
        await WaitUntil(() => main.Host.Windows.Count == 0);
        Assert.Empty(ShownDialogs);

        var ord = new CE.Platform.Documents.CashOrder
        {
            Header = new CE.Platform.Documents.DocumentHeader { CompanyId = co.Id, DocType = "cash_receipt", DocDate = new DateOnly(2026, 3, 2) },
            CashAccountId = acc["241.1"].Id, CorrAccountId = acc["242.1"].Id, Subconto = [bank.Id, null, null], Amount = 1500, Person = "Ion Popescu", Basis = "Ridicare numerar",
        };
        var cv = new CashOrderView(main.Workspace, ord);
        main.Host.Open(cv);
        await WaitUntil(() => cv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "O mie cinci sute de lei 00 bani"));
        Snap(main, "15_dispozitie_incasare.png");
        Click(cv, "Contabilizează");
        await WaitUntil(() => cv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "✔ Contabilizat"));
        Click(cv, "Tipărește");
        await WaitUntil(() => CE.Desktop.Ui.Print.LastFile is { } f && File.ReadAllText(f).Contains("DISPOZIȚIE DE ÎNCASARE"));
        var html = File.ReadAllText(CE.Desktop.Ui.Print.LastFile!);
        Assert.Contains("O mie cinci sute de lei 00 bani", html);
        Assert.Contains("Casier Test", html);
        await cv.Frame!.CloseAsync();

        var book = new CashBookView(main.Workspace);
        main.Host.Open(book);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => book.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<CashBookView.Row> r && r.Count() == 3);
        await Task.Delay(200);
        Snap(main, "16_registrul_de_casa.png");

        var act = new ReconciliationActView(main.Workspace, client.Id, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31));
        main.Host.Open(act);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => act.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<ReconciliationActView.Row> r && r.Count() == 4);
        await Task.Delay(200);
        Snap(main, "17_act_de_verificare.png");
        Click(act, "🖨 Tipărește");
        await WaitUntil(() => File.ReadAllText(CE.Desktop.Ui.Print.LastFile!).Contains("ACT DE VERIFICARE"));
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    [AvaloniaFact]
    public async Task Stock_forms_receipt_invoice_print_and_inventory()
    {
        CE.Desktop.Ui.Print.SuppressOpen = true;
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL", FiscalCode = "1000000000001", IsVatPayer = true, VatCode = "1234567" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 3, 10));
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);
        var item = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "item", Name = "Marfa test" } };
        item["item_kind"] = "goods"; item["unit"] = "buc"; item["vat_rate"] = 20m; item["price"] = 100m;
        item = await services.Catalogs.SaveAsync(co.Id, "item", item);
        var wh = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "accountable", Name = "Depozit (test)" });
        var sup = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Furnizor test" });
        var cli = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Client test" });

        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        await WaitUntil(() => main.Workspace.SubcontoKinds.Count > 0);
        CE.Platform.Documents.DocumentHeader H(string t) => new() { CompanyId = co.Id, DocType = t, DocDate = new DateOnly(2026, 3, 10) };

        var receipt = new CE.Platform.Documents.StockDocument
        {
            Header = H("goods_receipt"), CounterpartyId = sup.Id, WarehouseId = wh.Id, PartnerDocNo = "AA 123",
            Lines = [new CE.Platform.Documents.StockLine { ItemId = item.Base.Id, AccountId = acc["217.1"].Id, Quantity = 10, Price = 100, VatRate = 20 }],
        };
        var rv = new StockDocView(main.Workspace, receipt);
        main.Host.Open(rv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => rv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Total: 1 200,00") == true));
        Snap(main, "18_receptie.png");
        Click(rv, "Tipărește");   // salvează documentul nou, apoi deschide forma de tipar
        await WaitUntil(() => main.Host.Windows.Any(w => w.View is PrintPreviewView));
        var rp = (PrintPreviewView)main.Host.Windows.First(w => w.View is PrintPreviewView).View;
        var rhtml = rp.Document.ToHtmlBody();
        Assert.Contains("FACTURĂ DE ACHIZIȚIE (RECEPȚIA MĂRFURILOR) nr. 000001", rhtml);
        Assert.Contains("Furnizor test", rhtml);
        Assert.Contains("AA 123", rhtml);
        Assert.Contains("1 200,00", rhtml);
        main.Host.Active!.ToggleMaximize();
        await Task.Delay(200);
        Snap(main, "33_receptie_forma_de_tipar.png");
        PrintPreviewView.SuppressPicker = true;
        Click(rp, "Salvează PDF…");
        await WaitUntil(() => PrintPreviewView.LastPdf is { } pdf && File.Exists(pdf));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(PrintPreviewView.LastPdf!)[..4]));
        await rp.Frame!.CloseAsync();
        Click(rv, "OK");
        await WaitUntil(() => main.Host.Windows.Count == 0);

        var invoice = new CE.Platform.Documents.StockDocument
        {
            Header = H("sales_invoice"), CounterpartyId = cli.Id, WarehouseId = wh.Id,
            Lines = [new CE.Platform.Documents.StockLine { ItemId = item.Base.Id, AccountId = acc["217.1"].Id, RevenueAccountId = acc["611.2"].Id, CostAccountId = acc["711.2"].Id, Quantity = 4, Price = 150, VatRate = 20 }],
        };
        var iv = new StockDocView(main.Workspace, invoice);
        main.Host.Open(iv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => iv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Total: 720,00") == true));
        Click(iv, "Contabilizează");
        await WaitUntil(() => iv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "✔ Contabilizat"));
        Snap(main, "19_factura.png");
        Click(iv, "Tipărește");
        await WaitUntil(() => main.Host.Windows.Any(w => w.View is PrintPreviewView));
        var ip = (PrintPreviewView)main.Host.Windows.First(w => w.View is PrintPreviewView).View;
        Click(ip, "Tipărește");   // forma HTML pentru imprimantă
        await WaitUntil(() => CE.Desktop.Ui.Print.LastFile is { } f && File.ReadAllText(f).Contains("FACTURĂ"));
        var html = File.ReadAllText(CE.Desktop.Ui.Print.LastFile!);
        Assert.Contains("Șapte sute douăzeci de lei 00 bani", html);
        Assert.Contains("Marfa test", html);
        await ip.Frame!.CloseAsync();
        await iv.Frame!.CloseAsync();

        var sb = new StockBalanceView(main.Workspace);
        main.Host.Open(sb);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => sb.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<StockBalanceView.Row> r && r.Count() == 2);
        var row = ((IEnumerable<StockBalanceView.Row>)sb.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).First();
        Assert.Equal(("6", "600,00"), (row.Qty, row.Amount));
        await Task.Delay(200);
        Snap(main, "20_situatia_stocurilor.png");
        await sb.Frame!.CloseAsync();

        var inv = new StockDocView(main.Workspace, new CE.Platform.Documents.StockDocument { Header = H("inventory_count"), WarehouseId = wh.Id });
        main.Host.Open(inv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => inv.GetVisualDescendants().OfType<Button>().Any(b => HasButton(inv, "⇩ Completează din sold")) && inv.Title.Contains("Inventarierea"));
        await Task.Delay(300);
        Click(inv, "⇩ Completează din sold");
        await WaitUntil(() => inv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource is IEnumerable<StockDocView.LineRow> r && r.Any(x => x.Item == "Marfa test" && x.Book == "6"));
        Snap(main, "21_inventariere.png");
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    [AvaloniaFact]
    public async Task Vat_register_and_summary_views()
    {
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL", FiscalCode = "1000000000001", IsVatPayer = true, VatCode = "1234567" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 5, 15));
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);
        var item = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "item", Name = "Marfa test" });
        var wh = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "accountable", Name = "Depozit" });
        var cp = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Partener test" });
        CE.Platform.Documents.StockDocument Doc(string t, decimal price) => new()
        {
            Header = new CE.Platform.Documents.DocumentHeader { CompanyId = co.Id, DocType = t, DocDate = new DateOnly(2026, 5, 10) }, CounterpartyId = cp.Id, WarehouseId = wh.Id,
            SettlementAccountId = acc[t == "goods_receipt" ? "521.1" : "221.1"].Id, VatAccountId = acc["534.4"].Id, FiscalInvoiceNo = t == "sales_invoice" ? "EAA0000001" : null,
            Lines = [new CE.Platform.Documents.StockLine { ItemId = item.Id, AccountId = acc["217.1"].Id, RevenueAccountId = acc["611.2"].Id, CostAccountId = acc["711.2"].Id, Quantity = 2, Price = price, VatRate = 20 }],
        };
        await services.Stock.SaveAsync(Doc("goods_receipt", 100), post: true);
        await services.Stock.SaveAsync(Doc("sales_invoice", 300), post: true);

        var main = new MainWindow(services) { Width = 1366, Height = 800 };
        main.Show();
        var reg = new VatRegisterView(main.Workspace, sales: true);
        main.Host.Open(reg);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => reg.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<VatRegisterView.Row> r && r.Count() == 2);
        var first = ((IEnumerable<VatRegisterView.Row>)reg.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).First();
        Assert.Equal(("EAA0000001", "600,00", "120,00"), (first.Invoice, first.B20, first.V20));
        await Task.Delay(200);
        Snap(main, "22_registrul_livrarilor.png");

        var sum = new VatSummaryView(main.Workspace);
        main.Host.Open(sum);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => sum.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<VatSummaryView.Row> r && r.Any());
        var rows = ((IEnumerable<VatSummaryView.Row>)sum.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
        Assert.Equal("80,00", rows.Single(r => r.Indicator == "TVA de plată la buget").Vat);   // 120 − 40
        await Task.Delay(200);
        Snap(main, "23_calculul_tva.png");
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    [AvaloniaFact]
    public async Task Fixed_asset_card_depreciation_and_register()
    {
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 2, 15));
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);
        var item = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "fixed_asset", Name = "Calculator (test)" } };
        item["inventory_no"] = "INV-7"; item["annual_rate"] = 20m; item["commissioning_date"] = new DateOnly(2026, 1, 10);
        item["depreciation_account_id"] = acc["124.3"].Id; item["expense_account_id"] = acc["713.2"].Id;
        item = await services.Catalogs.SaveAsync(co.Id, "fixed_asset", item);
        var sup = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Furnizor test" });
        await services.Assets.SaveAsync(new CE.Platform.Documents.AssetDocument
        {
            Header = new CE.Platform.Documents.DocumentHeader { CompanyId = co.Id, DocType = "asset_commissioning", DocDate = new DateOnly(2026, 1, 10) },
            Lines = [new CE.Platform.Documents.AssetLine { AssetId = item.Base.Id, AssetAccountId = acc["123.3"].Id, SourceAccountId = acc["521.1"].Id, SourceSc1 = sup.Id, Amount = 24000 }],
        }, post: true);

        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        var card = new CatalogFormView(main.Workspace, CE.Platform.Catalogs.CatalogRegistry.Get("fixed_asset"), item);
        main.Host.Open(card);
        await WaitUntil(() => card.GetVisualDescendants().OfType<ComboBox>().Any(c => c.SelectedItem?.ToString()?.StartsWith("124.3") == true));
        Snap(main, "24_fisa_mijloc_fix.png");
        await card.Frame!.CloseAsync();

        var dv = (AssetDocView)DocumentForms.New(main.Workspace, "depreciation");
        main.Host.Open(dv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => dv.GetVisualDescendants().OfType<Button>().Any(b => HasButton(dv, "⚙ Calculează")) && dv.Title.Contains("amortizării"));
        await Task.Delay(300);
        Click(dv, "⚙ Calculează");
        await WaitUntil(() => dv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Total: 400,00"));   // 24000 × 20% / 12
        Snap(main, "25_calculul_amortizarii.png");
        Click(dv, "OK");
        await WaitUntil(() => main.Host.Windows.Count == 0);

        var reg = new AssetRegisterView(main.Workspace);
        main.Host.Open(reg);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => reg.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<AssetRegisterView.Row> r && r.Count() == 2);
        var row = ((IEnumerable<AssetRegisterView.Row>)reg.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).First();
        Assert.Equal(("24 000,00", "400,00", "23 600,00"), (row.Cost, row.Accumulated, row.Book));
        await Task.Delay(200);
        Snap(main, "26_registrul_mijloacelor_fixe.png");
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    [AvaloniaFact]
    public async Task Payroll_params_calculation_print_and_summary()
    {
        CE.Desktop.Ui.Print.SuppressOpen = true;
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL", FiscalCode = "1000000000001" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 2, 27));
        await services.Payroll.EnsureDefaultsAsync(co.Id);
        foreach (var (name, salary) in new[] { ("Angajat Unu (test)", 10000m), ("Angajat Doi (test)", 7000m) })
        {
            var e = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "employee", Name = name } };
            e["base_salary"] = salary; e["hire_date"] = new DateOnly(2025, 1, 1);
            await services.Catalogs.SaveAsync(co.Id, "employee", e);
        }
        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();

        var pv = new PayrollParamsView(main.Workspace);
        main.Host.Open(pv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => pv.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<PayrollParamsView.Row> r && r.Count() == 8);
        await Task.Delay(200);
        Snap(main, "27_parametrii_salarizare.png");
        await pv.Frame!.CloseAsync();

        var dv = (PayrollDocView)DocumentForms.New(main.Workspace, "payroll");
        main.Host.Open(dv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => dv.GetVisualDescendants().OfType<Button>().Any(b => HasButton(dv, "⚙ Completează")) && dv.Title.Contains("salariului"));
        await Task.Delay(300);
        Click(dv, "⚙ Completează");
        await WaitUntil(() => dv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource is IEnumerable<PayrollDocView.LineRow> r && r.Count() == 2);
        Snap(main, "28_calculul_salariului.png");
        Click(dv, "Contabilizează");
        await WaitUntil(() => dv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "✔ Contabilizat"));
        Click(dv, "Tipărește");
        await WaitUntil(() => CE.Desktop.Ui.Print.LastFile is { } f && File.ReadAllText(f).Contains("STATUL DE PLATĂ"));
        var html = File.ReadAllText(CE.Desktop.Ui.Print.LastFile!);
        Assert.Contains("8 305,00", html);
        Assert.Contains("Fluturaș", html);
        await dv.Frame!.CloseAsync();

        var sv = new PayrollSummaryView(main.Workspace);
        main.Host.Open(sv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => sv.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<PayrollSummaryView.Row> r && r.Count() == 3);
        var total = ((IEnumerable<PayrollSummaryView.Row>)sv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).Last();
        Assert.Equal("17 000,00", total.Gross);
        await Task.Delay(200);
        Snap(main, "29_situatia_salariilor.png");
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    [AvaloniaFact]
    public async Task Closing_and_financial_statements()
    {
        CE.Desktop.Ui.Print.SuppressOpen = true;
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 12, 31));
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);
        async Task Post(string dt, string ct, decimal amount, DateOnly d) =>
            await services.ManualOperations.SaveAndPostAsync(new CE.Platform.Documents.ManualOperation
            {
                Header = new CE.Platform.Documents.DocumentHeader { CompanyId = co.Id, DocType = "manual_operation", DocDate = d },
                Lines = [new CE.Platform.Documents.EntryLine { DebitAccountId = acc[dt].Id, CreditAccountId = acc[ct].Id, Amount = amount }],
            });
        await Post("242.1", "611.3", 5000, new DateOnly(2026, 5, 1));
        await Post("713.5", "242.1", 1200, new DateOnly(2026, 6, 1));

        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        var cv = (ClosingDocView)DocumentForms.New(main.Workspace, "period_closing");
        main.Host.Open(cv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => cv.GetVisualDescendants().OfType<ComboBox>().Any(c => c.SelectedItem?.ToString()?.StartsWith("351") == true));
        Click(cv, "Previzualizează înregistrările");
        await WaitUntil(() => cv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource is IEnumerable<ClosingDocView.Row> r && r.Count() == 3);
        Snap(main, "30_inchiderea_conturilor.png");
        Click(cv, "OK");
        await WaitUntil(() => main.Host.Windows.Count == 0);

        var pl = new FinancialStatementView(main.Workspace, "PL");
        main.Host.Open(pl);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => pl.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<FinancialStatementView.Row> r && r.Any(x => x.Code == "RN"));
        var rn = ((IEnumerable<FinancialStatementView.Row>)pl.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).Single(x => x.Code == "RN");
        Assert.Equal("3 800,00", rn.Current);
        await Task.Delay(200);
        Snap(main, "31_profit_si_pierdere.png");

        var bs = new FinancialStatementView(main.Workspace, "BS");
        main.Host.Open(bs);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => bs.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<FinancialStatementView.Row> r && r.Any(x => x.Code == "TA"));
        var rows = ((IEnumerable<FinancialStatementView.Row>)bs.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
        Assert.Equal(rows.Single(x => x.Code == "TA").Current, rows.Single(x => x.Code == "TP").Current);
        await Task.Delay(200);
        Snap(main, "32_bilant.png");

        var ch = new CorrespondenceView(main.Workspace);
        main.Host.Open(ch);
        await WaitUntil(() => ch.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<CorrespondenceView.Row> r && r.Any());
        Click(ch, "🖨 Tipărește");
        await WaitUntil(() => File.ReadAllText(CE.Desktop.Ui.Print.LastFile!).Contains("Șahmatka"));
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    [AvaloniaFact]
    public async Task Partner_catalog_form_saves_attributes()
    {
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL" });
        services.Session.SelectCompany(co.Id, co.Name);
        var main = new MainWindow(services) { Width = 1200, Height = 760 };
        main.Show();
        await WaitUntil(() => main.Workspace.SubcontoKinds.Count > 0);

        var def = CE.Platform.Catalogs.CatalogRegistry.Get("counterparty");
        var form = new CatalogFormView(main.Workspace, def, new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty" } });
        main.Host.Open(form);
        await WaitUntil(() => form.GetVisualDescendants().OfType<TextBox>().Count() > 5);
        await Task.Delay(500);   // încărcarea asincronă a formularului (listele de referințe) se termină înainte de completare
        Dispatcher.UIThread.RunJobs();
        var boxes = form.GetVisualDescendants().OfType<TextBox>().ToList();
        boxes[1].Text = "Partener Test SRL";
        boxes[3].Text = "1000000000003";           // cod fiscal (după cod, denumire, denumire completă)
        Snap(main, "11_formular_partener.png");
        form.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Salvează")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(() => form.Title.StartsWith("Partener: Partener Test SRL"));
        var list = await services.Catalogs.ListAsync(co.Id, "counterparty", false);
        Assert.Equal("1000000000003", Assert.Single(list)["fiscal_code"]);

        var lv = new CatalogListView(main.Workspace, "counterparty");
        main.Host.Open(lv);
        await WaitUntil(() => lv.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<CatalogListView.Row> r && r.Count() == 1);
        await Task.Delay(200);
        Snap(main, "12_lista_parteneri.png");
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
    }

    [AvaloniaFact]
    public async Task Main_window_opens_lists_and_forms()
    {
        var services = await NewServicesAsync();
        var admin = await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var a = await services.Companies.SaveAsync(new Company
        {
            Name = "Firmă Test SRL", LegalForm = "SRL", FiscalCode = "1000000000001", VatCode = "0000001", IsVatPayer = true,
            LegalAddress = "(adresă de test)",
        });
        await services.Companies.SaveAsync(new Company { Name = "Al Doilea Test SA", LegalForm = "SA", FiscalCode = "1000000000002" });
        services.Session.SelectCompany(a.Id, a.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 11, 30));
        await services.Periods.CloseThroughAsync(a.Id, new DateOnly(2026, 9, 1));

        var main = new MainWindow(services) { Width = 1200, Height = 760 };
        main.Show();
        await WaitUntil(() => main.Title!.Contains("Firmă Test SRL"));

        main.OpenCompanies();
        var grid = (DataGrid?)null;
        await WaitUntil(() => (grid = main.Host.Windows.SingleOrDefault()?.View.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault())
                              ?.ItemsSource is IEnumerable<CE.Application.CompanyListItem> items && items.Count() == 2);
        Snap(main, "02_lista_firme.png");

        // F2 pe rândul selectat deschide formularul firmei
        grid!.SelectedIndex = grid.ItemsSource!.Cast<CE.Application.CompanyListItem>().ToList().FindIndex(x => x.Id == a.Id);
        grid.Focus();
        main.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        await WaitUntil(() => main.Host.Windows.Count == 2);
        await WaitUntil(() => main.Host.Active!.View.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text == "(adresă de test)"));
        Assert.Equal("Firmă: Firmă Test SRL", main.Host.Active!.View.Title);
        Snap(main, "03_formular_firma.png");

        main.Host.Active.ToggleMaximize();
        lock (ShownDialogs) ShownDialogs.Clear();
        await main.Host.Active.CloseAsync();
        Assert.Empty(ShownDialogs);   // formular nemodificat → fără întrebarea „Salvați modificările?”
        Assert.Single(main.Host.Windows);

        var periods = new PeriodsView(main.Workspace);
        main.Host.Open(periods, "periods");
        await WaitUntil(() => periods.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<PeriodsView.Row> r && r.Count() == 12);
        var rows = ((IEnumerable<PeriodsView.Row>)periods.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
        Assert.Equal(9, rows.Count(r => r.IsClosed));
        main.Host.Cascade();
        Snap(main, "04_perioade.png");

        main.Host.Open(new UserListView(main.Workspace), "users");
        main.Host.TileVertically();
        await WaitUntil(() => main.Host.Windows.Count == 3);
        await Task.Delay(300);
        Snap(main, "05_ferestre_aranjate.png");
        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
        await services.DisposeAsync();
        _ = admin;
    }

    [AvaloniaFact]
    public async Task Classic_1C_interface_catalog_balances_journals_copy_and_print()
    {
        CE.Desktop.Ui.Print.SuppressOpen = true;
        PrintPreviewView.SuppressPicker = true;
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL", FiscalCode = "1000000000001", IsVatPayer = true, VatCode = "1234567" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 4, 15));
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);

        // date de test (nu provin din bazele 1C)
        var wh = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "accountable", Name = "Depozit central (test)" } };
        wh["responsible"] = "Gestionar Test"; wh["place_kind"] = "warehouse";
        wh = await services.Catalogs.SaveAsync(co.Id, "accountable", wh);
        var shop = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "accountable", Name = "Magazin (test)" } };
        shop["place_kind"] = "shop";
        await services.Catalogs.SaveAsync(co.Id, "accountable", shop);
        var item = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "item", Name = "Marfa A (test)" } };
        item["item_kind"] = "goods"; item["unit"] = "buc"; item["vat_rate"] = 20m;
        item = await services.Catalogs.SaveAsync(co.Id, "item", item);
        var sup = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Furnizor test" });
        await services.Stock.SaveAsync(new CE.Platform.Documents.StockDocument
        {
            Header = new() { CompanyId = co.Id, DocType = "goods_receipt", DocDate = new DateOnly(2026, 4, 10), Comment = "Recepție de test" },
            CounterpartyId = sup.Id, WarehouseId = wh.Base.Id, SettlementAccountId = acc["521.1"].Id, VatAccountId = acc["534.4"].Id,
            Lines = [new CE.Platform.Documents.StockLine { ItemId = item.Base.Id, AccountId = acc["217.1"].Id, Quantity = 12, Price = 25, VatRate = 20 }],
        }, post: true);

        var bankItem = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "bank_account", Name = "Cont curent (test)" });
        var cli = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Client test" });
        await services.BankCash.SaveBankStatementAsync(new CE.Platform.Documents.BankStatement
        {
            Header = new() { CompanyId = co.Id, DocDate = new DateOnly(2026, 4, 11) }, BankAccountId = acc["242.1"].Id, BankItemId = bankItem.Id,
            Lines =
            [
                new CE.Platform.Documents.BankLine { Direction = 1, CorrAccountId = acc["221.1"].Id, Subconto = [cli.Id, null, null], Amount = 900 },
                new CE.Platform.Documents.BankLine { Direction = -1, CorrAccountId = acc["521.1"].Id, Subconto = [sup.Id, null, null], Amount = 360 },
            ],
        }, post: true);
        await services.BankCash.SaveCashOrderAsync(new CE.Platform.Documents.CashOrder
        {
            Header = new() { CompanyId = co.Id, DocType = "cash_receipt", DocDate = new DateOnly(2026, 4, 12) }, CashAccountId = acc["241.1"].Id,
            CorrAccountId = acc["242.1"].Id, Subconto = [bankItem.Id, null, null], Amount = 200, Person = "Casier test", Basis = "numerar din bancă",
        }, post: true);

        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        await WaitUntil(() => main.Workspace.SubcontoKinds.Count > 0);

        // meniul principal în ordinea 1C 7.7
        var menu = main.GetVisualDescendants().OfType<Menu>().First();
        var heads = menu.Items.OfType<MenuItem>().Select(m => ((string)m.Header!).Replace("_", "")).ToList();
        Assert.Equal(["Fișier", "Acțiuni", "Operațiuni", "Nomenclatoare", "Documente", "Jurnale", "Rapoarte", "Service", "Ferestre", "Ajutor"], heads);

        // nomenclatorul gestiunilor (modelul „Справочник: Склады”) + butonul „Solduri”
        var list = new CatalogListView(main.Workspace, "accountable");
        main.Host.Open(list);
        await WaitUntil(() => list.GetVisualDescendants().OfType<DataGrid>().Any());
        var grid = list.GetVisualDescendants().OfType<DataGrid>().First();
        await WaitUntil(() => grid.ItemsSource is IEnumerable<CatalogListView.Row> r && r.Count() == 2);
        Assert.Equal(["Cod", "Denumire", "Persoana responsabilă (gestionar)", "Tipul gestiunii"], grid.Columns.Select(c => c.Header?.ToString()).Where(h => h is { Length: > 0 }).ToList());
        var depot = ((IEnumerable<CatalogListView.Row>)grid.ItemsSource!).First(r => r.Name.StartsWith("Depozit"));
        Assert.Equal(("Gestionar Test", "Depozit"), (depot.C0, depot.C1));
        grid.SelectedItem = depot;
        await Task.Delay(200);
        Snap(main, "34_nomenclator_gestiuni.png");
        Click(list, "Solduri");
        await WaitUntil(() => main.Host.Windows.Any(w => w.View is StockBalanceView));
        var bal = (StockBalanceView)main.Host.Windows.First(w => w.View is StockBalanceView).View;
        await WaitUntil(() => bal.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<StockBalanceView.Row> r && r.Count() == 2);
        var br = ((IEnumerable<StockBalanceView.Row>)bal.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).First();
        Assert.Equal(("Depozit central (test)", "12", "300,00"), (br.Warehouse, br.Qty, br.Amount));
        await bal.Frame!.CloseAsync();

        // „Acțiuni → Tipărește” pe lista activă: forma de tipar + PDF
        await list.ExecuteAsync(CE.Desktop.Mdi.Cmd.Print);
        await WaitUntil(() => main.Host.Windows.Any(w => w.View is PrintPreviewView));
        var lp = (PrintPreviewView)main.Host.Windows.First(w => w.View is PrintPreviewView).View;
        Assert.Contains("Gestionar Test", lp.Document.ToHtmlBody());
        await lp.Frame!.CloseAsync();
        await list.Frame!.CloseAsync();

        // jurnalul achizițiilor: doar recepțiile, cu partener și gestiune
        main.OpenJournal(JournalDef.All.First(j => j.Key == "purchases"));
        var jv = (DocumentJournalView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => jv.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<DocumentJournalView.Row> r && r.Count() == 1);
        var jr = ((IEnumerable<DocumentJournalView.Row>)jv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).Single();
        Assert.Equal(("Contabilizat", "post", "Furnizor test", "Depozit central (test)", "360,00", "MDL"), (jr.Status, jr.Icon, jr.Partner, jr.Warehouse, jr.Total, jr.Currency));
        Assert.Equal(["№", "Data", "Serie", "Număr", "Furnizor", "Depozit", "Total", "Valută", "Documentul", "Stare", "Comentariu", "Autor"],
            jv.GetVisualDescendants().OfType<DataGrid>().First().Columns.Select(c => c.Header?.ToString()).Where(h => h is { Length: > 0 }).ToList());
        // export CSV (fără dialog în teste)
        jv.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) is string tip && tip.StartsWith("Exportă"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntil(() => ListViewBase<DocumentJournalView.Row>.LastExport is { } csv && File.Exists(csv));
        var csvText = File.ReadAllText(ListViewBase<DocumentJournalView.Row>.LastExport!);
        // coloana „Serie” e goală în perioadă, deci ascunsă automat și neexportată
        Assert.StartsWith("№;Data;Număr;Furnizor;Depozit;Total;Valută;Documentul;Stare;Comentariu;Autor", csvText);
        Assert.Contains("1;10.04.2026;000001;Furnizor test;Depozit central (test);360,00;MDL;Factură de achiziție;Contabilizat;Recepție de test;Administrator test", csvText);
        await Task.Delay(200);
        Snap(main, "35_jurnal_achizitii.png");
        main.OpenJournal(JournalDef.All.First(j => j.Key == "sales"));
        var sj = (DocumentJournalView)main.Host.Active!.View;
        await WaitUntil(() => sj.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<DocumentJournalView.Row> r && !r.Any());
        await sj.Frame!.CloseAsync();

        // copiere (F9): document nou, necontabilizat, în data de lucru, cu aceleași rânduri
        main.Host.Activate(jv.Frame!);
        await jv.ExecuteAsync(CE.Desktop.Mdi.Cmd.Copy);
        await WaitUntil(() => main.Host.Active?.View is StockDocView);
        var copy = (StockDocView)main.Host.Active!.View;
        await WaitUntil(() => copy.Title.Contains("(nou)") && copy.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Total: 360,00") == true));
        Assert.Contains(copy.GetVisualDescendants().OfType<TextBox>(), t => t.Text == "Recepție de test");
        Click(copy, "OK");
        await WaitUntil(() => main.Host.Windows.All(w => w.View is not StockDocView));
        await jv.ReloadAsync();
        await WaitUntil(() => jv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource is IEnumerable<DocumentJournalView.Row> r && r.Count() == 2);
        var copied = ((IEnumerable<DocumentJournalView.Row>)jv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).Last();
        Assert.Equal(("15.04.2026", "Contabilizat", "000002", 2), (copied.Date, copied.Status, copied.Number, copied.Ordinal));

        // jurnalul bancar și cel de casă: încasare / plată pe coloane separate, contul de bani, tipul operației
        main.OpenJournal(JournalDef.Bank);
        var bj = (DocumentJournalView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => bj.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<DocumentJournalView.Row> r && r.Count() == 1);
        var bRow = ((IEnumerable<DocumentJournalView.Row>)bj.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).Single();
        Assert.Equal(("Cont curent (test)", "900,00", "360,00", "Încasări și plăți"), (bRow.Account, bRow.Inflow, bRow.Outflow, bRow.Operation));
        Assert.Equal(["№", "Data", "Serie", "Număr", "Cont bancar", "Partener", "Încasare", "Plată", "Valută", "Tip operațiune", "Documentul", "Stare", "Comentariu", "Autor"],
            bj.GetVisualDescendants().OfType<DataGrid>().First().Columns.Select(c => c.Header?.ToString()).Where(h => h is { Length: > 0 }).ToList());
        await Task.Delay(200);
        Snap(main, "37_jurnal_banca.png");
        main.OpenJournal(JournalDef.Cash);
        var cj = (DocumentJournalView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => cj.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<DocumentJournalView.Row> r && r.Count() == 1);
        var cRow = ((IEnumerable<DocumentJournalView.Row>)cj.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).Single();
        Assert.Equal(("200,00", "", "Casier test"), (cRow.Inflow, cRow.Outflow, cRow.Partner));
        Assert.StartsWith("241.1", cRow.Account);
        await Task.Delay(200);
        Snap(main, "38_jurnal_casa.png");

        // mai multe ferestre deschise simultan (jurnale, nomenclator, document), fiecare cu butonul ei în bara de jos
        foreach (var w in main.Host.Windows.Where(w => w.IsMaximized).ToList()) w.ToggleMaximize();
        main.OpenJournal(JournalDef.Sales);
        main.Host.Open(new CatalogListView(main.Workspace, "item"));
        await jv.ExecuteAsync(CE.Desktop.Mdi.Cmd.Edit);
        await WaitUntil(() => main.Host.Active?.View is StockDocView sdv && sdv.Title.Contains(" nr. 0000"));
        main.Host.Cascade();
        await Task.Delay(400);
        Assert.True(main.Host.Windows.Count >= 6);
        Snap(main, "39_ferestre_multiple.png");

        // raportul de clasificare: suma jurnalelor = jurnalul general, fiecare document o singură dată
        var cls = new JournalClassificationView(main.Workspace);
        main.Host.Open(cls);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => cls.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<JournalClassificationView.Row> r && r.Any());
        var clsRows = ((IEnumerable<JournalClassificationView.Row>)cls.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
        Assert.Equal("4", clsRows.Single(r => r.Journal == "Jurnalul general").Count);   // 2 facturi de achiziție, extrasul, dispoziția
        Assert.Equal("2", clsRows.Single(r => r.Journal == "Achiziții" && r.IsTotal).Count);
        Assert.Contains(cls.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("o singură dată ✓") == true);
        await Task.Delay(200);
        Snap(main, "40_clasificarea_documentelor.png");
        await cls.Frame!.CloseAsync();

        // meniul „Jurnale” deschis (pentru captură)
        var journals = menu.Items.OfType<MenuItem>().First(m => ((string)m.Header!).Replace("_", "") == "Jurnale");
        journals.Open();
        await Task.Delay(300);
        Snap(main, "36_meniu_jurnale.png");
        journals.Close();

        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
        await services.DisposeAsync();
    }

    [AvaloniaFact]
    public async Task Tax_declarations_calendar_and_invoice_vat_by_rate()
    {
        CE.Desktop.Ui.Print.SuppressOpen = true;
        PrintPreviewView.SuppressPicker = true;
        var services = await NewServicesAsync();
        await services.Users.CreateInitialAdministratorAsync("admin", "Administrator test", "parola123");
        services.Session.SignIn((await services.Users.AuthenticateAsync("admin", "parola123"))!);
        var co = await services.Companies.SaveAsync(new Company { Name = "Firmă Test SRL", FiscalCode = "1000000000001", IsVatPayer = true, VatCode = "1234567", Cuatm = "0100" });
        services.Session.SelectCompany(co.Id, co.Name);
        services.Session.SetWorkingDate(new DateOnly(2026, 6, 10));
        var acc = (await services.Chart.ListAsync(co.Id)).ToDictionary(a => a.Code);
        var item = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "item", Name = "Marfa test" } };
        item["item_kind"] = "goods"; item["unit"] = "buc"; item["vat_rate"] = 20m;
        item = await services.Catalogs.SaveAsync(co.Id, "item", item);
        var supp = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "counterparty", Name = "Furnizor test" } };
        supp["fiscal_code"] = "1000000000002";
        supp = await services.Catalogs.SaveAsync(co.Id, "counterparty", supp);
        var wh = await services.Analytics.SaveAsync(co.Id, new CE.Platform.Accounting.AnalyticItem { KindCode = "accountable", Name = "Depozit test" });
        var receipt = new CE.Platform.Documents.StockDocument
        {
            Header = new() { CompanyId = co.Id, DocType = "goods_receipt", DocDate = new DateOnly(2026, 5, 6) }, CounterpartyId = supp.Base.Id, WarehouseId = wh.Id,
            SettlementAccountId = acc["521.1"].Id, VatAccountId = acc["534.4"].Id, PartnerDocNo = "EAA 000100", PartnerDocDate = new DateOnly(2026, 5, 5),
            Lines =
            [
                new CE.Platform.Documents.StockLine { ItemId = item.Base.Id, AccountId = acc["217.1"].Id, Quantity = 10, Price = 100, VatRate = 20 },
                new CE.Platform.Documents.StockLine { ItemId = item.Base.Id, AccountId = acc["217.1"].Id, Quantity = 5, Price = 50, VatRate = 8 },
            ],
        };

        var main = new MainWindow(services) { Width = 1280, Height = 800 };
        main.Show();
        await WaitUntil(() => main.Workspace.SubcontoKinds.Count > 0);

        // factura cu două cote: defalcarea TVA pe cote sub tabel
        var rv = new StockDocView(main.Workspace, receipt);
        main.Host.Open(rv);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => rv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Bază TVA 8%: 250,00  TVA 8%: 20,00") == true));
        Assert.Contains(rv.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Bază TVA 20%: 1 000,00  TVA 20%: 200,00") == true);
        await WaitUntil(() => rv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Cod fiscal: 1000000000002") == true));
        await WaitUntil(() => rv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Organizația: Firmă Test SRL, c/f 1000000000001") == true));
        Assert.True(HasButton(rv, "Creează nou ▾"));
        await Task.Delay(200);
        Snap(main, "41_factura_tva_pe_cote.png");
        Click(rv, "OK");
        await WaitUntil(() => main.Host.Windows.Count == 0);

        // declarația TVA12 pentru mai 2026, deschisă din listă
        var d = await services.Tax.GenerateAsync(co.Id, "TVA12", new DateOnly(2026, 5, 1));
        Assert.Equal((1250m, 220m), (d["14"], d["15"]));
        main.Host.Open(new TaxDeclarationListView(main.Workspace));
        await TaxDeclarationView.OpenAsync(main.Workspace, d.Id);
        var tv = (TaxDeclarationView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => tv.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<TaxDeclarationView.BoxRow> r && r.Count() == 25);
        var rows = ((IEnumerable<TaxDeclarationView.BoxRow>)tv.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
        Assert.Equal(("220,00", "manual"), (rows.Single(r => r.Code == "15").Value, rows.Single(r => r.Code == "24").Kind));
        Assert.Contains(tv.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Organizația: Firmă Test SRL, cod fiscal 1000000000001") == true);
        await Task.Delay(200);
        Snap(main, "42_declaratia_tva12.png");
        Click(tv, "Export CSV");
        await WaitUntil(() => TaxDeclarationView.LastExport is { } f && File.Exists(f));
        Assert.Contains("15;\"Suma TVA aferentă procurărilor", File.ReadAllText(TaxDeclarationView.LastExport!));

        // IRM19: înscrierea de angajare din fișa angajatului, fila înscrierilor col.1–12
        var emp = new CE.Platform.Catalogs.CatalogItem { Base = new CE.Platform.Accounting.AnalyticItem { KindCode = "employee", Name = "Ion Angajat" } };
        emp["idnp"] = "2000000000011"; emp["hire_date"] = new DateOnly(2026, 6, 1); emp["employment_code"] = "01";
        await services.Catalogs.SaveAsync(co.Id, "employee", emp);
        var irm = await services.Tax.GenerateAsync(co.Id, "IRM19", new DateOnly(2026, 6, 1), periodEnd: new DateOnly(2026, 6, 5));
        await TaxDeclarationView.OpenAsync(main.Workspace, irm.Id);
        var iv = (TaxDeclarationView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => iv.GetVisualDescendants().OfType<TabControl>().FirstOrDefault()?.ItemsSource is IEnumerable<TabItem> ti
                              && ti.Any(t => t.Header as string == "Înscrierile IRM19 (1)"));
        await WaitUntil(() => HasButton(iv, "Adaugă înscriere"));
        await WaitUntil(() => iv.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Evenimentele din 01.06–05.06.2026   Termen: 15.06.2026") == true));
        await Task.Delay(200);
        Snap(main, "44_informatia_irm19.png");

        // IALS21: nota anuală din salariul contabilizat (luna mai), înscrierile col.1–16
        await services.Payroll.EnsureDefaultsAsync(co.Id);
        var emp2 = (await services.Catalogs.ListAsync(co.Id, "employee", false)).Single();
        emp2["base_salary"] = 9000m;
        await services.Catalogs.SaveAsync(co.Id, "employee", emp2);
        var may = new DateOnly(2026, 6, 1);
        await services.Payroll.SaveAsync(new CE.Platform.Documents.PayrollDocument
        {
            Header = new() { CompanyId = co.Id, DocType = "payroll", DocDate = new DateOnly(2026, 6, 30) }, Month = may,
            Lines = (await services.Payroll.FillAsync(co.Id, may)).ToList(),
        }, post: true);
        var ials = await services.Tax.GenerateAsync(co.Id, "IALS21", new DateOnly(2026, 1, 1));
        await TaxDeclarationView.OpenAsync(main.Workspace, ials.Id);
        var av = (TaxDeclarationView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => av.GetVisualDescendants().OfType<TabControl>().FirstOrDefault()?.ItemsSource is IEnumerable<TabItem> ti
                              && ti.Any(t => t.Header as string == "IALS21 — înscrieri (1)"));
        var tc = av.GetVisualDescendants().OfType<TabControl>().First();
        tc.SelectedIndex = 1;
        await WaitUntil(() => av.GetVisualDescendants().OfType<DataGrid>().Any(g => g.Columns.Any(c => c.Header as string == Ials21.Tax) && g.IsVisible));
        await Task.Delay(200);
        Snap(main, "45_nota_ials21.png");

        // IU17: impozitul unic (7% din vânzări / 30% × salariați × salariul mediu), cu anexa ponderii activității în parc
        var iu = await services.Tax.GenerateAsync(co.Id, "IU17", new DateOnly(2026, 5, 1));
        iu = await services.Tax.SaveManualAsync(co.Id, iu.Id, new Dictionary<string, decimal> { ["020.4"] = 15000 }, null);
        await TaxDeclarationView.OpenAsync(main.Workspace, iu.Id);
        var uv = (TaxDeclarationView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => uv.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<TaxDeclarationView.BoxRow> r
                              && r.Any(x => x.Code == "030.6"));
        await Task.Delay(200);
        Snap(main, "46_declaratia_iu17.png");

        // ISAPTI17: nota anuală a rezidentului parcului IT (col.1–5), din calculele de salariu contabilizate
        var isa = await services.Tax.GenerateAsync(co.Id, "ISAPTI17", new DateOnly(2026, 1, 1));
        await TaxDeclarationView.OpenAsync(main.Workspace, isa.Id);
        var sv = (TaxDeclarationView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => sv.GetVisualDescendants().OfType<TabControl>().FirstOrDefault()?.ItemsSource is IEnumerable<TabItem> ti
                              && ti.Any(t => (t.Header as string)?.StartsWith("ISAPTI17 — înscrieri") == true));
        sv.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 1;
        await WaitUntil(() => sv.GetVisualDescendants().OfType<DataGrid>().Any(g => g.Columns.Any(c => c.Header as string == Isapti17.Months) && g.IsVisible));
        await Task.Delay(200);
        Snap(main, "47_nota_isapti17.png");

        // VEN12: anexele cu rânduri fixe ca file separate (1D, 1.1D, 2D, 2.1D, 7D); 2.1D limitează reprezentanța la 0,75% din venitul brut
        var ven = await services.Tax.GenerateAsync(co.Id, "VEN12", new DateOnly(2026, 1, 1));
        ven = await services.Tax.SaveManualAsync(co.Id, ven.Id, new Dictionary<string, decimal> { ["110"] = 12, ["2.1D.03045.4"] = 500, ["2D.03019.2"] = 100 }, null);
        await TaxDeclarationView.OpenAsync(main.Workspace, ven.Id);
        var vv = (TaxDeclarationView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => vv.GetVisualDescendants().OfType<TabControl>().FirstOrDefault()?.ItemsSource is IEnumerable<TabItem> ti
                              && ti.Select(t => t.Header as string).SequenceEqual(["Formularul", "Anexa 1D", "Anexa 1.1D", "Anexa 2D", "Anexa 2.1D",
                                  "Anexa 4D (0)", "Anexa 6D (0)", "Anexa 7D", "Anexa 8D", "Anexa 10D (0)"]));
        vv.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 4;
        await WaitUntil(() => vv.GetVisualDescendants().OfType<DataGrid>().Any(g => g.IsVisible && g.ItemsSource is IEnumerable<TaxDeclarationView.BoxRow> r
                                                                                && r.Any(x => x.Code == "2.1D.03046.4")));
        await Task.Delay(200);
        Snap(main, "48_ven12_anexa_2_1d.png");

        // VEN12 anexa 4D: rânduri introduse de contabil; totalul col.3 → rândul 0902, col.4 (× 12%) → rândul 140
        // exemplul din modul de completare (10 000 lei); firma de test are venit impozabil mai mic → eroarea blocantă „0902 > 0901” apare în captură
        var exempt = 10000m;
        ven = await services.Tax.SaveAnnexRowsAsync(co.Id, ven.Id, RowAnnexes.Ven12_4D,
            [new() { [RowAnnexes.C4Code] = "4c", [RowAnnexes.C4Law] = "Codul fiscal nr.1163-XIII din 24.04.1997 (art.51³)",
                     [RowAnnexes.C4Income] = exempt.ToString(System.Globalization.CultureInfo.InvariantCulture) }], null);
        Assert.Equal(exempt, ven["0902"]);
        ven = await services.Tax.GenerateAsync(co.Id, "VEN12", new DateOnly(2026, 1, 1));   // versiune nouă (fila precedentă rămâne deschisă); rândurile se preiau
        Assert.Equal((exempt, 1200m), (ven["0902"], ven["140"]));
        Assert.Contains(ven.Issues, i => i.Blocking && i.Text.Contains("0901"));
        Assert.DoesNotContain(ven.Issues, i => i.Text.Contains("Anexa 6D"));          // 6D goală — fără verificări
        await TaxDeclarationView.OpenAsync(main.Workspace, ven.Id);
        var v4 = (TaxDeclarationView)main.Host.Active!.View;
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => v4.GetVisualDescendants().OfType<TabControl>().FirstOrDefault()?.ItemsSource is IEnumerable<TabItem> ti
                              && ti.Any(t => t.Header as string == "Anexa 4D (1)"));
        v4.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 5;
        await WaitUntil(() => v4.GetVisualDescendants().OfType<DataGrid>().Any(g => g.IsVisible && g.Columns.Any(c => c.Header as string == RowAnnexes.C4Benefit)));
        await Task.Delay(200);
        Snap(main, "49_ven12_anexa_4d.png");

        // calendarul fiscal: TVA12 lunar (plătitor de TVA), VEN12 anual
        var cal = new TaxCalendarView(main.Workspace);
        main.Host.Open(cal);
        main.Host.Active!.ToggleMaximize();
        await WaitUntil(() => cal.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault()?.ItemsSource is IEnumerable<TaxCalendarView.Row> r && r.Any());
        var calRows = ((IEnumerable<TaxCalendarView.Row>)cal.GetVisualDescendants().OfType<DataGrid>().First().ItemsSource!).ToList();
        Assert.Equal(12, calRows.Count(r => r.Form == "TVA12"));
        Assert.Contains(calRows, r => r.Form == "TVA12" && r.Period == "05/2026" && r.State.Contains("Generată"));
        await Task.Delay(200);
        Snap(main, "43_calendar_fiscal.png");

        Assert.True(await main.Host.CloseAllAsync());
        main.Close();
        await services.DisposeAsync();
    }
}
