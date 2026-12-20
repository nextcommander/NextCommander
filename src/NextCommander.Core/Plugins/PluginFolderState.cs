using NextCommander.Core.Vfs;

namespace NextCommander.Core.Plugins;

/// <summary>The kind of a small badge a plugin puts on an entry's icon (drawn at the icon's bottom left).</summary>
public enum FileBadgeKind
{
    /// <summary>Changed (orange).</summary>
    Modified,

    /// <summary>New and known (green).</summary>
    Added,

    /// <summary>New and not known (gray).</summary>
    Untracked,

    /// <summary>In conflict (red).</summary>
    Conflict,

    /// <summary>Left out (a faint ring).</summary>
    Ignored,

    /// <summary>A folder with changes inside (a small orange dot).</summary>
    ChangesInside,
}

/// <summary>A badge of an entry: its kind and the text of its tool tip (already translated by the plugin).</summary>
public readonly record struct FileBadge(FileBadgeKind Kind, string? Tip);

/// <summary>
/// Badges for the entries of a folder (e.g. Git's state of each file). The program asks in the background when a folder
/// is listed and again when <see cref="StateChanged"/> names the folder or a folder above it (null: every folder).
/// Implemented by a plugin's column provider or file system.
/// </summary>
public interface IPluginFileBadges
{
    /// <summary>Raised (on any thread) when the badges or the status of a folder may have changed; the path is the
    /// folder (a repository's root covers every folder in it) or null for all.</summary>
    event Action<VfsPath?>? StateChanged;

    /// <summary>The badges of <paramref name="entries"/> (listed in <paramref name="folder"/>) by name, entries without one
    /// left out; null when the folder is none of the plugin's.</summary>
    Task<IReadOnlyDictionary<string, FileBadge>?> BadgesForAsync(VfsPath folder, IReadOnlyList<VfsEntry> entries, CancellationToken cancellationToken);
}

/// <summary>
/// A short state of a folder shown as a chip after the path (e.g. Git's branch "main* ↑1"), with its tool tip and what a
/// click does (null: nothing).
/// </summary>
public sealed record PluginFolderStatus(string Text, string? Tip, PluginAction? Action);

/// <summary>
/// A plugin's state of the folder of a panel (Git: the branch, ahead / behind, uncommitted changes), asked in the background
/// when a folder is listed and again when <see cref="StateChanged"/> names it. Implemented by a plugin's column provider or file system.
/// </summary>
public interface IPluginFolderStatus
{
    /// <summary>Raised (on any thread) when the status of a folder may have changed (see <see cref="IPluginFileBadges.StateChanged"/>).</summary>
    event Action<VfsPath?>? StateChanged;

    /// <summary>The state of <paramref name="folder"/>, or null when it has none; <paramref name="dialogs"/> for the action.</summary>
    Task<PluginFolderStatus?> StatusForAsync(VfsPath folder, IPluginDialogs dialogs, CancellationToken cancellationToken);
}
