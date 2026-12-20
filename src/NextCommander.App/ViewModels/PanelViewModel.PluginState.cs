using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NextCommander.Core.Plugins;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The plugins' badges on the icons and the folder's state after the path (user's request, 20 December 2026: Git's state
/// of each file and the branch). Asked in the background after every listing and when a plugin says the folder changed;
/// a listing of the same folder takes the last badges at once, so rows do not blink.
/// </summary>
public partial class PanelViewModel
{
    /// <summary>The plugins' badges and folder states (set by the main window's view model; null: none).</summary>
    public Services.PluginFolderState? PluginState { get; set; }

    /// <summary>The folder state's text after the path ("main* ↑1"), null when none.</summary>
    [ObservableProperty]
    private string? _folderStatusText;

    /// <summary>The folder state's tool tip.</summary>
    [ObservableProperty]
    private string? _folderStatusTip;

    private PluginFolderStatus? _folderStatus;

    private VfsPath? _pluginStateFolder;

    private IReadOnlyDictionary<string, FileBadge> _badges = new Dictionary<string, FileBadge>();

    private CancellationTokenSource? _pluginStateCts;

    /// <summary>The running ask (tests wait for it).</summary>
    public Task PluginStateTask { get; private set; } = Task.CompletedTask;

    /// <summary>After a listing: the last badges of this folder into the new rows, then the plugins asked again.</summary>
    private void StartPluginState()
    {
        var folder = IsVirtual ? null : CurrentPath;
        if (!Equals(folder, _pluginStateFolder))
        {
            _pluginStateFolder = folder;
            _badges = new Dictionary<string, FileBadge>();
            _folderStatus = null;
            FolderStatusText = null;
            FolderStatusTip = null;
        }
        else
        {
            ApplyBadges();
        }
        RefreshPluginState();
    }

    /// <summary>Asks the plugins for the badges and the state of the folder shown (again).</summary>
    public void RefreshPluginState()
    {
        _pluginStateCts?.Cancel();
        if (PluginState is not { Any: true } state || _pluginStateFolder is not { } folder)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _pluginStateCts = cts;
        var entries = Items.Where(i => i.Entry is not null && !i.IsParent).Select(i => i.Entry!).ToList();
        PluginStateTask = Task.Run(async () =>
        {
            try
            {
                var badges = await state.BadgesAsync(folder, entries, cts.Token).ConfigureAwait(false);
                var status = await state.StatusAsync(folder, cts.Token).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (cts.IsCancellationRequested || !Equals(folder, _pluginStateFolder))
                    {
                        return;
                    }
                    _badges = badges;
                    ApplyBadges();
                    _folderStatus = status;
                    FolderStatusText = status?.Text;
                    FolderStatusTip = status?.Tip;
                });
            }
            catch (OperationCanceledException)
            {
                // another listing or another folder
            }
        });
    }

    private void ApplyBadges()
    {
        foreach (var item in Items)
        {
            if (item.Entry is not { } entry || item.IsParent)
            {
                continue;
            }
            item.Badge = _badges.TryGetValue(entry.Name, out var badge) ? badge : null;
        }
    }

    /// <summary>A plugin says <paramref name="changed"/> (null: everything) changed: asked again when it is this folder or above it.</summary>
    public void PluginStateChanged(VfsPath? changed)
    {
        if (_pluginStateFolder is { } folder && Services.PluginFolderState.Touches(changed, folder))
        {
            RefreshPluginState();
        }
    }

    /// <summary>A click on the folder state: its action (Git: Switch branch...).</summary>
    public async Task RunFolderStatusAsync()
    {
        if (_folderStatus?.Action is { } action)
        {
            await RunPluginActionAsync(action);
        }
    }
}
