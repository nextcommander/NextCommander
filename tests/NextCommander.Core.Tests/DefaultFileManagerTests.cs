using NextCommander.Platform.Linux;

namespace NextCommander.Core.Tests;

/// <summary>NextCommander as the Linux desktop's file manager (user's request, 19 December 2026), with a made-up xdg-mime.</summary>
public sealed class DefaultFileManagerTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "nc-fm-" + Guid.NewGuid().ToString("N"));
    private string _folders = "org.gnome.Nautilus.desktop";

    public DefaultFileManagerTests()
    {
        DefaultFileManager.HomeOverride = _home;
        DefaultFileManager.XdgMimeOverride = args => args switch
        {
            ["query", "default", "inode/directory"] => (0, _folders + "\n"),
            ["default", var desktop, "inode/directory"] => Set(desktop),
            _ => (1, "unknown"),
        };
    }

    private (int, string) Set(string desktop)
    {
        _folders = desktop;
        return (0, string.Empty);
    }

    public void Dispose()
    {
        DefaultFileManager.HomeOverride = null;
        DefaultFileManager.XdgMimeOverride = null;
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, recursive: true);
        }
    }

    [Fact]
    public void Folders_are_taken_and_given_back()
    {
        Assert.False(DefaultFileManager.IsDefault());
        var previous = DefaultFileManager.MakeDefault("/opt/NextCommander/NextCommander");
        Assert.Equal("org.gnome.Nautilus.desktop", previous);
        Assert.True(DefaultFileManager.IsDefault());
        var service = File.ReadAllText(DefaultFileManager.ServiceFile);
        Assert.Contains("Name=org.freedesktop.FileManager1", service, StringComparison.Ordinal);
        Assert.Contains("Exec=/opt/NextCommander/NextCommander", service, StringComparison.Ordinal);
        Assert.Null(DefaultFileManager.MakeDefault("/opt/NextCommander/NextCommander")); // already: nothing to give back

        DefaultFileManager.Restore(previous);
        Assert.Equal("org.gnome.Nautilus.desktop", _folders);
        Assert.False(File.Exists(DefaultFileManager.ServiceFile));
    }

    [Fact]
    public void Dolphin_and_files_get_the_menu_item()
    {
        Assert.False(DefaultFileManager.HasOpenInMenus());
        DefaultFileManager.SetOpenInMenus(true, "/usr/bin/NextCommander");
        Assert.Contains("Exec=/usr/bin/NextCommander %F", File.ReadAllText(DefaultFileManager.DolphinMenu), StringComparison.Ordinal);
        var script = File.ReadAllText(DefaultFileManager.NautilusScript);
        Assert.StartsWith("#!/bin/sh\n", script, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", script, StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(DefaultFileManager.NautilusScript).HasFlag(UnixFileMode.UserExecute));
        }
        DefaultFileManager.SetOpenInMenus(false, "/usr/bin/NextCommander");
        Assert.False(DefaultFileManager.HasOpenInMenus());
    }

    [Fact]
    public void The_uris_of_a_call_become_paths()
    {
        Assert.Equal(["/home/ali/İndirilenler/a b.txt", "/tmp"],
            DefaultFileManager.PathsOf(["file:///home/ali/%C4%B0ndirilenler/a%20b.txt", "https://example.com/x", "/tmp"]));
    }
}
