using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;
using NextCommander.Platform.Linux;

namespace NextCommander.App.Tests;

/// <summary>Linux: NextCommander as the file manager (user's request, 19 December 2026), on any system with fakes.</summary>
public sealed class FileManagerUiTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private string _folders = "org.kde.dolphin.desktop";

    public void Dispose()
    {
        MainWindowViewModel.FileManagerOnAnySystem = false;
        MainWindowViewModel.FileManagerProgramOverride = null;
        DefaultFileManager.HomeOverride = null;
        DefaultFileManager.XdgMimeOverride = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task The_switches_are_applied_and_show_in_folder_opens_the_item()
    {
        var (_, vm) = await _fx.OpenAsync();
        MainWindowViewModel.FileManagerOnAnySystem = true;
        MainWindowViewModel.FileManagerProgramOverride = "/usr/bin/NextCommander";
        DefaultFileManager.HomeOverride = Path.Combine(_fx.Root, "home");
        DefaultFileManager.XdgMimeOverride = args => args[0] == "query" ? (0, _folders) : (0, _folders = args[1]);

        vm.Settings.LinuxDefaultFileManager = true;
        vm.Settings.LinuxOpenInMenus = true;
        vm.ApplyFileManagerSettings();
        Assert.Equal(DefaultFileManager.DesktopFile, _folders);
        Assert.Equal("org.kde.dolphin.desktop", vm.Settings.LinuxPreviousFileManager);
        Assert.True(DefaultFileManager.HasOpenInMenus());

        vm.Settings.LinuxDefaultFileManager = false;
        vm.Settings.LinuxOpenInMenus = false;
        vm.ApplyFileManagerSettings();
        Assert.Equal("org.kde.dolphin.desktop", _folders);
        Assert.False(DefaultFileManager.HasOpenInMenus());
        Assert.False(File.Exists(DefaultFileManager.ServiceFile));

        var brought = 0;
        vm.BringToFront = () => brought++;
        await vm.ShowFromOtherProgramAsync([_fx.L("b.log")], properties: false);
        Assert.Equal(1, brought);
        Assert.Equal(VfsPath.Local(_fx.L()), vm.ActivePanel.CurrentPath);
        Assert.Equal("b.log", vm.ActivePanel.CursorItem?.FullName);
    }
}
