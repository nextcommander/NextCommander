using NextCommander.Core.Cleanup;

namespace NextCommander.Core.Tests;

/// <summary>The disk cleanup's rules (user's request, 7 December 2026) over a made-up home in a temp folder.</summary>
public sealed class CleanupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-cleanup-test-" + Guid.NewGuid().ToString("N"));

    public CleanupTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Home => Path.Combine(_root, "home");

    private CleanupEnvironment Environment(CleanupOs os, Func<string, bool>? running = null, Func<(long, long)>? trash = null) => new()
    {
        Os = os,
        Home = Home,
        Temp = Path.Combine(_root, "temp"),
        LocalAppData = Path.Combine(Home, "AppData", "Local"),
        CacheHome = Path.Combine(Home, ".cache"),
        SettingsFolder = Path.Combine(_root, "settings"),
        Protected = [Home, Path.Combine(Home, "Documents")],
        IsRunning = running ?? (_ => false),
        TrashContents = trash,
        Now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Local),
    };

    private string Write(string relative, int bytes, DateTime? time = null)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTime(path, time ?? new DateTime(2026, 12, 1));
        return path;
    }

    private static void Touch(string folder, DateTime time) => Directory.SetLastWriteTime(folder, time);

    [Fact]
    public async Task A_path_rule_takes_the_entries_of_its_roots_by_name_and_age()
    {
        var env = Environment(CleanupOs.Windows);
        Write("temp/old.tmp", 100);
        Write("temp/nc-mtp-1/a.bin", 50);
        Write("temp/fresh.tmp", 10, env.Now.AddHours(-2));
        Write("temp/build/inner/a.obj", 30);
        Write("temp/build/inner/b.obj", 30, env.Now.AddMinutes(-5)); // a folder is as new as its newest file
        Write("temp/stale/x.log", 20);
        Touch(Path.Combine(_root, "temp", "nc-mtp-1"), new DateTime(2026, 12, 1));
        Touch(Path.Combine(_root, "temp", "stale"), new DateTime(2026, 12, 1));

        var rules = CleanupCatalog.For(env);
        var temp = await rules.Single(r => r.Id == "win.temp").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(["old.tmp", "stale"], temp.Items.Select(i => Path.GetFileName(i.Path)).Order());
        Assert.Equal(120, temp.Size);
        Assert.Equal(2, temp.Files);

        var own = await rules.Single(r => r.Id == "app.temp").MeasureAsync(env, CancellationToken.None);
        var item = Assert.Single(own.Items);
        Assert.Equal("nc-mtp-1", Path.GetFileName(item.Path));
        Assert.True(item.IsDirectory);
        Assert.Equal(50, own.Size);
    }

    [Fact]
    public async Task Browser_caches_follow_every_profile_and_wait_for_the_browser_to_close()
    {
        Write("home/AppData/Local/Google/Chrome/User Data/Default/Cache/data_1", 400);
        Write("home/AppData/Local/Google/Chrome/User Data/Profile 1/Code Cache/js/x", 100);
        Write("home/AppData/Local/Google/Chrome/User Data/Default/History", 999); // not a cache

        var closed = Environment(CleanupOs.Windows);
        var chrome = CleanupCatalog.For(closed).Single(r => r.Id == "browser.chrome");
        var finding = await chrome.MeasureAsync(closed, CancellationToken.None);
        Assert.Equal(500, finding.Size);
        Assert.False(finding.IsEmpty);
        Assert.Null(finding.RunningProgram);

        var open = Environment(CleanupOs.Windows, running: name => name == "chrome");
        finding = await chrome.MeasureAsync(open, CancellationToken.None);
        Assert.Equal("Google Chrome", finding.RunningProgram);
        Assert.True(finding.IsEmpty);
    }

    [Fact]
    public async Task The_macOS_caches_leave_the_browsers_to_their_own_rules()
    {
        var env = Environment(CleanupOs.MacOS);
        Write("home/Library/Caches/com.example.app/blob", 70);
        Write("home/Library/Caches/Google/Chrome/Default/Cache/x", 300);
        Write("home/Library/Logs/DiagnosticReports/app.crash", 5);

        var rules = CleanupCatalog.For(env);
        Assert.DoesNotContain(rules, r => r.Id.StartsWith("win.", StringComparison.Ordinal));
        var caches = await rules.Single(r => r.Id == "mac.caches").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(70, caches.Size);
        var chrome = await rules.Single(r => r.Id == "browser.chrome").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(300, chrome.Size);
        var logs = await rules.Single(r => r.Id == "mac.logs").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(5, logs.Size);
    }

    [Fact]
    public async Task The_trash_is_offered_only_when_the_system_has_one_and_is_off_at_first()
    {
        Assert.DoesNotContain(CleanupCatalog.For(Environment(CleanupOs.Linux)), r => r.Category == CleanupCategory.Trash);
        var env = Environment(CleanupOs.Linux, trash: () => (2048, 3));
        var trash = CleanupCatalog.For(env).Single(r => r.Category == CleanupCategory.Trash);
        var finding = await trash.MeasureAsync(env, CancellationToken.None);
        Assert.Equal(2048, finding.Size);
        Assert.Equal(3, finding.Files);
        Assert.False(new CleanupOptions().IsChosen(trash));
        Assert.True(new CleanupOptions().IsChosen(CleanupCatalog.For(env).Single(r => r.Id == "linux.cache")));
        var options = new CleanupOptions();
        options.Choices["trash"] = true;
        Assert.True(options.Clone().IsChosen(trash));
    }

    [Fact]
    public void Nothing_outside_a_root_nor_a_protected_folder_is_ever_deleted()
    {
        var env = Environment(CleanupOs.Linux);
        var cache = Path.Combine(Home, ".cache");
        Assert.True(CleanupSafety.IsSafe(Path.Combine(cache, "thumbnails"), cache, env));
        Assert.False(CleanupSafety.IsSafe(cache, cache, env)); // the root itself stays
        Assert.False(CleanupSafety.IsSafe(Path.Combine(cache, "..", "Documents"), cache, env));
        Assert.False(CleanupSafety.IsSafe(Path.Combine(_root, "elsewhere"), cache, env));
        Assert.False(CleanupSafety.IsSafe(Home, _root, env)); // a protected folder
        Assert.False(CleanupSafety.IsSafe(Path.Combine(_root), Path.GetTempPath(), env)); // holds a protected folder
    }

    [Fact]
    public void Folder_patterns_expand_to_the_folders_there()
    {
        Directory.CreateDirectory(Path.Combine(_root, "p", "a", "cache2"));
        Directory.CreateDirectory(Path.Combine(_root, "p", "b", "cache2"));
        Directory.CreateDirectory(Path.Combine(_root, "p", "c"));
        var found = CleanupPaths.Expand([Path.Combine(_root, "p", "*", "cache2"), Path.Combine(_root, "missing", "*")]).ToList();
        Assert.Equal(2, found.Count);
        Assert.All(found, f => Assert.EndsWith("cache2", f, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_scanner_measures_every_rule()
    {
        var env = Environment(CleanupOs.Linux, trash: () => (10, 1));
        Write("home/.cache/fontconfig/x", 40);
        var seen = new List<string>();
        var findings = await CleanupScanner.ScanAsync(CleanupCatalog.For(env), env, f => { lock (seen) { seen.Add(f.Rule.Id); } }, CancellationToken.None);
        Assert.Equal(CleanupCatalog.For(env).Count, findings.Count);
        Assert.Equal(findings.Count, seen.Count);
        Assert.Equal(40, findings.Single(f => f.Rule.Id == "linux.cache").Size);
    }
}
