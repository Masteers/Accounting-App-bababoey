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

    /// <summary>Comenzile meniului „Acțiuni” și ale barei de instrumente pe care fereastra le acceptă (vezi <see cref="Cmd"/>).</summary>
    public virtual bool Supports(string command) => false;
    public virtual Task ExecuteAsync(string command) => Task.CompletedTask;

    protected Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;
}

/// <summary>Comenzile standard aplicate ferestrei active (meniul „Acțiuni”, bara de instrumente, meniul contextual).</summary>
public static class Cmd
{
    public const string Add = "add", Copy = "copy", Edit = "edit", Delete = "delete", Refresh = "refresh", Find = "find", Print = "print",
        Save = "save", Post = "post";
}
