using NextCommander.Core.Config;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;
using NextCommander.Platform;

namespace NextCommander.App.Services;

/// <summary>What the tool windows (Lister, editor, find files) need from the main window.</summary>
public sealed record ToolContext(
    ProviderRegistry Registry,
    AppSettings Settings,
    IPlatformService Platform,
    IDialogService Dialogs,
    Func<VfsEntry, Task> Edit)
{
    /// <summary>A file operation a tool window ran itself is over (the main window keeps it for Ctrl+Z).</summary>
    public Action<Core.Operations.FileJob>? JobDone { get; init; }

    /// <summary>Runs a command of the main window ("nc_Config compare" from the compare window).</summary>
    public Func<string, Task>? RunCommand { get; init; }

    /// <summary>The AI features (null: none, as in tests that do not set it).</summary>
    public AiService? Ai { get; init; }
}

/// <summary>F3: files of the panel (for N/P) and the one to show.</summary>
public sealed record ListerRequest(IReadOnlyList<VfsEntry> Files, int Index, ToolContext Context)
{
    /// <summary>Text to find when a file is shown (opened from a content search): the first match is shown.</summary>
    public ListerFind? Find { get; init; }
}

/// <summary>A text the Lister looks for, with the options of the search it came from.</summary>
public sealed record ListerFind(string Text, bool CaseSensitive, bool WholeWords, bool Regex);

/// <summary>Alt+F7 window: where to start, an optional preset, and how results go back to the main window.</summary>
public sealed record FindFilesRequest(
    ToolContext Context,
    string SearchIn,
    SearchOptions? Preset,
    bool AutoStart,
    Func<string, IReadOnlyList<VfsEntry>, Task> FeedToPanel,
    Func<VfsEntry, Task> GoToFile)
{
    /// <summary>Opened from the copy dialog (+ F8): a button hands the results over to be copied, and the window closes.</summary>
    public Func<IReadOnlyList<VfsEntry>, Task>? UseResults { get; init; }

    /// <summary>The text of that button ("Copy the results").</summary>
    public string UseResultsText { get; init; } = "Copy the results";

    /// <summary>Puts the results into a selection pool (chosen there); null: no such button.</summary>
    public Func<IReadOnlyList<VfsEntry>, Task>? AddToPool { get; init; }
}

/// <summary>Duplicate files window: the folders to start with and how results go back to the main window.</summary>
public sealed record DuplicatesRequest(
    ToolContext Context,
    IReadOnlyList<string> Folders,
    Func<string, IReadOnlyList<VfsEntry>, Task> FeedToPanel,
    Func<VfsEntry, Task> GoToFile)
{
    /// <summary>Puts the files into a selection pool (chosen there); null: no such button.</summary>
    public Func<IReadOnlyList<VfsEntry>, Task>? AddToPool { get; init; }

    /// <summary>The minimum size to start with ("500M"); null: none.</summary>
    public string? MinSize { get; init; }

    /// <summary>The search starts as soon as the view is shown (the disk cleanup's Look for copies).</summary>
    public bool StartAtOnce { get; init; }

    /// <summary>The settings folder: the similar-pictures search keeps its picture hashes there (null: none kept).</summary>
    public string? CacheFolder { get; init; }
}

/// <summary>Folder sizes window: the folder to scan and how a file is shown in the panel.</summary>
public sealed record DiskUsageRequest(ToolContext Context, VfsPath Start, Func<VfsEntry, Task> GoToFile)
{
    /// <summary>Chooses another folder to scan (the folder tree, servers too); null: no choice offered.</summary>
    public Func<Avalonia.Controls.Window, VfsPath, Task<VfsPath?>>? PickFolder { get; init; }
}
