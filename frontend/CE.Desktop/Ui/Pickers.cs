using Avalonia.Controls;
using CE.Platform.Accounting;

namespace CE.Desktop.Ui;

/// <summary>Element de listă pentru alegerea contului; ToString permite căutarea prin tastare (cod).</summary>
public sealed class AccountChoice(Account? a)
{
    public Account? Account { get; } = a;
    public override string ToString() => Account is null ? "(toate)" : $"{Account.Code}  {Account.NameRo}";
}

public sealed class AnalyticChoice(AnalyticItem? x)
{
    public AnalyticItem? Item { get; } = x;
    public override string ToString() => Item is null ? "(nedefinit)" : $"{Item.Name}  ({Item.Code})";
}

public static class Pickers
{
    public static ComboBox AccountBox(IEnumerable<Account> accounts, bool allowEmpty, double width = 320)
    {
        var items = new List<AccountChoice>();
        if (allowEmpty) items.Add(new AccountChoice(null));
        items.AddRange(accounts.Select(a => new AccountChoice(a)));
        return new ComboBox { ItemsSource = items, Width = width, IsTextSearchEnabled = true, MaxDropDownHeight = 420, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
    }

    public static Account? SelectedAccount(this ComboBox box) => (box.SelectedItem as AccountChoice)?.Account;

    public static void SelectAccount(this ComboBox box, Guid? id) =>
        box.SelectedItem = box.ItemsSource?.Cast<AccountChoice>().FirstOrDefault(c => c.Account?.Id == id)
                           ?? box.ItemsSource?.Cast<AccountChoice>().FirstOrDefault(c => c.Account is null);

    public static CalendarDatePicker DateBox(DateOnly value) => new()
    {
        SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd.MM.yyyy", Width = 170,
        SelectedDate = value.ToDateTime(TimeOnly.MinValue),
    };

    public static DateOnly? Value(this CalendarDatePicker p) => p.SelectedDate is { } d ? DateOnly.FromDateTime(d) : null;
}
