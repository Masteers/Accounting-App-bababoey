using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using CE.Desktop.Ui;
using CE.Platform.Accounting;

namespace CE.Desktop.Views;

/// <summary>Cont + până la 3 subconto care se schimbă după cont (o parte a unei înregistrări, contul corespondent al unui document).</summary>
public sealed class AccountSubcontoPicker
{
        private readonly Workspace _ws;
        private readonly Func<bool> _isFilling;
        private readonly Action _changed;
        private readonly Func<Window?> _owner;
        private ComboBox _account = new();
        private readonly TextBlock[] _labels = [new(), new(), new()];
        private readonly ComboBox[] _values = [new() { Width = 260 }, new() { Width = 260 }, new() { Width = 260 }];
        private readonly Button[] _add = [new(), new(), new()];
        private readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        public Border Panel { get; }

        public AccountSubcontoPicker(Workspace ws, string title, Func<bool> isFilling, Action changed, Func<Window?> owner)
        {
            _ws = ws; _isFilling = isFilling; _changed = changed; _owner = owner;
            _grid.RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto");
            var accLabel = new TextBlock { Text = title + ":", FontWeight = Avalonia.Media.FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
            _grid.Children.Add(accLabel);
            Grid.SetColumn(_account, 1);
            _grid.Children.Add(_account);
            for (var i = 0; i < 3; i++)
            {
                var pos = i;
                _labels[i].VerticalAlignment = VerticalAlignment.Center;
                _labels[i].Margin = new Thickness(0, 2, 8, 2);
                _add[i].Content = "+"; _add[i].MinWidth = 0; _add[i].Padding = new Thickness(6, 0); _add[i].Margin = new Thickness(4, 0);
                ToolTip.SetTip(_add[i], "Obiect analitic nou");
                _add[i].Click += async (_, _) => await AddValueAsync(pos);
                _values[i].SelectionChanged += (_, _) => _changed();
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2), Children = { _values[i], _add[i] } };
                Grid.SetRow(_labels[i], i + 1); Grid.SetRow(row, i + 1); Grid.SetColumn(row, 1);
                _grid.Children.Add(_labels[i]); _grid.Children.Add(row);
            }
            Panel = new Border { Padding = new Thickness(4), Child = _grid };
        }

        public Account? Account => _account.SelectedAccount();
        public Guid?[] Values => _values.Select(cb => (cb.SelectedItem as AnalyticChoice)?.Item?.Id).ToArray();

        public void SetAccounts(IReadOnlyList<Account> accounts, double width = 360)
        {
            var box = Pickers.AccountBox(accounts, true, width);
                box.SelectionChanged += async (_, _) => { if (_isFilling()) return; await LoadKindsAsync(); _changed(); };
            _grid.Children.Remove(_account);
            _account = box;
            Grid.SetColumn(_account, 1);
            _grid.Children.Add(_account);
        }

        public void FocusAccount() => _account.Focus();

        public async Task FillAsync(Guid? accountId, Guid?[] values)
        {
            _account.SelectAccount(accountId);
            await LoadKindsAsync();
            for (var i = 0; i < 3; i++)
                if (_values[i].ItemsSource is IEnumerable<AnalyticChoice> items)
                    _values[i].SelectedItem = items.FirstOrDefault(c => c.Item?.Id == values[i]) ?? items.First();
        }

        private async Task LoadKindsAsync()
        {
            var kinds = Account?.Subconto ?? new string?[3];
            for (var i = 0; i < 3; i++)
            {
                var visible = kinds[i] is not null;
                _labels[i].IsVisible = _values[i].IsVisible = _add[i].IsVisible = visible;
                if (!visible) { _values[i].ItemsSource = null; continue; }
                _labels[i].Text = _ws.KindName(kinds[i]) + ":";
                var prev = (_values[i].SelectedItem as AnalyticChoice)?.Item?.Id;
                var items = new List<AnalyticChoice> { new(null) };
                items.AddRange((await _ws.AnalyticsAsync(kinds[i]!)).Select(x => new AnalyticChoice(x)));
                _values[i].ItemsSource = items;
                _values[i].SelectedItem = items.FirstOrDefault(c => c.Item?.Id == prev) ?? items[0];
            }
        }

        private async Task AddValueAsync(int pos)
        {
            if (Account?.Subconto[pos] is not { } kind) return;
            var name = await Dialogs.PromptAsync(_owner(), "Obiect analitic nou", $"Denumire ({_ws.KindName(kind)}):");
            if (name is null) return;
            try
            {
                var item = await _ws.Services.Analytics.SaveAsync(_ws.Services.Session.RequireCompany(), new AnalyticItem { KindCode = kind, Name = name });
                _ws.NotifyAnalyticsChanged(kind);
                await LoadKindsAsync();
                _values[pos].SelectedItem = _values[pos].ItemsSource!.Cast<AnalyticChoice>().First(c => c.Item?.Id == item.Id);
            }
            catch (Exception ex) { await Dialogs.ShowExceptionAsync(_owner(), ex); }
        }
    }
