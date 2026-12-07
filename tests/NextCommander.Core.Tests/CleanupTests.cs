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
        SystemRoot = Path.Combine(_root, "system"),
        WindowsFolder = os == CleanupOs.Windows ? Path.Combine(_root, "system", "Windows") : string.Empty,
        SystemDrive = os == CleanupOs.Windows ? Path.Combine(_root, "system") : string.Empty,
        ProgramData = os == CleanupOs.Windows ? Path.Combine(_root, "system", "ProgramData") : string.Empty,
        FindProgram = _ => null,
        Run = (_, _, _) => throw new InvalidOperationException("No program runs in these tests."),
    };

    private string Write(string relative, int bytes, DateTime? time = null, string? text = null)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (text is null)
        {
            File.WriteAllBytes(path, new byte[bytes]);
        }
        else
        {
            File.WriteAllText(path, text);
        }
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

    private const string PnpUtil = """
        Microsoft PnP Utility

        Published Name:     oem12.inf
        Original Name:      iigd_dch.inf
        Provider Name:      Intel Corporation
        Class Name:         Display adapters
        Class GUID:         {4d36e968-e325-11ce-bfc1-08002be10318}
        Driver Version:     06/21/2020 27.20.100.8280
        Signer Name:        Microsoft Windows Hardware Compatibility Publisher

        Published Name:     oem40.inf
        Original Name:      iigd_dch.inf
        Provider Name:      Intel Corporation
        Class Name:         Display adapters
        Class GUID:         {4d36e968-e325-11ce-bfc1-08002be10318}
        Driver Version:     03/14/2024 31.0.101.5333
        Signer Name:        Microsoft Windows Hardware Compatibility Publisher

        Yayımlanan Ad:      oem7.inf
        Özgün Ad:           rtwlane.inf
        Sağlayıcı Adı:      Realtek
        Sınıf Adı:          Ağ bağdaştırıcıları
        Sınıf GUID'si:      {4d36e972-e325-11ce-bfc1-08002be10318}
        Sürücü Sürümü:      21.11.2023 2024.0.10.123
        İmzalayan Adı:      Microsoft Windows Hardware Compatibility Publisher
        """;

    [Fact]
    public void Old_drivers_are_the_older_versions_of_the_same_package_in_any_language()
    {
        var drivers = CleanupCatalog.ParseDrivers(PnpUtil);
        Assert.Equal(["oem12.inf", "oem40.inf", "oem7.inf"], drivers.Select(d => d.Published));
        Assert.Equal(new Version(2024, 0, 10, 123), drivers[2].Version); // Turkish labels and date
        Assert.Equal("Realtek", drivers[2].Provider);
        var old = Assert.Single(CleanupCatalog.OldDrivers(drivers));
        Assert.Equal("oem12.inf", old.Published); // the newer Intel package stays, the only Realtek one too
    }

    [Fact]
    public void The_outputs_of_the_systems_programs_are_read()
    {
        Assert.Equal(["linux-image-6.8.0-45-generic", "linux-modules-6.8.0-45-generic", "libfoo1:amd64"], CleanupCatalog.ParseAutoremove("""
            Reading package lists...
            The following packages will be REMOVED:
              linux-image-6.8.0-45-generic*
            Purg linux-image-6.8.0-45-generic [6.8.0-45.45]
            Purg linux-modules-6.8.0-45-generic [6.8.0-45.45]
            Remv libfoo1:amd64 [1.2-3]
            """));
        Assert.Equal([("core22", "1586"), ("firefox", "4848")], CleanupCatalog.ParseDisabledSnaps("""
            Name      Version   Rev    Tracking       Publisher   Notes
            core22    20240809  1586   latest/stable  canonical✓  base,disabled
            core22    20241001  1663   latest/stable  canonical✓  base
            firefox   130.0     4848   latest/stable  mozilla✓    disabled
            firefox   131.0     4955   latest/stable  mozilla✓    -
            """));
        Assert.Equal(["2026-12-01-101010", "2026-12-06-221500"], CleanupCatalog.ParseSnapshotDates("Snapshot dates for all disks:\n2026-12-01-101010\n2026-12-06-221500\n"));
        Assert.True(CleanupCatalog.IsRotatedLog("syslog.1"));
        Assert.True(CleanupCatalog.IsRotatedLog("kern.log.2.gz"));
        Assert.True(CleanupCatalog.IsRotatedLog("system.log.0.bz2"));
        Assert.True(CleanupCatalog.IsRotatedLog("dpkg.log.old"));
        Assert.False(CleanupCatalog.IsRotatedLog("syslog"));
        Assert.False(CleanupCatalog.IsRotatedLog("Xorg.0.log"));
    }

    [Fact]
    public async Task System_rules_measure_through_the_programs_and_the_helper_runs_only_them()
    {
        var calls = new List<string>();
        var env = Environment(CleanupOs.Linux) with
        {
            FindProgram = name => name is "snap" or "apt-get" or "dpkg-query" ? "/usr/bin/" + name : null,
            Run = (program, arguments, _) =>
            {
                var line = Path.GetFileName(program) + " " + string.Join(' ', arguments);
                lock (calls)
                {
                    calls.Add(line);
                }
                return Task.FromResult(line switch
                {
                    "snap list --all" => (0, "Name Version Rev Tracking Publisher Notes\nfirefox 130.0 4848 latest/stable mozilla disabled\n"),
                    "apt-get -s autoremove --purge" => (0, "Purg linux-image-6.8.0-45-generic [6.8.0-45.45]\n"),
                    _ when line.StartsWith("dpkg-query", StringComparison.Ordinal) => (0, "linux-image-6.8.0-45-generic\t14000\n"),
                    _ => (0, string.Empty),
                });
            },
        };
        Write("system/var/lib/snapd/snaps/firefox_4848.snap", 2500);
        Write("system/var/log/syslog.1", 700);
        Write("system/var/log/apt/history.log.2.gz", 300);
        Write("system/var/log/syslog", 999);
        Write("system/var/cache/apt/archives/vim_9.1.deb", 4000);
        Write("system/var/cache/apt/archives/lock", 0);
        Write("home/.cache/x/y", 10);

        var rules = CleanupCatalog.For(env);
        Assert.Contains(rules, r => r.Id == "linux.snap");
        Assert.DoesNotContain(rules, r => r.Id is "linux.dnf" or "linux.pacman" or "linux.journal"); // not installed
        var findings = (await CleanupScanner.ScanAsync(rules, env, null, CancellationToken.None)).ToDictionary(f => f.Rule.Id);
        Assert.Same(rules.Single(r => r.Id == "linux.snap"), findings["linux.snap"].Rule);
        Assert.Equal(2500, findings["linux.snap"].Size);
        Assert.Equal("firefox (4848)", findings["linux.snap"].Items[0].Label);
        Assert.Equal(14000 * 1024, findings["linux.autoremove"].Size);
        Assert.Equal(4000, findings["linux.apt"].Size);
        Assert.Equal(1000, findings["linux.rotatedlogs"].Size); // the rotated ones, deep inside too; not syslog itself
        Assert.All(rules.Where(r => r.Id.StartsWith("linux.", StringComparison.Ordinal) && r.Id != "linux.cache"), r => Assert.Equal(CleanupScope.System, r.Scope));

        calls.Clear();
        var errors = await CleanupRunner.RunSystemAsync(env, ["linux.snap", "linux.apt", "linux.rotatedlogs", "linux.cache", "no.such.rule"], CancellationToken.None);
        Assert.Empty(errors);
        Assert.Contains("snap remove firefox --revision=4848", calls);
        Assert.Contains("apt-get clean", calls);
        Assert.DoesNotContain(calls, c => c.Contains("autoremove -y", StringComparison.Ordinal) || c.StartsWith("apt-get -y", StringComparison.Ordinal)); // not asked for
        Assert.False(File.Exists(Path.Combine(_root, "system", "var", "log", "syslog.1")));
        Assert.False(File.Exists(Path.Combine(_root, "system", "var", "log", "apt", "history.log.2.gz")));
        Assert.True(File.Exists(Path.Combine(_root, "system", "var", "log", "syslog")));
        Assert.True(File.Exists(Path.Combine(Home, ".cache", "x", "y"))); // a user rule: never through the helper
    }

    [Fact]
    public async Task Windows_system_rules_and_the_driver_store()
    {
        var env = Environment(CleanupOs.Windows) with
        {
            FindProgram = name => name == "pnputil" ? "pnputil.exe" : null,
            Run = (_, arguments, _) => Task.FromResult(arguments[0] == "/enum-drivers" ? (0, PnpUtil) : (0, string.Empty)),
        };
        var repository = Path.Combine("system", "Windows", "System32", "DriverStore", "FileRepository");
        Write(Path.Combine(repository, "iigd_dch.inf_amd64_aaa", "iigd_dch.inf"), 40, null, "DriverVer = 06/21/2020,27.20.100.8280");
        Write(Path.Combine(repository, "iigd_dch.inf_amd64_aaa", "igd.dll"), 9000);
        Write(Path.Combine(repository, "iigd_dch.inf_amd64_bbb", "iigd_dch.inf"), 40, null, "DriverVer = 03/14/2024,31.0.101.5333");
        Write("system/Windows/MEMORY.DMP", 800);
        Write("system/Windows/notepad.exe", 50);
        Write("system/Windows.old/Windows/x.dll", 600);
        Write("system/Users/someone/file", 5);

        var rules = CleanupCatalog.For(env);
        var drivers = await rules.Single(r => r.Id == "win.drivers").MeasureAsync(env, CancellationToken.None);
        var old = Assert.Single(drivers.Items);
        Assert.Equal("oem12.inf", old.Argument);
        Assert.Equal(9000 + "DriverVer = 06/21/2020,27.20.100.8280".Length, old.Size);
        Assert.Equal(CleanupRisk.Review, drivers.Rule.Risk);
        var dumps = await rules.Single(r => r.Id == "win.memorydumps").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(["MEMORY.DMP"], dumps.Items.Select(i => Path.GetFileName(i.Path)));
        var windowsOld = await rules.Single(r => r.Id == "win.windowsold").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(["Windows.old"], windowsOld.Items.Select(i => Path.GetFileName(i.Path)));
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
