using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace CE.Desktop.Mdi;

/// <summary>Zona client MDI: găzduiește ferestrele interioare, ordinea Z, aranjarea și lista ferestrelor.</summary>
public sealed class MdiHost : Canvas
{
    private readonly List<MdiChild> _children = [];
    private int _z;
    private int _cascade;

    public MdiHost()
    {
        Background = new SolidColorBrush(Color.Parse("#ABABAB"));
        ClipToBounds = true;
        SizeChanged += (_, _) => { foreach (var c in _children) c.FitToHost(); };
    }

    public IReadOnlyList<MdiChild> Windows => _children;
    public MdiChild? Active { get; private set; }
    public event EventHandler? Changed;

    internal void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Deschide o fereastră; dacă există deja una cu aceeași cheie, o activează (ca listele din 1C).</summary>
    public MdiChild Open(MdiView view, string? key = null)
    {
        if (key is not null && _children.FirstOrDefault(c => c.Key == key) is { } existing)
        {
            Activate(existing);
            return existing;
        }
        var child = new MdiChild(this, view, key);
        var offset = (_cascade++ % 8) * 24;
        Canvas.SetLeft(child, 12 + offset);
        Canvas.SetTop(child, 12 + offset);
        if (Bounds.Width > 0)
        {
            child.Width = Math.Min(child.Width, Math.Max(child.MinWidth, Bounds.Width - 24 - offset));
            child.Height = Math.Min(child.Height, Math.Max(child.MinHeight, Bounds.Height - 24 - offset));
        }
        _children.Add(child);
        Children.Add(child);
        Activate(child);
        Dispatcher.UIThread.Post(view.OnOpened, DispatcherPriority.Background);
        RaiseChanged();
        return child;
    }

    public bool TryActivate(string key)
    {
        if (_children.FirstOrDefault(c => c.Key == key) is not { } existing) return false;
        Activate(existing);
        return true;
    }

    public void Activate(MdiChild child, bool focus = true)
    {
        if (Active == child) return;
        Active?.SetActive(false);
        Active = child;
        child.ZIndex = ++_z;
        child.SetActive(true);
        if (focus)
            Dispatcher.UIThread.Post(() =>
            {
                if (child.View.IsKeyboardFocusWithin) return;
                var first = child.View.GetVisualDescendantsFocusable().FirstOrDefault();
                (first ?? (IInputElement)child.View).Focus();
            }, DispatcherPriority.Background);
        RaiseChanged();
    }

    internal void Remove(MdiChild child)
    {
        _children.Remove(child);
        Children.Remove(child);
        if (Active == child)
        {
            Active = null;
            var next = _children.OrderByDescending(c => c.ZIndex).FirstOrDefault();
            if (next is not null) Activate(next);
        }
        RaiseChanged();
    }

    public async Task<bool> CloseAllAsync()
    {
        foreach (var c in _children.ToList())
            if (!await c.CloseAsync()) return false;
        return true;
    }

    public void ActivateNext()
    {
        if (_children.Count < 2) return;
        var ordered = _children.OrderBy(c => c.ZIndex).ToList();
        Activate(ordered[0]);
    }

    public void Cascade()
    {
        var i = 0;
        foreach (var c in _children.OrderBy(c => c.ZIndex))
        {
            var o = i++ * 24;
            c.Place(o, o, Math.Max(c.MinWidth, Bounds.Width * 0.7), Math.Max(c.MinHeight, Bounds.Height * 0.7));
        }
    }

    public void TileHorizontally()
    {
        if (_children.Count == 0) return;
        var h = Bounds.Height / _children.Count;
        var i = 0;
        foreach (var c in _children) c.Place(0, h * i++, Bounds.Width, h);
    }

    public void TileVertically()
    {
        if (_children.Count == 0) return;
        var w = Bounds.Width / _children.Count;
        var i = 0;
        foreach (var c in _children) c.Place(w * i++, 0, w, Bounds.Height);
    }
}

internal static class FocusExtensions
{
    public static IEnumerable<IInputElement> GetVisualDescendantsFocusable(this Visual v) =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v)
            .OfType<InputElement>()
            .Where(e => e.Focusable && e.IsEffectivelyVisible && e.IsEffectivelyEnabled && e is not Button);
}
