using Avalonia.Controls;

namespace CE.Desktop.Mdi;

/// <summary>Conținutul unei ferestre interioare (listă, formular, raport).</summary>
public abstract class MdiView : UserControl
{
    private string _title = "";

    public string Title
    {
        get => _title;
        protected set { _title = value; TitleChanged?.Invoke(this, EventArgs.Empty); }
    }

    public event EventHandler? TitleChanged;
    public MdiChild? Frame { get; internal set; }
    public virtual Avalonia.Size DefaultSize => new(640, 420);

    /// <summary>Apelat înainte de închidere (ex. „Salvați modificările?”). False = rămâne deschisă.</summary>
    public virtual Task<bool> CanCloseAsync() => Task.FromResult(true);

    /// <summary>Apelat după ce fereastra a fost afișată prima dată.</summary>
    public virtual void OnOpened() { }

    public void Close() => _ = Frame?.CloseAsync();

    protected Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;
}
