using System.Diagnostics;
using NextCommander.Platform;

namespace NextCommander.Core.Tests;

/// <summary>macOS: the apps of a mounted .dmg installed into Applications (user's request, 5 December 2026).</summary>
[Collection("DiskImages")]
public sealed class MacAppInstallerTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string MakeApp(string folder, string name)
    {
        var binary = Path.Combine(folder, name, "Contents", "MacOS");
        Directory.CreateDirectory(binary);
        File.WriteAllText(Path.Combine(binary, Path.GetFileNameWithoutExtension(name)), "#!/bin/sh\n");
        return Path.Combine(folder, name);
    }

    [Fact]
    public void The_apps_and_installers_at_the_top_are_found()
    {
        var volume = Path.Combine(_dir.Root, "volume");
        Directory.CreateDirectory(volume);
        MakeApp(volume, "Demo.app");
        MakeApp(Path.Combine(volume, "Extras"), "Inner.app"); // not at the top
        File.WriteAllText(Path.Combine(volume, "Setup.pkg"), "x");
        File.WriteAllText(Path.Combine(volume, "Read me.txt"), "x");
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(Path.Combine(volume, "Applications"), "/Applications");
            Directory.CreateSymbolicLink(Path.Combine(volume, "Link.app"), Path.Combine(volume, "Demo.app"));
        }
        Assert.Equal(["Demo.app", "Setup.pkg"], MacAppInstaller.FindInstallables(volume).Select(Path.GetFileName));
        Assert.True(MacAppInstaller.IsPackage("a.MPKG"));
        Assert.False(MacAppInstaller.IsPackage("a.app"));
    }

    [Fact]
    public void The_target_is_applications_or_the_users_own_folder()
    {
        var writable = Path.Combine(_dir.Root, "Applications");
        Directory.CreateDirectory(writable);
        Assert.Equal(writable, MacAppInstaller.TargetFolder(writable, Path.Combine(_dir.Root, "home")));
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var locked = Path.Combine(_dir.Root, "Locked");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var home = Path.Combine(_dir.Root, "home");
            Assert.Equal(Path.Combine(home, "Applications"), MacAppInstaller.TargetFolder(locked, home));
            Assert.True(Directory.Exists(Path.Combine(home, "Applications")));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task An_app_is_copied_with_its_marks()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var app = MakeApp(Path.Combine(_dir.Root, "volume"), "Demo.app");
        Process.Start("xattr", ["-w", "com.apple.quarantine", "0081;00000000;Test;", app])!.WaitForExit();
        var target = Path.Combine(_dir.Root, "Applications");
        Directory.CreateDirectory(target);

        var installed = await MacAppInstaller.InstallAppAsync(app, target, CancellationToken.None);
        Assert.Equal(Path.Combine(target, "Demo.app"), installed);
        Assert.True(File.Exists(Path.Combine(installed, "Contents", "MacOS", "Demo")));
        var xattr = Process.Start(new ProcessStartInfo("xattr", ["-p", "com.apple.quarantine", installed]) { RedirectStandardOutput = true })!;
        Assert.StartsWith("0081;", await xattr.StandardOutput.ReadToEndAsync(), StringComparison.Ordinal); // kept (the system empties its agent): Gatekeeper still checks it

        // already there: refused (the caller asks and moves the old one away first)
        await Assert.ThrowsAsync<IOException>(() => MacAppInstaller.InstallAppAsync(app, target, CancellationToken.None));
    }
}
