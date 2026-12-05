using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace CE.Desktop.Mdi;

/// <summary>Fereastră interioară MDI: bară de titlu (mutare, dublu-clic = maximizare), închidere, redimensionare.</summary>
public sealed class MdiChild : Border
{
    private static readonly IBrush ActiveTitle = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#0A246A"), 0), new GradientStop(Color.Parse("#A6CAF0"), 1) },
    };
    private static readonly IBrush InactiveTitle = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#808080"), 0), new GradientStop(Color.Parse("#C0C0C0"), 1) },
    };

    private readonly MdiHost _host;
    private readonly Border _titleBar;
    private readonly TextBlock _titleText;
    private Point? _dragStart;
    private Rect _dragOrigin;
    private Rect? _restore;

    public MdiView View { get; }
    public MdiHost Host => _host;
    public string? Key { get; }
    public bool IsMaximized => _restore is not null;

    internal MdiChild(MdiHost host, MdiView view, string? key)
    {
        _host = host;
        View = view;
        Key = key;
        view.Frame = this;

        // margine 3D de fereastră clasică (lumină sus-stânga, umbră jos-dreapta)
        BorderBrush = new SolidColorBrush(Color.Parse("#404040"));
        BorderThickness = new Thickness(0, 0, 1, 1);
        Background = new SolidColorBrush(Color.Parse("#D4D0C8"));
        Width = view.DefaultSize.Width;
        Height = view.DefaultSize.Height;
        MinWidth = 220;
        MinHeight = 120;

        _titleText = new TextBlock
        {
            Text = view.Title, Foreground = Brushes.White, FontWeight = FontWeight.Bold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0), TextTrimming = TextTrimming.CharacterEllipsis,
        };
        view.TitleChanged += (_, _) => { _titleText.Text = view.Title; host.RaiseChanged(); };

        var maxButton = TitleButton("□", "Maximizare / restabilire");
        maxButton.Click += (_, _) => ToggleMaximize();
        var closeButton = TitleButton("✕", "Închide (Ctrl+F4)");
        closeButton.Click += async (_, _) => await CloseAsync();

        var titleGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        titleGrid.Children.Add(_titleText);
        Grid.SetColumn(maxButton, 1); titleGrid.Children.Add(maxButton);
        Grid.SetColumn(closeButton, 2); titleGrid.Children.Add(closeButton);

        _titleBar = new Border { Height = 18, Background = InactiveTitle, Child = titleGrid };
        _titleBar.PointerPressed += TitlePressed;
        _titleBar.PointerMoved += TitleMoved;
        _titleBar.PointerReleased += (_, e) => { _dragStart = null; e.Pointer.Capture(null); };

        var grip = new Border
        {
            Width = 14, Height = 14, Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            Child = new TextBlock { Text = "◢", FontSize = 9, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom },
        };
        Point? resizeStart = null; Size resizeOrigin = default;
        grip.PointerPressed += (_, e) =>
        {
            if (IsMaximized) return;
            resizeStart = e.GetPosition(_host); resizeOrigin = new Size(Bounds.Width, Bounds.Height);
            e.Pointer.Capture(grip); e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (resizeStart is not { } s) return;
            var p = e.GetPosition(_host);
            Width = Math.Max(MinWidth, resizeOrigin.Width + p.X - s.X);
            Height = Math.Max(MinHeight, resizeOrigin.Height + p.Y - s.Y);
        };
        grip.PointerReleased += (_, e) => { resizeStart = null; e.Pointer.Capture(null); };

        var body = new DockPanel();
        var bevel = new Border { BorderBrush = Brushes.White, BorderThickness = new Thickness(1, 1, 0, 0) };
        DockPanel.SetDock(_titleBar, Dock.Top);
        body.Children.Add(_titleBar);
        body.Children.Add(new Border { Padding = new Thickness(3), Child = view });

        var layers = new Panel();
        bevel.Child = new Border { BorderBrush = new SolidColorBrush(Color.Parse("#808080")), BorderThickness = new Thickness(0, 0, 1, 1), Padding = new Thickness(2), Child = body };
        layers.Children.Add(bevel);
        layers.Children.Add(grip);
        Child = layers;

        AddHandler(PointerPressedEvent, (_, _) => _host.Activate(this), RoutingStrategies.Tunnel);
        AddHandler(GotFocusEvent, (_, _) => _host.Activate(this, focus: false), RoutingStrategies.Bubble);
    }

    private static Button TitleButton(string text, string tip)
    {
        var b = new Button
        {
            Content = text, Width = 20, Height = 18, MinWidth = 0, Padding = new Thickness(0), Margin = new Thickness(1, 0),
            FontSize = 9, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Focusable = false,
        };
        ToolTip.SetTip(b, tip);
        return b;
    }

    internal void SetActive(bool active) => _titleBar.Background = active ? ActiveTitle : InactiveTitle;

    private void TitlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2) { ToggleMaximize(); return; }
        if (IsMaximized) return;
        _dragStart = e.GetPosition(_host);
        _dragOrigin = new Rect(Canvas.GetLeft(this), Canvas.GetTop(this), Bounds.Width, Bounds.Height);
        e.Pointer.Capture(_titleBar);
    }

    private void TitleMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStart is not { } s) return;
        var p = e.GetPosition(_host);
        Canvas.SetLeft(this, Math.Max(-Bounds.Width + 60, _dragOrigin.X + p.X - s.X));
        Canvas.SetTop(this, Math.Max(0, _dragOrigin.Y + p.Y - s.Y));
    }

    public void ToggleMaximize()
    {
        if (_restore is { } r)
        {
            _restore = null;
            Canvas.SetLeft(this, r.X); Canvas.SetTop(this, r.Y); Width = r.Width; Height = r.Height;
        }
        else
        {
            _restore = new Rect(Canvas.GetLeft(this), Canvas.GetTop(this), Bounds.Width, Bounds.Height);
            FitToHost();
        }
    }

    internal void FitToHost()
    {
        if (!IsMaximized) return;
        Canvas.SetLeft(this, 0); Canvas.SetTop(this, 0);
        Width = Math.Max(MinWidth, _host.Bounds.Width);
        Height = Math.Max(MinHeight, _host.Bounds.Height);
    }

    internal void Place(double x, double y, double w, double h)
    {
        _restore = null;
        Canvas.SetLeft(this, x); Canvas.SetTop(this, y); Width = w; Height = h;
    }

    public async Task<bool> CloseAsync()
    {
        if (!await View.CanCloseAsync()) return false;
        _host.Remove(this);
        return true;
    }
}
