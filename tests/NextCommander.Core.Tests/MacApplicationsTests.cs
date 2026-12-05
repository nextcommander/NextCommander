using NextCommander.Platform;
using Xunit;

namespace NextCommander.Core.Tests;

/// <summary>Choosing and starting a macOS application bundle (user's report, 3 December 2026: an app from /Applications was not added to the start menu).</summary>
public sealed class MacApplicationsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-macapps-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Folder(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void Bundles_are_listed_by_name_with_one_level_of_subfolders()
    {
        var applications = Folder("Applications");
        Folder("Applications", "Zed.app", "Contents", "MacOS");
        Folder("Applications", "calculator.app");
        Folder("Applications", "Utilities", "Terminal.app");
        Folder("Applications", "Deep", "Inner", "Hidden.app"); // two levels down: left out
        Folder("Applications", "Notes"); // a plain folder
        File.WriteAllText(Path.Combine(applications, "readme.app"), "a file, not a bundle");
        var system = Folder("System");
        Folder("System", "Calculator.app"); // the same name again: the first folder's is kept
        Folder("System", "Mail.app");

        var apps = MacApplications.List([applications, system, Path.Combine(_root, "missing")]);

        Assert.Equal(["calculator", "Mail", "Terminal", "Zed"], apps.Select(Path.GetFileNameWithoutExtension));
        Assert.Equal(Path.Combine(applications, "calculator.app"), apps[0]);
        Assert.Equal(Path.Combine(applications, "Utilities", "Terminal.app"), apps[2]);
    }

    [Fact]
    public void A_path_inside_a_bundle_is_the_bundle()
    {
        Assert.Equal("/Applications/Safari.app", MacApplications.BundleOf("/Applications/Safari.app/Contents/MacOS/Safari"));
        Assert.Equal("/Applications/Safari.app", MacApplications.BundleOf("/Applications/Safari.app/"));
        Assert.Equal("/usr/local/bin/tool", MacApplications.BundleOf("/usr/local/bin/tool"));
        Assert.True(MacApplications.IsBundle(Folder("X.app")));
        Assert.False(MacApplications.IsBundle(Path.Combine(_root, "none.app")));
        Assert.False(MacApplications.IsBundle(Folder("plain")));
    }

    [Fact]
    public void A_bundle_is_opened_with_the_files_of_its_parameters()
    {
        Assert.Equal("-a \"/Applications/Visual Studio Code.app\"", PlatformServiceBase.MacOpenArguments("/Applications/Visual Studio Code.app/", null));
        Assert.Equal("-a \"/Applications/Preview.app\" \"/Users/u/a b.pdf\"", PlatformServiceBase.MacOpenArguments("/Applications/Preview.app", " \"/Users/u/a b.pdf\" "));
    }
}
