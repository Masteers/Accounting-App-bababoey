using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using CE.Platform.Common;

namespace CE.Desktop.Ui;

public enum DialogResult { Yes, No, Cancel, Ok }

/// <summary>Ferestre de mesaj modale (analog Предупреждение / Вопрос din 1C).</summary>
public static class Dialogs
{
    /// <summary>Pentru teste automate: dacă e setat, dialogul nu se afișează, iar rezultatul vine de aici (titlu, text).</summary>
    public static Func<string, string, DialogResult>? Interceptor { get; set; }

    public static Task InfoAsync(Window? owner, string text, string title = "Informație") =>
        ShowAsync(owner, title, text, "ℹ", [("OK", DialogResult.Ok, true)]);

    public static Task ErrorAsync(Window? owner, string text, string title = "Eroare") =>
        ShowAsync(owner, title, text, "⛔", [("OK", DialogResult.Ok, true)]);

    public static async Task<bool> ConfirmAsync(Window? owner, string text, string title = "Confirmare") =>
        await ShowAsync(owner, title, text, "?", [("Da", DialogResult.Yes, true), ("Nu", DialogResult.No, false)]) == DialogResult.Yes;

    public static Task<DialogResult> YesNoCancelAsync(Window? owner, string text, string title = "Întrebare") =>
        ShowAsync(owner, title, text, "?", [("Da", DialogResult.Yes, true), ("Nu", DialogResult.No, false), ("Anulare", DialogResult.Cancel, false)]);

    /// <summary>Cere un text (ex. denumirea unui obiect nou). Null la anulare.</summary>
    public static async Task<string?> PromptAsync(Window? owner, string title, string label, string? initial = null)
    {
        if (Interceptor is { } intercept) return intercept(title, label) == DialogResult.Cancel ? null : initial ?? "Test";
        string? result = null;
        var box = new TextBox { Text = initial, MinWidth = 320 };
        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Anulare", IsCancel = true };
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(14), Spacing = 8,
                Children = { new TextBlock { Text = label }, box, FormBuilder.Buttons(ok, cancel) },
            },
        };
        ok.Click += (_, _) => { result = box.Text; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => box.Focus();
        if (owner is not null) await w.ShowDialog(owner); else await ShowStandaloneAsync(w);
        return string.IsNullOrWhiteSpace(result) ? null : result.Trim();
    }

    /// <summary>Afișează excepțiile de business ca mesaje; cele neașteptate cu tipul lor.</summary>
    public static Task ShowExceptionAsync(Window? owner, Exception ex) => ex switch
    {
        DomainException d => ErrorAsync(owner, d.Message, ex is ValidationException ? "Date incorecte" : "Eroare"),
        Npgsql.NpgsqlException n => ErrorAsync(owner, "Eroare de bază de date:\n" + n.Message),
        _ => ErrorAsync(owner, $"{ex.GetType().Name}: {ex.Message}"),
    };

    private static async Task<DialogResult> ShowAsync(Window? owner, string title, string text, string icon,
        (string Text, DialogResult Result, bool IsDefault)[] buttons)
    {
        if (Interceptor is { } intercept) return intercept(title, text);
        var result = DialogResult.Cancel;
        var w = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            MinWidth = 320, MaxWidth = 560,
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6 };
        foreach (var (t, r, isDefault) in buttons)
        {
            var b = new Button { Content = t, IsDefault = isDefault, IsCancel = r == DialogResult.Cancel || (r == DialogResult.No && buttons.Length == 2) || buttons.Length == 1 };
            b.Click += (_, _) => { result = r; w.Close(); };
            panel.Children.Add(b);
        }
        w.Content = new DockPanel
        {
            Margin = new Thickness(14),
            Children =
            {
                new Border { [DockPanel.DockProperty] = Dock.Bottom, Margin = new Thickness(0, 14, 0, 0), Child = panel },
                new TextBlock { [DockPanel.DockProperty] = Dock.Left, Text = icon, FontSize = 26, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top },
                new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) { result = buttons.Any(b => b.Result == DialogResult.Cancel) ? DialogResult.Cancel : buttons[^1].Result; w.Close(); } };
        if (owner is not null) await w.ShowDialog(owner);
        else await ShowStandaloneAsync(w);
        return result;
    }

    /// <summary>Afișează o fereastră fără proprietar și așteaptă închiderea ei.</summary>
    public static Task ShowStandaloneAsync(Window w)
    {
        var tcs = new TaskCompletionSource();
        w.Closed += (_, _) => tcs.TrySetResult();
        w.Show();
        return tcs.Task;
    }
}
