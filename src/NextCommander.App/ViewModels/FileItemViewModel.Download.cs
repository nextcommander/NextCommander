using CommunityToolkit.Mvvm.ComponentModel;

namespace NextCommander.App.ViewModels;

public sealed partial class FileItemViewModel
{
    /// <summary>
    /// How far the system's download of an item only in the cloud is, 0-1, drawn as a ring in place of the cloud badge
    /// (user's request, 20 December 2026); a negative value: downloading, the share not known; null: not downloading.
    /// </summary>
    [ObservableProperty]
    private double? _downloadProgress;
}
