namespace CE.Platform.Common;

public static class Ids
{
    /// <summary>UUID v7 — ordonabil în timp, bun pentru indexuri B-tree.</summary>
    public static Guid New() => Guid.CreateVersion7();
}
