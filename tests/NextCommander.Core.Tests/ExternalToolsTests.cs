using NextCommander.Platform;
using NextCommander.Platform.Linux;

namespace NextCommander.Core.Tests;

/// <summary>Installing the programs some features need (user's request, 19 December 2026), with made-up systems.</summary>
public sealed class ExternalToolsTests : IDisposable
{
    private sealed class FakeTools(params string[] programs) : ILinuxPackageTools
    {
        public List<(string Program, IReadOnlyList<string> Arguments)> Runs { get; } = [];

        public int Exit { get; set; }

        public bool IsRoot { get; set; }

        public string? Find(string program) => programs.Contains(program) ? "/usr/bin/" + program : null;

        public Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? line, CancellationToken cancellationToken)
        {
            Runs.Add((program, arguments));
            line?.Invoke("Setting up p7zip-full ...");
            return Task.FromResult(Exit);
        }
    }

    private static ExternalTool Tool(string id) => ExternalTools.All.Single(t => t.Id == id);

    public void Dispose()
    {
        ExternalTools.SystemOverride = null;
        ExternalTools.FileExistsOverride = null;
        ExternalTools.Runner = LinuxPackageInstaller.Tools;
    }

    [Fact]
    public async Task Linux_installs_through_its_package_manager_behind_pkexec()
    {
        ExternalTools.SystemOverride = "linux";
        var fake = new FakeTools("apt-get", "env", "pkexec");
        ExternalTools.Runner = fake;
        Assert.Null(ExternalTools.Find(Tool("7zip")));
        var command = ExternalTools.InstallCommand(Tool("7zip"))!.Value;
        Assert.Equal("/usr/bin/pkexec", command.Program);
        Assert.Equal(["/usr/bin/env", "DEBIAN_FRONTEND=noninteractive", "/usr/bin/apt-get", "install", "-y", "p7zip-full"], command.Arguments);

        var lines = new List<string>();
        await ExternalTools.InstallAsync(Tool("7zip"), lines.Add, CancellationToken.None);
        Assert.Single(fake.Runs);
        Assert.Equal(["Setting up p7zip-full ..."], lines);

        fake.Exit = 126; // the password dialog dismissed
        await Assert.ThrowsAsync<OperationCanceledException>(() => ExternalTools.InstallAsync(Tool("7zip"), null, CancellationToken.None));
        fake.Exit = 100;
        await Assert.ThrowsAsync<IOException>(() => ExternalTools.InstallAsync(Tool("7zip"), null, CancellationToken.None));

        ExternalTools.Runner = new FakeTools("pacman") { IsRoot = true };
        var pacman = ExternalTools.InstallCommand(Tool("tesseract"))!.Value;
        Assert.Equal("/usr/bin/pacman", pacman.Program);
        Assert.Equal(["-S", "--noconfirm", "--needed", "tesseract"], pacman.Arguments);
        ExternalTools.Runner = new FakeTools("apt-get"); // no pkexec: nothing can ask the password
        Assert.Null(ExternalTools.InstallCommand(Tool("git")));
    }

    [Fact]
    public void Windows_uses_winget_and_finds_programs_off_the_path()
    {
        ExternalTools.SystemOverride = "windows";
        ExternalTools.Runner = new FakeTools("winget");
        var command = ExternalTools.InstallCommand(Tool("vlc"))!.Value;
        Assert.Equal(["install", "--id", "VideoLAN.VLC", "--exact", "--silent", "--accept-package-agreements", "--accept-source-agreements"], command.Arguments);
        ExternalTools.FileExistsOverride = p => p.EndsWith(@"\7-Zip\7z.exe", StringComparison.Ordinal);
        Assert.NotNull(ExternalTools.Find(Tool("7zip")));
        Assert.Null(ExternalTools.Find(Tool("vlc")));
    }

    [Fact]
    public void Macos_uses_homebrew_and_casks()
    {
        ExternalTools.SystemOverride = "macos";
        ExternalTools.Runner = new FakeTools();
        ExternalTools.FileExistsOverride = p => p == "/opt/homebrew/bin/brew";
        var vlc = ExternalTools.InstallCommand(Tool("vlc"))!.Value;
        Assert.Equal("/opt/homebrew/bin/brew", vlc.Program);
        Assert.Equal(["install", "--cask", "vlc"], vlc.Arguments);
        Assert.Equal(["install", "ffmpeg"], ExternalTools.InstallCommand(Tool("ffmpeg"))!.Value.Arguments);
    }
}
