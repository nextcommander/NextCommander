namespace NextCommander.Core.Vfs;

/// <summary>
/// A trash that tells where it put an item (macOS' ~/.Trash keeps no original place the program can read, so an item
/// is brought back from the path it got; the gallery's Ctrl+Z, user's request 20 December 2026).
/// </summary>
public interface ITrashPlacement
{
    /// <summary>Moves a local file or folder to the trash; the path it has there (null: not known).</summary>
    Task<string?> MoveToTrashReturningPathAsync(string nativePath, CancellationToken cancellationToken);
}
