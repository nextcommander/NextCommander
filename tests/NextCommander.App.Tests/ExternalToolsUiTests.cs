using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.Platform;
using NextCommander.Platform.Linux;

namespace NextCommander.App.Tests;

/// <summary>nc_ExternalTools (user's request, 19 December 2026) with a made-up Linux.</summary>
public sealed class ExternalToolsUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    private sealed class FakeTools : ILinuxPackageTools
    {
        public HashSet<string> Programs { get; } = ["apt-get", "env", "pkexec"];

        public bool IsRoot => false;

        public string? Find(string program) => Programs.Contains(program) ? "/usr/bin/" + program : null;

        public Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? line, CancellationToken cancellationToken)
        {
            Programs.Add("rclone"); // installed
            return Task.FromResult(0);
        }
    }

    public void Dispose()
    {
        ExternalTools.SystemOverride = null;
        ExternalTools.Runner = LinuxPackageInstaller.Tools;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task A_missing_program_is_installed()
    {
        var (_, vm) = await _fx.OpenAsync();
        ExternalTools.SystemOverride = "linux";
        var fake = new FakeTools();
        ExternalTools.Runner = fake;
        var rounds = 0;
        _fx.Dialogs.QuickListHandler = items => rounds++ == 0 ? new QuickListResult(items.Single(i => i.Text == "rclone"), 0) : null;
        _fx.Dialogs.ConfirmAnswer = true;

        await vm.ExecuteAsync("nc_ExternalTools");
        Assert.Contains("rclone", fake.Programs);
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("rclone is installed.", StringComparison.Ordinal));
        Assert.Contains(_fx.Dialogs.LastQuickList, i => i.Text == "rclone" && i.Detail!.EndsWith("Installed", StringComparison.Ordinal));
    }
}
