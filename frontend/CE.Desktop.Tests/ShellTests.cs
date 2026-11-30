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
        var container = await Container.Value;
        var name = "ui_" + Guid.NewGuid().ToString("N");
        await using (var c = new NpgsqlConnection(container.GetConnectionString()))
        {
            await c.OpenAsync();
            await new NpgsqlCommand($"create database {name}", c).ExecuteNonQueryAsync();
        }
        var cs = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) { Database = name }.ConnectionString;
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

    private static void Click(Control root, string text) =>
        root.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text)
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
        await WaitUntil(() => CE.Desktop.Ui.Print.LastFile is { } f && File.ReadAllText(f).Contains("FACTURĂ"));
        var html = File.ReadAllText(CE.Desktop.Ui.Print.LastFile!);
        Assert.Contains("Șapte sute douăzeci de lei 00 bani", html);
        Assert.Contains("Marfa test", html);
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
        await WaitUntil(() => inv.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "⇩ Completează din sold") && inv.Title.Contains("Inventarierea"));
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
        await WaitUntil(() => dv.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "⚙ Calculează") && dv.Title.Contains("amortizării"));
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
        await WaitUntil(() => dv.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "⚙ Completează") && dv.Title.Contains("salariului"));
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
}
