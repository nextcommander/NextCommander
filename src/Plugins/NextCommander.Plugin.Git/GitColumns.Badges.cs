using System.Collections.Concurrent;
using System.Globalization;
using NextCommander.Core.Localization;
using NextCommander.Core.Plugins;
using NextCommander.Core.Vfs;

namespace NextCommander.Plugin.Git;

/// <summary>The branch line of "git status --branch": the branch (null when detached), its upstream and how far apart they are.</summary>
internal sealed record BranchInfo(string? Name, string? Upstream, int Ahead, int Behind, bool UpstreamGone);

/// <summary>
/// Git in the file panel (user's request, 20 December 2026): a badge on each changed file's icon and the branch as a chip
/// after the path, both from the status the columns read anyway (one "git status" per repository, cached).
/// </summary>
public sealed partial class GitColumns : IPluginFileBadges, IPluginFolderStatus
{
    /// <summary>The badges on the icons (the plugin's settings).</summary>
    internal static bool ShowBadges { get; set; } = true;

    /// <summary>The branch after the path (the plugin's settings).</summary>
    internal static bool ShowBranch { get; set; } = true;

    /// <summary>The settings changed: every folder is asked again.</summary>
    internal static event Action? SettingsChanged;

    internal static void RaiseSettingsChanged() => SettingsChanged?.Invoke();

    /// <summary>How long after the last change of a repository's files its badges are asked again.</summary>
    internal static TimeSpan ChangeDelay { get; set; } = TimeSpan.FromMilliseconds(800);

    public event Action<VfsPath?>? StateChanged;

    private readonly ConcurrentDictionary<string, Timer> _changeTimers = new(StringComparer.OrdinalIgnoreCase);

    private GitActions? _actions;

    private bool _stateWired;

    /// <summary>Hooks the events that make the panels ask again (once; the constructors stay as they were).</summary>
    private void WireState()
    {
        if (_stateWired)
        {
            return;
        }
        _stateWired = true;
        SettingsChanged += () => StateChanged?.Invoke(null);
        GitActions.RepositoryChanged += repository => StateChanged?.Invoke(VfsPath.Local(repository));
    }

    /// <summary>
    /// The watcher saw a change of the files: after <see cref="ChangeDelay"/> without another, the status is forgotten and
    /// the panels are told (a save in the editor, a git command in a terminal).
    /// </summary>
    private void ChangeSeen(string repository)
    {
        if (StateChanged is null)
        {
            return;
        }
        var timer = _changeTimers.GetOrAdd(repository, r => new Timer(state =>
        {
            _status.TryRemove(r, out _);
            _heads.TryRemove(r, out _);
            StateChanged?.Invoke(VfsPath.Local(r));
        }));
        timer.Change(ChangeDelay, Timeout.InfiniteTimeSpan);
    }

    /// <summary>The repository of a local folder, and the folder relative to it ("" at its root); null outside one or in .git.</summary>
    private (string Repository, string Relative)? Place(VfsPath folder)
    {
        if (CurrentTool is null || !folder.IsLocal || folder.Path is not { Length: > 0 } path || RepositoryOf(path) is not { } repository)
        {
            return null;
        }
        var relative = Path.GetRelativePath(repository, path).Replace('\\', '/');
        if (relative == ".")
        {
            relative = string.Empty;
        }
        if (relative == ".git" || relative.StartsWith(".git/", StringComparison.Ordinal) || relative.StartsWith("..", StringComparison.Ordinal))
        {
            return null;
        }
        return (repository, relative);
    }

    /// <summary>Watching a whole tree is one handle on Windows and macOS only; elsewhere the panels' own refreshes do.</summary>
    private void WatchForState(string repository)
    {
        WireState();
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Watch(repository);
        }
    }

    public async Task<IReadOnlyDictionary<string, FileBadge>?> BadgesForAsync(VfsPath folder, IReadOnlyList<VfsEntry> entries, CancellationToken cancellationToken)
    {
        WireState();
        if (!ShowBadges || Place(folder) is not var (repository, relative))
        {
            return null;
        }
        Status status;
        try
        {
            status = await StatusAsync(repository, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return null; // a bare or broken repository
        }
        WatchForState(repository);
        var prefix = relative.Length == 0 ? string.Empty : relative + "/";
        var badges = new Dictionary<string, FileBadge>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.Name is ".." or ".git" || BadgeOf(status, prefix + entry.Name, entry.IsDirectory) is not { } badge)
            {
                continue;
            }
            badges[entry.Name] = badge;
        }
        return badges;
    }

    /// <summary>The badge of a path of the repository (relative, with /), or null when it is as committed.</summary>
    internal static FileBadge? BadgeOf(Status status, string relative, bool directory)
    {
        if (directory && !Status.InOrUnder(status.Ignored, relative) && Status.InOrUnder(status.Untracked, relative))
        {
            return new FileBadge(FileBadgeKind.Untracked, Localizer.T("Untracked")); // a new folder: not "changes inside"
        }
        if (StateOf(status, relative, directory) is not { } state)
        {
            return null;
        }
        var kind = state switch
        {
            "Ignored" => FileBadgeKind.Ignored,
            "Untracked" => FileBadgeKind.Untracked,
            "Conflict" => FileBadgeKind.Conflict,
            "Added" or "Renamed" or "Copied" => FileBadgeKind.Added,
            "Changes inside" => FileBadgeKind.ChangesInside,
            _ => FileBadgeKind.Modified,
        };
        return new FileBadge(kind, Localizer.T(state));
    }

    public async Task<PluginFolderStatus?> StatusForAsync(VfsPath folder, IPluginDialogs dialogs, CancellationToken cancellationToken)
    {
        WireState();
        if (!ShowBranch || Place(folder) is not var (repository, _))
        {
            return null;
        }
        Status status;
        try
        {
            status = await StatusAsync(repository, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            return null;
        }
        WatchForState(repository);
        string? detachedAt = null;
        if (status.Branch is not { Name: not null })
        {
            try
            {
                var head = await HeadAsync(repository, cancellationToken).ConfigureAwait(false);
                detachedAt = head.Length > 7 ? head[..7] : head;
            }
            catch (IOException)
            {
                return null;
            }
        }
        var (text, tip) = Describe(status, detachedAt);
        _actions ??= new GitActions(() => CurrentTool);
        var actions = _actions;
        var action = new PluginAction("Git: Switch branch...", PluginActionIcon.Restart, ct => actions.SwitchAsync(repository, dialogs, ct));
        return new PluginFolderStatus(text, tip, action);
    }

    /// <summary>The chip's text ("main* ↑1 ↓2") and its tool tip.</summary>
    internal static (string Text, string Tip) Describe(Status status, string? detachedAt)
    {
        var branch = status.Branch;
        var name = branch?.Name ?? detachedAt ?? "HEAD";
        var dirty = status.IsDirty;
        var text = name + (dirty ? "*" : string.Empty);
        if (branch is { Ahead: > 0 })
        {
            text += " ↑" + branch.Ahead.ToString(CultureInfo.InvariantCulture);
        }
        if (branch is { Behind: > 0 })
        {
            text += " ↓" + branch.Behind.ToString(CultureInfo.InvariantCulture);
        }
        var lines = new List<string>
        {
            branch?.Name is { } own ? Localizer.T($"Branch: {own}") : Localizer.T($"No branch: at commit {name}"),
        };
        if (branch?.Upstream is { } upstream)
        {
            lines.Add(branch.UpstreamGone ? Localizer.T($"Upstream: {upstream} (gone)") : Localizer.T($"Upstream: {upstream}"));
            if (branch.Ahead > 0 || branch.Behind > 0)
            {
                lines.Add(Localizer.T($"Commits ahead: {branch.Ahead}, behind: {branch.Behind}"));
            }
        }
        if (dirty)
        {
            lines.Add(Localizer.T("Changes not committed yet"));
        }
        lines.Add(Localizer.T("Click to switch the branch."));
        return (text, string.Join('\n', lines));
    }

    /// <summary>"main...origin/main [ahead 1, behind 2]", "No commits yet on main", "HEAD (no branch)".</summary>
    internal static BranchInfo ParseBranch(string line)
    {
        foreach (var start in new[] { "No commits yet on ", "Initial commit on " })
        {
            if (line.StartsWith(start, StringComparison.Ordinal))
            {
                return new BranchInfo(line[start.Length..], null, 0, 0, false);
            }
        }
        if (line.StartsWith("HEAD (no branch)", StringComparison.Ordinal))
        {
            return new BranchInfo(null, null, 0, 0, false);
        }
        var bracket = line.IndexOf(" [", StringComparison.Ordinal);
        var head = bracket < 0 ? line : line[..bracket];
        var counts = bracket < 0 ? string.Empty : line[(bracket + 2)..].TrimEnd(']');
        var dots = head.IndexOf("...", StringComparison.Ordinal);
        var name = dots < 0 ? head : head[..dots];
        var upstream = dots < 0 ? null : head[(dots + 3)..];
        int ahead = 0, behind = 0;
        var gone = false;
        foreach (var part in counts.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var words = part.Split(' ');
            if (words is ["ahead", var a])
            {
                _ = int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out ahead);
            }
            else if (words is ["behind", var b])
            {
                _ = int.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out behind);
            }
            else if (part == "gone")
            {
                gone = true;
            }
        }
        return new BranchInfo(name, upstream, ahead, behind, gone);
    }
}
