using NextCommander.Core.Cleanup;
using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

public sealed class PrivateTempTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "nc-privtemp-" + Guid.NewGuid().ToString("N"));

    public PrivateTempTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_base, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [Fact]
    public void Names_are_unpredictable_and_distinct()
    {
        var a = PrivateTemp.Name("nc-x");
        var b = PrivateTemp.Name("nc-x");
        Assert.NotEqual(a, b);
        Assert.StartsWith("nc-x-", a);
        Assert.True(a.Length >= "nc-x-".Length + 32);
    }

    [Fact]
    public void Folder_and_file_path_live_under_the_root()
    {
        var folder = PrivateTemp.Folder("nc-test");
        try
        {
            Assert.True(Directory.Exists(folder));
            Assert.StartsWith(PrivateTemp.Root, folder, StringComparison.Ordinal);
            var file = PrivateTemp.FilePath("nc-test", ".txt");
            Assert.EndsWith(".txt", file);
            Assert.StartsWith(PrivateTemp.Root, file, StringComparison.Ordinal);
            Assert.False(File.Exists(file));
            File.WriteAllText(Path.Combine(folder, "a.txt"), "x");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Resolved_root_is_owner_only_on_unix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var root = PrivateTemp.ResolveRoot(_base);
        Assert.StartsWith(_base, root, StringComparison.Ordinal);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(root));
    }

    [Fact]
    public void A_world_writable_root_is_narrowed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var root = Path.Combine(_base, "NextCommander", "tmp");
        Directory.CreateDirectory(root);
        File.SetUnixFileMode(root, (UnixFileMode)0x1FF);
        var resolved = PrivateTemp.ResolveRoot(_base);
        Assert.Equal(root, resolved);
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(resolved));
    }

    [Fact]
    public void A_symlinked_root_is_refused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var target = Path.Combine(_base, "elsewhere");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.Combine(_base, "NextCommander"));
        Directory.CreateSymbolicLink(Path.Combine(_base, "NextCommander", "tmp"), target);
        var resolved = PrivateTemp.ResolveRoot(_base);
        Assert.NotEqual(Path.Combine(_base, "NextCommander", "tmp"), resolved);
        Assert.NotEqual(target, resolved);
        Directory.Delete(resolved, recursive: true);
    }

    [Fact]
    public async Task Cleanup_scans_the_private_folder_and_the_cache_rule_leaves_it()
    {
        var home = Path.Combine(_base, "home");
        var cache = Path.Combine(home, ".cache");
        var own = Path.Combine(cache, "NextCommander", "tmp");
        Directory.CreateDirectory(own);
        var stale = Path.Combine(own, "nc-patch-old");
        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "a.txt"), "12345");
        Directory.SetLastWriteTime(Path.Combine(stale, "a.txt"), new DateTime(2026, 12, 1));
        Directory.SetLastWriteTime(stale, new DateTime(2026, 12, 1));
        Directory.CreateDirectory(Path.Combine(cache, "NextCommander", "keep"));
        var env = new CleanupEnvironment
        {
            Os = CleanupOs.Linux,
            Home = home,
            Temp = Path.Combine(_base, "tmp"),
            OwnTemp = own,
            CacheHome = cache,
            Protected = [home],
            Now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Local),
        };
        Directory.CreateDirectory(env.Temp);
        var rules = CleanupCatalog.For(env);

        var ownTemp = await rules.Single(r => r.Id == "app.temp").MeasureAsync(env, CancellationToken.None);
        Assert.Contains(ownTemp.Items, i => i.Path == stale);

        var caches = await rules.Single(r => r.Id == "linux.cache").MeasureAsync(env, CancellationToken.None);
        Assert.DoesNotContain(caches.Items, i => Path.GetFileName(i.Path) == "NextCommander");
    }
}
