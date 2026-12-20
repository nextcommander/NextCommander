using NextCommander.App.ViewModels;
using NextCommander.Platform.MacOS;

namespace NextCommander.App.Services;

/// <summary>The real Quick Look panel (<see cref="MacQuickLook"/>); set by the main window on macOS only.</summary>
public sealed class MacQuickLookService : IQuickLook
{
    public bool IsOpen => OperatingSystem.IsMacOS() && MacQuickLook.IsOpen;

    public bool Show(IReadOnlyList<string> paths, int index) => MacQuickLook.Show(paths, index);

    public void Update(IReadOnlyList<string> paths, int index) => MacQuickLook.Update(paths, index);

    public void Close() => MacQuickLook.Close();
}
