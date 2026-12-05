using System.Diagnostics;
using Avalonia.Headless.XUnit;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>macOS: Enter mounts a .dmg like Finder, Install application copies its app (user's request, 5 December 2026).</summary>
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

            // Install application: copied; the image unmounted (second choice), the panel on the installed app
            _fx.Dialogs.ChooseAnswer = 1;
            await vm.ExecuteAsync("nc_InstallApp");
            Assert.True(File.Exists(Path.Combine(target, "Demo.app", "Contents", "MacOS", "Demo")));
            Assert.Contains(_fx.Dialogs.Choices, c => c.Count == 3);
            Assert.Null(await DiskImages.MountedAtAsync(image, CancellationToken.None));
            Assert.True(File.Exists(image)); // only unmounted
            Assert.Equal(target, vm.Left.CurrentPath!.Path);
            Assert.Equal("Demo.app", vm.Left.CursorItem?.Entry?.Name);

            // again from the image file itself: the installed one is replaced (old one to the trash), the image kept mounted
            await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "Demo.dmg");
            _fx.Dialogs.ConfirmAnswer = true;
            _fx.Dialogs.ChooseAnswer = 2;
            await vm.ExecuteAsync("nc_InstallApp");
            Assert.Equal([Path.Combine(target, "Demo.app")], trashed);
            Assert.True(Directory.Exists(Path.Combine(target, "Demo.app")));
            Assert.NotNull(await DiskImages.MountedAtAsync(image, CancellationToken.None));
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
}
