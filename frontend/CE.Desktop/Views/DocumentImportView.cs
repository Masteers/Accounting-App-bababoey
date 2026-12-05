using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Desktop.Mdi;
using CE.Desktop.Ui;
using CE.Platform.PdfImport;

namespace CE.Desktop.Views;

/// <summary>
/// Документы → Импорт документов: utilizatorul alege întâi categoria (Банк / Поступления / Реализации), apoi fișierele.
/// Fiecare categorie deschide fereastra de import a ei, care acceptă doar tipurile de document ale categoriei
/// și creează documentele în jurnalul corespunzător (extrase bancare, achiziții, vânzări).
/// </summary>
public sealed class DocumentImportView : MdiView
{
    private readonly Workspace _ws;

    public DocumentImportView(Workspace ws)
    {
        _ws = ws;
        Title = "Импорт документов";
        var panel = new StackPanel { Margin = new Thickness(14), Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = $"Organizația: {ws.Services.Session.CompanyName}\nAlegeți ce tip de documente importați. După alegere, apăsați „Выбрать файл” și selectați unul sau mai multe PDF-uri de oriunde din calculator.",
            TextWrapping = TextWrapping.Wrap,
        });
        foreach (var (cat, details) in new[]
        {
            (PdfImportCategories.Bank, "Extrase bancare, ordine de plată, confirmări de încasare / plată.\nFiecare tranzacție devine un rând „Поступление на расчетный счет” / „Списание с расчетного счета” în extrasul bancar al zilei."),
            (PdfImportCategories.Purchase, "Facturi primite de la furnizori (mărfuri, materiale, servicii).\nSe creează „Поступление товаров и услуг” în jurnalul Achiziții."),
            (PdfImportCategories.Sales, "Facturi emise de firmă către clienți.\nSe creează „Реализация товаров и услуг” în jurnalul Vânzări."),
        })
        {
            var b = new Button
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6),
                Content = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = PdfImportCategories.NameOf(cat), FontWeight = FontWeight.Bold },
                        new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray },
                    },
                },
            };
            var c = cat;
            b.Click += (_, _) => Open(c);
            panel.Children.Add(b);
        }
        panel.Children.Add(new TextBlock
        {
            Text = "Documentele se creează necontabilizate, după confirmarea datelor; contabilizarea se face separat („Провести”). " +
                   "PDF-ul original se păstrează și se deschide din documentul creat. Prelucrarea este locală, fără servicii externe.",
            TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray,
        });
        Content = new ScrollViewer { Content = panel };
    }

    public override Size DefaultSize => new(620, 430);

    private void Open(string category) =>
        _ws.Host.Open(new PdfImportView(_ws, category: category), $"pdf-import:{category}:{_ws.Services.Session.CompanyId}");

    /// <summary>Folosit și de meniul principal pentru deschiderea directă a unei categorii.</summary>
    public static void OpenCategory(Workspace ws, string category) =>
        ws.Host.Open(new PdfImportView(ws, category: category), $"pdf-import:{category}:{ws.Services.Session.CompanyId}");
}
