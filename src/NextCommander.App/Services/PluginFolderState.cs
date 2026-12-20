using NextCommander.Core.Plugins;
using NextCommander.Core.Vfs;
using Serilog;

namespace NextCommander.App.Services;

/// <summary>
/// The loaded plugins' badges and folder states (<see cref="IPluginFileBadges"/>, <see cref="IPluginFolderStatus"/>) for
/// the panels: asked in the background, the first plugin with an answer wins; <see cref="Changed"/> tells when a plugin
/// says a folder's state changed. <see cref="Attach"/> after the plugins are loaded.
/// </summary>
public sealed class PluginFolderState(Func<IEnumerable<LoadedPlugin>> plugins, Func<IPluginDialogs> dialogs)
{
    private readonly HashSet<object> _attached = new(ReferenceEqualityComparer.Instance);

    /// <summary>A plugin's folder (null: every folder) may show other badges or another state now; raised on any thread.</summary>
    public event Action<VfsPath?>? Changed;

    private IEnumerable<object> Instances =>
        plugins().SelectMany(p => p.Columns.Cast<object>().Concat(p.FileSystems)).Distinct(ReferenceEqualityComparer.Instance);

    /// <summary>The sources there are now (tests add their own through <see cref="Extra"/>).</summary>
    private IEnumerable<object> Sources => Instances.Concat(Extra);

    /// <summary>Sources besides the plugins' (tests).</summary>
    public List<object> Extra { get; } = [];

    /// <summary>Whether a plugin gives badges or a folder state at all (nothing is asked otherwise).</summary>
    public bool Any => Sources.Any(s => s is IPluginFileBadges or IPluginFolderStatus);

    /// <summary>Listens to the sources not listened to yet; true when there was a new one.</summary>
    public bool Attach()
    {
        var added = false;
        foreach (var source in Sources)
        {
            if (!_attached.Add(source))
            {
                continue;
            }
            switch (source)
            {
                case IPluginFileBadges badges:
                    badges.StateChanged += OnChanged;
                    added = true;
                    break;
                case IPluginFolderStatus status:
                    status.StateChanged += OnChanged;
                    added = true;
                    break;
            }
        }
        return added;
    }

    private void OnChanged(VfsPath? folder) => Changed?.Invoke(folder);

    /// <summary>The badges of a folder's entries by name; empty when no plugin has any.</summary>
    public async Task<IReadOnlyDictionary<string, FileBadge>> BadgesAsync(VfsPath folder, IReadOnlyList<VfsEntry> entries, CancellationToken cancellationToken)
    {
        foreach (var source in Sources.OfType<IPluginFileBadges>().ToList())
        {
            try
            {
                if (await source.BadgesForAsync(folder, entries, cancellationToken).ConfigureAwait(false) is { } badges)
                {
                    return badges;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                Log.Debug(ex, "Plugin badges of {Folder}", folder);
            }
        }
        return new Dictionary<string, FileBadge>();
    }

    /// <summary>The state of a folder (Git's branch), or null.</summary>
    public async Task<PluginFolderStatus?> StatusAsync(VfsPath folder, CancellationToken cancellationToken)
    {
        foreach (var source in Sources.OfType<IPluginFolderStatus>().ToList())
        {
            try
            {
                if (await source.StatusForAsync(folder, dialogs(), cancellationToken).ConfigureAwait(false) is { } status)
                {
                    return status;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
            {
                Log.Debug(ex, "Plugin state of {Folder}", folder);
            }
        }
        return null;
    }

    /// <summary>Whether a change of <paramref name="changed"/> (null: everything) touches <paramref name="folder"/>.</summary>
    public static bool Touches(VfsPath? changed, VfsPath folder) =>
        changed is not { } root
        || (string.Equals(root.Scheme, folder.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(root.Authority, folder.Authority, StringComparison.OrdinalIgnoreCase)
            && IsUnder(folder.Path, root.Path));

    private static bool IsUnder(string path, string root)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var trimmed = root.TrimEnd('/', '\\');
        return path.StartsWith(trimmed, comparison)
            && (path.Length == trimmed.Length || path[trimmed.Length] is '/' or '\\' || trimmed.Length == 0);
    }
}
