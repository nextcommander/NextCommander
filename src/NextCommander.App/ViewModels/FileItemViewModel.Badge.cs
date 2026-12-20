using CommunityToolkit.Mvvm.ComponentModel;
using NextCommander.Core.Plugins;

namespace NextCommander.App.ViewModels;

public sealed partial class FileItemViewModel
{
    /// <summary>A plugin's badge on the icon (Git's state of the file), drawn at the icon's bottom left; null: none.</summary>
    [ObservableProperty]
    private FileBadge? _badge;
}
