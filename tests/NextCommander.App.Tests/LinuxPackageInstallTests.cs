using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Vfs;
using NextCommander.Platform.Linux;

namespace NextCommander.App.Tests;

/// <summary>
/// Linux: a .deb / .rpm installs like a .dmg on macOS (user's request, 13 December 2026): Enter opens the install window,
/// which reads the package and runs the package manager behind pkexec. The tools are fakes here.
/// </summary>
public sealed class LinuxPackageInstallTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private readonly ILinuxPackageTools _saved = LinuxPackageInstaller.Tools;

    public void Dispose()
    {
        LinuxPackageInstaller.Tools = _saved;
        LinuxPackageInstaller.SupportedOverride = null;
        _fx.Dispose();
    }

    private sealed class FakeTools(params string[] programs) : ILinuxPackageTools
    {
        public List<string> Runs { get; } = [];

        public string? InstalledVersion { get; set; }

        public int InstallExit { get; set; }

        public bool IsRoot { get; set; }

        public string? Find(string program) => programs.Contains(program) ? "/usr/bin/" + program : null;

        public Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? line, CancellationToken cancellationToken)
        {
            var command = Path.GetFileName(program) + " " + string.Join(' ', arguments);
            Runs.Add(command);
            switch (Path.GetFileName(program))
            {
                case "dpkg-deb":
                    foreach (var l in new[] { "Package: hello", "Version: 2.10-3", "Architecture: amd64", "Description: example package", " based on GNU hello" })
                    {
                        line?.Invoke(l);
                    }
                    return Task.FromResult(0);
                case "dpkg-query":
                    if (InstalledVersion is { } v)
                    {
                        line?.Invoke("install ok installed\t" + v);
                        return Task.FromResult(0);
                    }
                    return Task.FromResult(1);
                case "pkexec":
                    line?.Invoke("Reading package lists...");
                    if (InstallExit == 0)
                    {
                        InstalledVersion = "2.10-3";
                    }
                    else
                    {
                        line?.Invoke("E: broken dependencies");
                    }
                    return Task.FromResult(InstallExit);
                default:
                    return Task.FromResult(1);
            }
        }
    }

    [Fact]
    public void Commands_by_the_tools_there()
    {
        // the command takes the full path; on another system than Linux "/tmp" is written its way (C:\tmp)
        var debFile = Path.GetFullPath("/tmp/hello_2.10-3_amd64.deb");
        var rpmFile = Path.GetFullPath("/tmp/a.rpm");
        LinuxPackageInstaller.Tools = new FakeTools("apt-get", "dpkg", "pkexec", "env");
        var deb = LinuxPackageInstaller.InstallCommand(debFile)!.Value;
        Assert.Equal("/usr/bin/pkexec", deb.Program);
        Assert.Equal(["/usr/bin/env", "DEBIAN_FRONTEND=noninteractive", "/usr/bin/apt-get", "install", "-y", debFile], deb.Arguments);
        Assert.Null(LinuxPackageInstaller.InstallCommand(rpmFile)); // no rpm tool

        LinuxPackageInstaller.Tools = new FakeTools("zypper", "rpm", "pkexec");
        Assert.Equal(["/usr/bin/zypper", "--non-interactive", "install", "--allow-unsigned-rpm", rpmFile], LinuxPackageInstaller.InstallCommand(rpmFile)!.Value.Arguments);

        LinuxPackageInstaller.Tools = new FakeTools("dnf", "rpm") { IsRoot = true }; // root: no pkexec needed
        var rpm = LinuxPackageInstaller.InstallCommand(rpmFile)!.Value;
        Assert.Equal("/usr/bin/dnf", rpm.Program);
        Assert.Equal(["install", "-y", rpmFile], rpm.Arguments);

        LinuxPackageInstaller.Tools = new FakeTools("dnf"); // not root and no pkexec
        Assert.Null(LinuxPackageInstaller.InstallCommand(rpmFile));

        Assert.Equal("hello", LinuxPackageInstaller.NameFromFile("/x/hello_2.10-3_amd64.deb"));
        Assert.Equal("google-chrome-stable", LinuxPackageInstaller.NameFromFile("/x/google-chrome-stable-131.0-1.x86_64.rpm"));
    }

    [AvaloniaFact]
    public async Task Enter_opens_the_window_which_reads_and_installs()
    {
        LinuxPackageInstaller.SupportedOverride = true;
        var tools = new FakeTools("apt-get", "dpkg-deb", "dpkg-query", "pkexec", "env");
        LinuxPackageInstaller.Tools = tools;
        File.WriteAllText(_fx.L("hello_2.10-3_amd64.deb"), "!<arch>\n");
        var (_, vm) = await _fx.OpenAsync();
        var folder = VfsPath.Local(_fx.L());

        await vm.Left.NavigateAsync(folder, "hello_2.10-3_amd64.deb");
        await vm.Left.OpenCursorAsync();
        await WaitUntilAsync(() => _fx.Dialogs.LastPackageRequest is not null);
        Assert.Equal(_fx.L("hello_2.10-3_amd64.deb"), _fx.Dialogs.LastPackageRequest!.PackagePath);
        Assert.Equal(folder, vm.Left.CurrentPath); // not entered as a folder

        // the window: the fields, Install, then installed
        var trashed = new List<string>();
        var window = new InstallPackageWindow(new InstallPackageRequest { PackagePath = _fx.L("hello_2.10-3_amd64.deb"), MoveToTrash = p => { trashed.Add(p); return Task.CompletedTask; } });
        await window.ReadAsync();
        Assert.Equal(PackageInstallState.Ready, window.State);
        Assert.Equal(new LinuxPackageInfo("hello", "2.10-3", "amd64", "example package", null), window.Info);
        Assert.Equal("Install", window.PrimaryText);

        tools.InstallExit = 100;
        await window.InstallAsync();
        Assert.Equal(PackageInstallState.Failed, window.State);
        Assert.Contains("broken dependencies", window.StatusText, StringComparison.Ordinal);

        tools.InstallExit = 0;
        window.TrashPackage = true;
        await window.InstallAsync();
        Assert.Equal(PackageInstallState.Done, window.State);
        Assert.Equal("2.10-3", window.Info!.InstalledVersion);
        Assert.Contains("Reading package lists", window.OutputText, StringComparison.Ordinal);
        Assert.Equal([_fx.L("hello_2.10-3_amd64.deb")], trashed);
        Assert.Contains(tools.Runs, r => r.StartsWith("pkexec /usr/bin/env DEBIAN_FRONTEND=noninteractive /usr/bin/apt-get install -y ", StringComparison.Ordinal));

        // the same version again: Reinstall; a dismissed password: back to ready
        var again = new InstallPackageWindow(new InstallPackageRequest { PackagePath = _fx.L("hello_2.10-3_amd64.deb") });
        await again.ReadAsync();
        Assert.Equal("Reinstall", again.PrimaryText);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            again.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            again.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "install-package.png"));
            again.Close();
        }
        tools.InstallExit = 126;
        await again.InstallAsync();
        Assert.Equal(PackageInstallState.Ready, again.State);
        Assert.Contains("password", again.StatusText, StringComparison.OrdinalIgnoreCase);
    }

    [AvaloniaFact]
    public async Task Other_systems_leave_packages_alone()
    {
        LinuxPackageInstaller.SupportedOverride = false;
        File.WriteAllText(_fx.L("hello_1.0_all.deb"), "!<arch>\n");
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "hello_1.0_all.deb");
        var started = new List<string>();
        ViewModels.PanelViewModel.LaunchOverride = started.Add;
        try
        {
            await vm.Left.OpenCursorAsync();
            Assert.Null(_fx.Dialogs.LastPackageRequest); // not Linux: opened as before
        }
        finally
        {
            ViewModels.PanelViewModel.LaunchOverride = null;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }
        Assert.True(condition());
    }
}
