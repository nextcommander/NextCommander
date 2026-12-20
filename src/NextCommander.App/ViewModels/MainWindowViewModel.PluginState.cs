using Avalonia.Threading;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>The plugins' badges and folder states for every panel (see <see cref="PanelViewModel.RefreshPluginState"/>).</summary>
public partial class MainWindowViewModel
{
    private Services.PluginFolderState? _pluginState;

    /// <summary>The loaded plugins' badges and folder states, shared by the panels.</summary>
    public Services.PluginFolderState PluginState
    {
        get
        {
            if (_pluginState is null)
            {
                _pluginState = new Services.PluginFolderState(() => Plugins, () => PluginDialogs);
                _pluginState.Changed += folder => Dispatcher.UIThread.Post(() => PluginStateChanged(folder));
            }
            return _pluginState;
        }
    }

    /// <summary>After the plugins are loaded (and their settings applied): listens to the new ones and asks every panel again.</summary>
    public void AttachPluginState()
    {
        if (PluginState.Attach())
        {
            PluginStateChanged(null);
        }
    }

    private void PluginStateChanged(VfsPath? folder)
    {
        foreach (var panel in LeftSide.Tabs.Concat(RightSide.Tabs))
        {
            panel.PluginStateChanged(folder);
        }
    }
}
