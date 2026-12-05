using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.Core.Vfs;
using NextCommander.App.Views.Dialogs;
using NextCommander.Platform;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>macOS: Enter / a double click mounts a .dmg like Finder and opens the install window, Install application copies its app (user's request, 5 December 2026).</summary>
[Collection("DiskImages")]
public sealed class DmgInstallTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A real .dmg with Demo.app and a link to /Applications, as apps come (diskutil image / hdiutil create).</summary>
    private string MakeDmg(string volumeName)
    {
        var source = Path.Combine(_fx.Root, "dmg-source");
        Directory.CreateDirectory(Path.Combine(source, "Demo.app", "Contents", "MacOS"));
        File.WriteAllText(Path.Combine(source, "Demo.app", "Contents", "MacOS", "Demo"), "#!/bin/sh\n");
        File.CreateSymbolicLink(Path.Combine(source, "Applications"), "/Applications");
        var image = _fx.L("Demo.dmg");
        // diskutil image where the system has it (macOS 27 deprecates hdiutil), else hdiutil
        using var probe = Process.Start(new ProcessStartInfo("diskutil", ["image", "create", "from", "--help"]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        probe.WaitForExit();
        var info = probe.ExitCode == 0
            ? new ProcessStartInfo("diskutil", ["image", "create", "from", "--format", "UDZO", "--volumeName", volumeName, source, image])
            : new ProcessStartInfo("hdiutil", ["create", "-quiet", "-srcfolder", source, "-volname", volumeName, "-format", "UDZO", image]);
        info.RedirectStandardOutput = info.RedirectStandardError = true;
        using var create = Process.Start(info)!;
        _ = create.StandardOutput.ReadToEndAsync();
        _ = create.StandardError.ReadToEndAsync();
        create.WaitForExit();
        Assert.Equal(0, create.ExitCode);
        return image;
    }

    [AvaloniaFact]
    public async Task Enter_mounts_a_dmg_and_its_app_is_installed()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var volumeName = "NcTest" + Guid.NewGuid().ToString("N")[..6];
        var image = MakeDmg(volumeName);
        var target = Path.Combine(_fx.Root, "Applications");
        Directory.CreateDirectory(target);
        var (_, vm) = await _fx.OpenAsync();
        vm.AppInstallTarget = target;
        var trashed = new List<string>();
        vm.MoveToTrash = path => { trashed.Add(path); Directory.Delete(path, recursive: true); return Task.CompletedTask; };
        try
        {
            // Enter on the image: mounted, the panel on its volume with the cursor on the app
            await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "Demo.dmg");
            await vm.Left.OpenCursorAsync();
            await WaitUntilAsync(() => vm.Left.CurrentPath!.Path.StartsWith("/Volumes/" + volumeName, StringComparison.Ordinal));
            Assert.Equal("/Volumes/" + volumeName, vm.Left.CurrentPath!.Path);
            Assert.Equal("Demo.app", vm.Left.CursorItem?.Entry?.Name);
            // and the install window over it, like Finder's image window (Enter / double click, 5 December 2026)
            Assert.Equal(image, _fx.Dialogs.LastInstallRequest?.ImagePath);
            Assert.Equal(["Demo.app"], _fx.Dialogs.LastInstallRequest!.Items.Select(Path.GetFileName));
            _fx.Dialogs.LastInstallRequest = null;

            // Install...: the install window for the image's app, with the image to eject
            await vm.ExecuteAsync("nc_InstallApp");
            var request = _fx.Dialogs.LastInstallRequest!;
            Assert.Equal(volumeName, request.Title);
            Assert.Equal(image, request.ImagePath);
            Assert.Equal(["Demo.app"], request.Items.Select(Path.GetFileName));
            Assert.Equal(target, request.TargetFolder);

            var window = _fx.Track(new InstallAppWindow(request));
            window.Show();
            await SettleAsync();
            Assert.Equal(InstallState.Ready, window.State);
            Assert.Equal("Install", window.PrimaryText);
            Assert.Contains("Drag Demo onto Applications", window.StatusText, StringComparison.Ordinal);
            Assert.True(window.EjectWhenClosing);
            Assert.False(window.TrashImage);
            Shot(window, "install-app-ready.png");

            // Install: copied, then Open Demo offered
            await window.InstallAsync();
            Assert.Equal(InstallState.Done, window.State);
            Assert.True(File.Exists(Path.Combine(target, "Demo.app", "Contents", "MacOS", "Demo")));
            Assert.Equal(Path.Combine(target, "Demo.app"), window.Installed);
            Assert.Equal("Open Demo", window.PrimaryText);
            Shot(window, "install-app-done.png");
            window.EjectWhenClosing = false;
            window.Close();

            // again: asked first; keeping changes nothing, replacing moves the installed one to the trash
            var again = _fx.Track(new InstallAppWindow(request));
            again.Show();
            await again.InstallAsync();
            Assert.Equal(InstallState.Asking, again.State);
            Shot(again, "install-app-replace.png");
            again.KeepInstalled();
            Assert.Equal(InstallState.Ready, again.State);
            Assert.Empty(trashed);
            await again.InstallAsync();
            await again.ReplaceAsync();
            Assert.Equal(InstallState.Done, again.State);
            Assert.Equal([Path.Combine(target, "Demo.app")], trashed);
            Assert.True(Directory.Exists(Path.Combine(target, "Demo.app")));

            // closing ejects the image (the switch on); the image file is kept (the trash switch off)
            again.Close();
            await again.Finished!;
            Assert.Null(await DiskImages.MountedAtAsync(image, CancellationToken.None));
            Assert.True(File.Exists(image));
            Assert.Equal(_fx.L(), vm.Left.CurrentPath!.Path); // the panel left the volume
        }
        finally
        {
            if (await DiskImages.MountedAtAsync(image, CancellationToken.None) is not null)
            {
                await DiskImages.UnmountAsync(image, CancellationToken.None);
            }
        }
    }

    /// <summary>The file list's right click ejects the disk image the panel is on (user's request, 5 December 2026).</summary>
    [AvaloniaFact]
    public async Task The_file_list_menu_ejects_the_volume_of_the_panel()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var volumeName = "NcEject" + Guid.NewGuid().ToString("N")[..6];
        var image = MakeDmg(volumeName);
        var (w, vm) = await _fx.OpenAsync();
        try
        {
            var volume = await DiskImages.MountAsync(image, new DiskImages.MountQuestions(), CancellationToken.None);
            Assert.Equal("/Volumes/" + volumeName, volume);
            await vm.Left.NavigateAsync(VfsPath.Local(volume), "Demo.app");
            await SettleAsync(2);

            // the menu: Eject with the volume's name (a folder on it would do too)
            var list = w.GetVisualDescendants().OfType<Avalonia.Controls.Control>()
                .First(c => c.ContextMenu?.Items.OfType<Avalonia.Controls.MenuItem>().Any(m => m.Tag as string == "nc_Eject") == true);
            list.ContextMenu!.Open(list);
            await SettleAsync(4);
            var eject = list.ContextMenu.Items.OfType<Avalonia.Controls.MenuItem>().Single(m => m.Tag as string == "nc_Eject");
            Assert.True(eject.IsVisible);
            Assert.Equal($"Eject “{volumeName}”", eject.Header);
            Assert.NotNull(eject.Icon);
            Shot(w, "eject-menu.png");
            list.ContextMenu.Close();
            await SettleAsync();

            // ejected: the panel on the image file's folder, the cursor on the image
            await vm.ExecuteAsync("nc_Eject");
            await WaitUntilAsync(() => !Directory.Exists(volume));
            Assert.Null(await DiskImages.MountedAtAsync(image, CancellationToken.None));
            Assert.Equal(_fx.L(), vm.Left.CurrentPath!.Path);
            Assert.Equal("Demo.dmg", vm.Left.CursorItem?.Entry?.Name);
            Assert.Empty(_fx.Dialogs.Messages);

            // nothing to eject here: hidden in the menu, a message for the command
            list.ContextMenu.Open(list);
            await SettleAsync(4);
            Assert.False(eject.IsVisible);
            list.ContextMenu.Close();
            await vm.ExecuteAsync("nc_Eject");
            Assert.Contains("external disk", _fx.Dialogs.Messages.Last(), StringComparison.Ordinal);
        }
        finally
        {
            if (await DiskImages.MountedAtAsync(image, CancellationToken.None) is not null)
            {
                await DiskImages.UnmountAsync(image, CancellationToken.None);
            }
        }
    }

    [AvaloniaFact]
    public async Task Nothing_to_install_is_said()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        await vm.ExecuteAsync("nc_InstallApp");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("app", StringComparison.OrdinalIgnoreCase));
    }

    private static void Shot(Avalonia.Controls.Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)!.SavePng(Path.Combine(dir, name));
        }
    }
}
