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
        // the system's own separator: the cleanup reports full paths as the system spells them ("\" on Windows)
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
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

    /// <summary>
    /// What <c>pnputil /enum-devices /drivers</c> says of a graphics card (shortened from a real one, 7 December 2026):
    /// its driver, the extension drivers active with it, the packages that would only match; then a device with Turkish
    /// labels whose older driver version is the one installed.
    /// </summary>
    private const string PnpDevices = """
        Microsoft PnP Utility

        Instance ID:                PCI\VEN_8086&DEV_46A6&SUBSYS_0B011028&REV_0C\3&11583659&0&10
        Device Description:         Intel(R) Iris(R) Xe Graphics
        Class Name:                 Display
        Status:                     Started
        Driver Name:                oem276.inf
        Extension Driver Names:     oem49.inf
                                    oem50.inf
        Matching Drivers:
            Driver Name:            oem276.inf
            Original Name:          iigd_dch.inf
            Driver Status:          Best Ranked / Installed

            Driver Name:            oem49.inf
            Original Name:          iigd_ext.inf
            Driver Status:          Best Ranked / Installed / Extension

            Driver Name:            oem6.inf
            Original Name:          iigd_dch.inf
            Driver Status:          Outranked

        Örnek Kimliği:              USB\VID_27C6&PID_6594\UID0014C2B6
        Cihaz Açıklaması:           Goodix MOC Fingerprint
        Sürücü Adı:                 oem141.inf
        Eşleşen Sürücüler:
            Sürücü Adı:             oem141.inf
            Sürücü Adı:             oem300.inf
        """;

    private const string PnpPackages = """
        Published Name:     oem276.inf
        Original Name:      iigd_dch.inf
        Provider Name:      Intel Corporation
        Class Name:         Display
        Driver Version:     09/03/2026 32.0.101.7092

        Published Name:     oem6.inf
        Original Name:      iigd_dch.inf
        Provider Name:      Intel Corporation
        Class Name:         Display
        Driver Version:     09/03/2026 32.0.101.7092

        Published Name:     oem49.inf
        Original Name:      iigd_ext.inf
        Provider Name:      Intel Corporation
        Class Name:         Extension
        Driver Version:     02/22/2022 30.0.101.1314

        Published Name:     oem50.inf
        Original Name:      iigd_ext.inf
        Provider Name:      Intel Corporation
        Class Name:         Extension
        Driver Version:     07/21/2022 31.0.101.3301

        Published Name:     oem141.inf
        Original Name:      goodixmocusb.inf
        Provider Name:      Goodix
        Class Name:         Biometric
        Driver Version:     01/01/2022 3.4.39.490

        Published Name:     oem300.inf
        Original Name:      goodixmocusb.inf
        Provider Name:      Goodix
        Class Name:         Biometric
        Driver Version:     01/01/2024 3.5.0.1

        Published Name:     oem63.inf
        Original Name:      ibtusb.inf
        Provider Name:      Intel Corporation
        Class Name:         Bluetooth
        Driver Version:     01/01/2023 24.80.0.2

        Published Name:     oem64.inf
        Original Name:      ibtusb.inf
        Provider Name:      Intel Corporation
        Class Name:         Bluetooth
        Driver Version:     01/01/2024 24.90.0.1
        """;

    [Fact]
    public void Drivers_a_device_uses_are_never_offered()
    {
        var active = CleanupCatalog.ActiveDrivers(PnpDevices);
        Assert.Equal(["oem141.inf", "oem276.inf", "oem49.inf", "oem50.inf"], active.Order(StringComparer.Ordinal));
        // without knowing them every older package was offered, and pnputil refused those in use
        var packages = CleanupCatalog.ParseDrivers(PnpPackages);
        Assert.Equal(["oem49.inf", "oem141.inf", "oem63.inf"], CleanupCatalog.OldDrivers(packages).Select(p => p.Published).Where(p => p != "oem6.inf" && p != "oem276.inf"));
        // the extension drivers are all active, the older Goodix version is the one installed, of the two of the same
        // version the copy no device uses goes: what is left can really be deleted
        Assert.Equal(["oem6.inf", "oem63.inf"], CleanupCatalog.OldDrivers(packages, active).Select(p => p.Published).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_driver_rule_asks_which_drivers_are_in_use()
    {
        var env = Environment(CleanupOs.Windows) with
        {
            FindProgram = name => name == "pnputil" ? "pnputil.exe" : null,
            Run = (_, arguments, _) => Task.FromResult(arguments[0] switch
            {
                "/enum-drivers" => (0, PnpPackages),
                "/enum-devices" => (0, PnpDevices),
                _ => (1, string.Empty),
            }),
        };
        var found = await CleanupCatalog.For(env).Single(r => r.Id == "win.drivers").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(["oem6.inf", "oem63.inf"], found.Items.Select(i => i.Argument).Order(StringComparer.Ordinal));

        // an older Windows without /enum-devices: the older packages as before (pnputil still refuses those in use)
        var older = env with { Run = (_, arguments, _) => Task.FromResult(arguments[0] == "/enum-drivers" ? (0, PnpPackages) : (1, "invalid")) };
        Assert.Equal(4, (await CleanupCatalog.For(older).Single(r => r.Id == "win.drivers").MeasureAsync(older, CancellationToken.None)).Items.Count);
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
    public async Task Old_system_temp_files_leave_the_private_temp_folders_of_services()
    {
        var env = Environment(CleanupOs.Linux);
        var old = new DateTime(2026, 10, 1);
        Write("system/var/tmp/old-build/a.o", 500, old);
        Write("system/var/tmp/systemd-private-0123abc-chrony.service-Wzvhfl/tmp/x", 40, old);
        Directory.SetLastWriteTime(Path.Combine(_root, "system", "var", "tmp", "old-build"), old);
        Directory.SetLastWriteTime(Path.Combine(_root, "system", "var", "tmp", "systemd-private-0123abc-chrony.service-Wzvhfl", "tmp"), old);
        Directory.SetLastWriteTime(Path.Combine(_root, "system", "var", "tmp", "systemd-private-0123abc-chrony.service-Wzvhfl"), old);

        var rule = CleanupCatalog.For(env).Single(r => r.Id == "linux.vartmp");
        var finding = await rule.MeasureAsync(env, CancellationToken.None);
        Assert.Equal(["old-build"], finding.Items.Select(i => Path.GetFileName(i.Path)));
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

    [Fact]
    public async Task Build_output_is_taken_only_from_projects_not_changed_for_a_while()
    {
        var env = Environment(CleanupOs.MacOS) with { ProjectAge = TimeSpan.FromDays(3) };
        Write("home/Projects/web/package.json", 10);
        Write("home/Projects/web/src/app.js", 10);
        Write("home/Projects/web/node_modules/lib/index.js", 500);
        Write("home/Projects/web/node_modules/lib/node_modules/deep/package.json", 5); // inside an output: not a project
        Write("home/Projects/busy/package.json", 10);
        Write("home/Projects/busy/src/new.js", 10, env.Now.AddHours(-1)); // changed lately
        Write("home/Projects/busy/node_modules/x.js", 300);
        Write("home/Projects/group/app/App.csproj", 10);
        Write("home/Projects/group/app/bin/Debug/App.dll", 200);
        Write("home/Projects/group/app/obj/project.assets.json", 100);
        Write("home/Projects/notes/build/keep.md", 70); // no Gradle beside it: the user's own folder
        Write("home/Projects/notes/readme.md", 10);
        Write("home/Projects/rust/Cargo.toml", 10);
        Write("home/Projects/rust/target/debug/app", 400, env.Now.AddHours(-1)); // the output's own time does not count
        Write("home/Projects/.hidden/package.json", 10);
        Write("home/Projects/.hidden/node_modules/a.js", 900);
        Write("home/elsewhere/package.json", 10);
        Write("home/elsewhere/node_modules/a.js", 900);

        var rule = CleanupCatalog.For(env).Single(r => r.Id == "dev.projects");
        Assert.True(rule.FindsFiles);
        Assert.Equal(CleanupRisk.Review, rule.Risk);
        var found = await rule.MeasureAsync(env, CancellationToken.None);
        var names = found.Items.Select(i => Path.GetRelativePath(Path.Combine(Home, "Projects"), i.Path).Replace('\\', '/')).Order().ToList();
        Assert.Equal(["group/app/bin", "group/app/obj", "rust/target", "web/node_modules"], names);
        Assert.Equal(1205, found.Size);

        // the folders of the settings instead of the usual ones
        var chosen = env with { ProjectFolders = [Path.Combine(Home, "elsewhere")] };
        var other = await CleanupCatalog.For(chosen).Single(r => r.Id == "dev.projects").MeasureAsync(chosen, CancellationToken.None);
        Assert.Equal([Path.Combine(Home, "elsewhere", "node_modules")], other.Items.Select(i => i.Path).ToList());
    }

    [Fact]
    public void The_usual_project_folders_are_found_once_by_their_real_names()
    {
        Directory.CreateDirectory(Path.Combine(Home, "Projects"));
        Directory.CreateDirectory(Path.Combine(Home, "src"));
        Directory.CreateDirectory(Path.Combine(Home, "Music"));
        Directory.CreateDirectory(Path.Combine(Home, "source", "repos"));
        var folders = CleanupCatalog.DefaultProjectFolders(Home).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["Projects", "source", "src"], folders);
        Assert.Empty(CleanupCatalog.DefaultProjectFolders(Path.Combine(_root, "missing")));
    }

    [Fact]
    public async Task Developer_caches_have_their_own_rules_and_leave_the_app_caches()
    {
        var env = Environment(CleanupOs.MacOS);
        Write("home/Library/Caches/pip/http/a", 60);
        Write("home/Library/Caches/go-build/00/b", 40);
        Write("home/Library/Caches/Homebrew/downloads/c.tar.gz", 80);
        Write("home/Library/Caches/com.example.app/d", 10);
        Write("home/.npm/_cacache/content-v2/e", 30);
        Write("home/.nuget/packages/newtonsoft.json/13.0.1/f.nupkg", 90);
        Write("home/Library/Developer/Xcode/DerivedData/App-abc/Build/g", 120);
        Write("home/Library/Developer/Xcode/Archives/2026-11-01/App.xcarchive/h", 15);

        var rules = CleanupCatalog.For(env);
        async Task<long> Size(string id) => (await rules.Single(r => r.Id == id).MeasureAsync(env, CancellationToken.None)).Size;
        Assert.Equal(10, await Size("mac.caches"));
        Assert.Equal(60, await Size("dev.pip"));
        Assert.Equal(40, await Size("dev.go"));
        Assert.Equal(80, await Size("dev.homebrew"));
        Assert.Equal(30, await Size("dev.npm"));
        Assert.Equal(90, await Size("dev.nuget"));
        Assert.Equal(120, await Size("dev.deriveddata"));
        Assert.Equal(15, await Size("dev.archives"));
        Assert.Equal(CleanupDelete.Trash, rules.Single(r => r.Id == "dev.archives").Delete);
        Assert.All(rules.Where(r => r.Id.StartsWith("dev.", StringComparison.Ordinal)), r => Assert.Equal(CleanupCategory.Developer, r.Category));
        Assert.All(rules.Where(r => r.Id.StartsWith("dev.", StringComparison.Ordinal)), r => Assert.Equal(CleanupScope.User, r.Scope));

        // without the programs there is no rule for Docker nor the simulators; Windows has no Homebrew nor Xcode
        Assert.DoesNotContain(rules, r => r.Id is "dev.docker" or "dev.simulators");
        Assert.DoesNotContain(CleanupCatalog.For(Environment(CleanupOs.Windows)), r => r.Id is "dev.homebrew" or "dev.deriveddata");
    }

    [Fact]
    public void Dockers_and_the_simulators_outputs_are_read()
    {
        const string df = """
            {"Active":"1","Reclaimable":"1.234GB (40%)","Size":"3.1GB","TotalCount":"5","Type":"Images"}
            {"Active":"1","Reclaimable":"512MB (90%)","Size":"600MB","TotalCount":"3","Type":"Containers"}
            {"Active":"0","Reclaimable":"2GB (100%)","Size":"2GB","TotalCount":"2","Type":"Local Volumes"}
            {"Active":"0","Reclaimable":"0B","Size":"0B","TotalCount":"0","Type":"Build Cache"}
            not json
            """;
        var usage = CleanupCatalog.ParseDockerUsage(df);
        Assert.Equal([("Images", 1_234_000_000L), ("Containers", 512_000_000L)], usage.Select(u => (u.Type, u.Reclaimable)));
        Assert.Equal(12_500, CleanupCatalog.DockerSize("12.5kB"));
        Assert.Equal(0, CleanupCatalog.DockerSize("n/a"));

        const string simctl = """
            {"devices":{
              "com.apple.CoreSimulator.SimRuntime.iOS-16-4":[
                {"dataPath":"/x/A","dataPathSize":1000,"udid":"A","isAvailable":false,"name":"iPhone 14","availabilityError":"runtime profile not found"},
                {"udid":"B","isAvailable":true,"name":"iPhone 15"}],
              "com.apple.CoreSimulator.SimRuntime.watchOS-9-0":[{"udid":"C","isAvailable":false,"name":"Apple Watch"}]}}
            """;
        var simulators = CleanupCatalog.ParseSimulators(simctl);
        Assert.Equal(["iPhone 14 iOS 16.4 A 1000", "Apple Watch watchOS 9.0 C -1"], simulators.Select(s => $"{s.Name} {s.Runtime} {s.Udid} {s.Size}"));
        Assert.Empty(CleanupCatalog.ParseSimulators("not json"));
    }

    [Fact]
    public async Task Docker_is_measured_and_pruned_through_its_program()
    {
        var calls = new List<string>();
        var env = Environment(CleanupOs.Linux) with
        {
            FindProgram = name => name == "docker" ? "/usr/bin/docker" : null,
            Run = (program, arguments, _) =>
            {
                calls.Add(string.Join(' ', arguments));
                return Task.FromResult(arguments[1] == "df"
                    ? (0, """{"Reclaimable":"2GB (50%)","Type":"Images"}""" + "\n" + """{"Reclaimable":"1MB","Type":"Build Cache"}""")
                    : (0, "Total reclaimed space: 2GB"));
            },
        };
        var rule = CleanupCatalog.For(env).Single(r => r.Id == "dev.docker");
        Assert.False(rule.FindsFiles);
        var found = await rule.MeasureAsync(env, CancellationToken.None);
        Assert.Same(rule, found.Rule);
        Assert.Equal(["Images no container uses", "Build cache"], found.Items.Select(i => i.Label));
        Assert.Equal(2_001_000_000, found.Size);
        Assert.Empty(await rule.CleanAsync(env, found, CancellationToken.None));
        Assert.Equal(["system df --format {{json .}}", "system prune --all --force"], calls);

        // a Docker that is not running finds nothing
        var stopped = env with { Run = (_, _, _) => Task.FromResult((1, "Cannot connect to the Docker daemon")) };
        var nothing = await CleanupCatalog.For(stopped).Single(r => r.Id == "dev.docker").MeasureAsync(stopped, CancellationToken.None);
        Assert.True(nothing.IsEmpty);
        Assert.Null(nothing.Problem);

        // a user outside the docker group is told why nothing was found
        var refused = env with { Run = (_, _, _) => Task.FromResult((1, "permission denied while trying to connect to the docker API at unix:///var/run/docker.sock")) };
        var problem = await CleanupCatalog.For(refused).Single(r => r.Id == "dev.docker").MeasureAsync(refused, CancellationToken.None);
        Assert.True(problem.IsEmpty);
        Assert.Equal(CleanupCatalog.DockerPermissionProblem, problem.Problem);
    }

    [Fact]
    public async Task Old_installers_and_large_old_files_are_picked_from_the_home_folder()
    {
        var env = Environment(CleanupOs.MacOS) with { DownloadAge = TimeSpan.FromDays(3), LargeFileSize = 1000, LargeFileAge = TimeSpan.FromDays(3) };
        Write("home/Downloads/Setup.DMG", 5000);
        Write("home/Downloads/tool.msi", 50);
        Write("home/Downloads/fresh.pkg", 50, env.Now.AddHours(-1));
        Write("home/Downloads/photo.jpg", 50);
        Write("home/Downloads/video.mov", 2000);
        Write("home/Movies/old.mp4", 3000);
        Write("home/Movies/new.mp4", 3000, env.Now.AddDays(-1));
        Write("home/Movies/small.mp4", 999);
        Write("home/Library/Caches/big.bin", 9000);         // the system's folder
        Write("home/.vagrant/box.img", 9000);                // hidden
        Write("home/Pictures/Photos Library.photoslibrary/originals/a.heic", 9000); // a package
        Write("home/Projects/web/node_modules/big.bin", 9000); // build output: its own rule

        var rules = CleanupCatalog.For(env);
        var installers = await rules.Single(r => r.Id == "large.installers").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(["Setup.DMG", "tool.msi"], installers.Items.Select(i => Path.GetFileName(i.Path)).Order());
        var large = rules.Single(r => r.Id == "large.files");
        Assert.True(large.PicksItems && large.FindsFiles);
        Assert.Equal(CleanupDelete.Trash, large.Delete);
        Assert.Equal(CleanupRisk.Review, large.Risk);
        var found = await large.MeasureAsync(env, CancellationToken.None);
        // the installer is the other rule's
        Assert.Equal(["old.mp4", "video.mov"], found.Items.Select(i => Path.GetFileName(i.Path)).Order());
        Assert.Equal(5000, found.Size);
    }

    [Fact]
    public async Task Device_backups_are_named_by_their_device()
    {
        var env = Environment(CleanupOs.MacOS);
        var backup = Path.Combine(Home, "Library", "Application Support", "MobileSync", "Backup", "00008110-001A");
        Write(Path.Combine(backup, "Manifest.db"), 4000);
        Write(Path.Combine(backup, "Info.plist"), 0, text: """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict>
              <key>Build Version</key><string>22A3354</string>
              <key>Device Name</key><string>Ayşe&apos;s iPhone</string>
              <key>Last Backup Date</key><date>2026-11-02T09:15:00Z</date>
            </dict></plist>
            """);
        Write("home/Library/Application Support/MobileSync/Backup/.DS_Store", 10);
        var found = await CleanupCatalog.For(env).Single(r => r.Id == "large.iosbackups").MeasureAsync(env, CancellationToken.None);
        var item = Assert.Single(found.Items);
        Assert.Equal("Ayşe's iPhone · 2026-11-02", item.Label);
        Assert.True(item.IsDirectory);
        Assert.Null(CleanupCatalog.BackupDevice(Path.Combine(_root, "nothing")));
        Assert.DoesNotContain(CleanupCatalog.For(Environment(CleanupOs.Linux)), r => r.Id == "large.iosbackups");
    }

    [Fact]
    public void Pacmans_cache_keeps_the_two_newest_versions_of_each_package()
    {
        var day = new DateTime(2026, 11, 1);
        Write("system/var/cache/pacman/pkg/foo-1.0-1-x86_64.pkg.tar.zst", 100, day);
        Write("system/var/cache/pacman/pkg/foo-1.0-1-x86_64.pkg.tar.zst.sig", 5, day);
        Write("system/var/cache/pacman/pkg/foo-1.1-1-x86_64.pkg.tar.zst", 100, day.AddDays(1));
        Write("system/var/cache/pacman/pkg/foo-1.2-1-x86_64.pkg.tar.zst", 100, day.AddDays(2));
        Write("system/var/cache/pacman/pkg/foo-1.0-1-any.pkg.tar.zst", 100, day); // another architecture
        Write("system/var/cache/pacman/pkg/lib32-gcc-libs-14.1-1-x86_64.pkg.tar.zst", 100, day);
        Write("system/var/cache/pacman/pkg/download-abc.part", 100, day);

        Assert.Equal("lib32-gcc-libs", CleanupCatalog.PacmanPackageName("lib32-gcc-libs-14.1-1-x86_64.pkg.tar.zst"));
        Assert.Null(CleanupCatalog.PacmanPackageName("foo-1.0-1-x86_64.pkg.tar.zst.sig"));
        var old = CleanupCatalog.OldPacmanPackages(Path.Combine(_root, "system", "var", "cache", "pacman", "pkg"), 2);
        var item = Assert.Single(old);
        Assert.Equal("foo-1.0-1-x86_64.pkg.tar.zst", Path.GetFileName(item.Path));
        Assert.Equal(105, item.Size); // with its signature
    }

    [Fact]
    public async Task Go_modules_flatpak_and_python_environments()
    {
        Write("gomod/cache/download/x.zip", 700);
        var env = Environment(CleanupOs.Linux) with
        {
            ProjectAge = TimeSpan.FromDays(3),
            FindProgram = name => name is "go" or "flatpak" ? "/usr/bin/" + name : null,
            Run = (program, arguments, _) => Task.FromResult(program.EndsWith("go", StringComparison.Ordinal)
                ? (0, Path.Combine(_root, "gomod") + "\n")
                : (0, arguments.Contains("--user") ? "" : "org.gnome.Platform\norg.freedesktop.Platform.GL.default\n")),
        };
        var rules = CleanupCatalog.For(env);
        var go = await rules.Single(r => r.Id == "dev.gomod").MeasureAsync(env, CancellationToken.None);
        Assert.Equal(700, go.Size);
        Assert.Equal(CleanupScope.User, go.Rule.Scope);
        Assert.True((await rules.Single(r => r.Id == "linux.flatpak.user").MeasureAsync(env, CancellationToken.None)).IsEmpty);
        var system = await rules.Single(r => r.Id == "linux.flatpak").MeasureAsync(env, CancellationToken.None);
        Assert.True(system.SizeUnknown);
        Assert.Equal(CleanupScope.System, system.Rule.Scope);

        Write("home/Projects/tool/requirements.txt", 10);
        Write("home/Projects/tool/.venv/pyvenv.cfg", 10);
        Write("home/Projects/tool/.venv/lib/site.py", 300);
        Write("home/Projects/notes/requirements.txt", 10);
        Write("home/Projects/notes/venv/readme.md", 300); // not a virtual environment: no pyvenv.cfg
        var projects = await rules.Single(r => r.Id == "dev.projects").MeasureAsync(env, CancellationToken.None);
        Assert.Equal([Path.Combine(Home, "Projects", "tool", ".venv")], projects.Items.Select(i => i.Path));
    }

    [Fact]
    public async Task Large_files_come_from_the_file_index_when_it_covers_the_home_folder()
    {
        var env = Environment(CleanupOs.Windows) with { LargeFileSize = 1000, LargeFileAge = TimeSpan.FromDays(3) };
        var big = Write("home/Videos/old.mkv", 3000);
        var asked = new List<(string Name, int Depth)>();
        var indexed = env with
        {
            IndexedLargeFiles = (root, size, before, skip, _) =>
            {
                Assert.Equal(Home, root);
                Assert.Equal(1000, size);
                asked.AddRange(new[] { ("AppData", 1), ("AppData", 2), (".git", 3), ("Photos.photoslibrary", 2) }.Where(f => skip(f.Item1, f.Item2)));
                // the index may be behind: a deleted file and one that is no longer large are checked on the disk
                return [big, Path.Combine(Home, "gone.iso"), Write("home/small.bin", 10)];
            },
        };
        var found = await CleanupCatalog.For(indexed).Single(r => r.Id == "large.files").MeasureAsync(indexed, CancellationToken.None);
        Assert.Equal([big], found.Items.Select(i => i.Path));
        Assert.Equal([("AppData", 1), (".git", 3), ("Photos.photoslibrary", 2)], asked);
    }

    [Fact]
    public async Task The_file_index_lists_large_old_files_without_the_skipped_folders()
    {
        var root = Path.Combine(_root, "indexed");
        var old = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Write("indexed/a/big.bin", 5000, old.ToLocalTime());
        Write("indexed/a/new.bin", 5000);
        Write("indexed/a/small.bin", 10, old.ToLocalTime());
        Write("indexed/Library/big.bin", 5000, old.ToLocalTime());
        // the index file in a folder of its own: the index leaves its folder out
        using var index = new NextCommander.Core.Search.LocalFileIndex([root], Path.Combine(_root, "index", "index.bin")) { WatchDelay = TimeSpan.FromHours(1), UsesWatchers = false };
        Assert.Null(index.LargeFiles(root, 1000, DateTime.UtcNow, (_, _) => false)); // not ready
        await index.StartAsync();
        var found = index.LargeFiles(root, 1000, new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc), (name, depth) => depth == 1 && name == "Library");
        Assert.Equal([Path.Combine(root, "a", "big.bin")], found);
        Assert.Null(index.LargeFiles(Path.Combine(_root, "elsewhere"), 1000, DateTime.UtcNow, (_, _) => false));
    }

    [Fact]
    public async Task Older_ide_caches_unused_android_images_pods_and_pycache()
    {
        var env = Environment(CleanupOs.MacOS) with { ProjectAge = TimeSpan.FromDays(3) };
        Write("home/Library/Caches/JetBrains/Rider2024.3/caches/a", 100);
        Write("home/Library/Caches/JetBrains/Rider2025.1/caches/b", 50);
        Write("home/Library/Caches/JetBrains/IntelliJIdea2025.1/c", 30);
        Write("home/Library/Caches/JetBrains/Toolbox/d", 10);
        Write("home/Library/Android/sdk/system-images/android-33/google_apis/arm64-v8a/system.img", 400);
        Write("home/Library/Android/sdk/system-images/android-34/google_apis/arm64-v8a/system.img", 500);
        Write("home/.android/avd/Pixel_8.avd/config.ini", 0, text: "hw.cpu.arch=arm64\nimage.sysdir.1=system-images/android-34/google_apis/arm64-v8a/\n");
        Write("home/.android/cache/x", 20);
        Write("home/Library/Caches/CocoaPods/Pods/Release/y", 70);
        Write("home/Projects/ios/Podfile", 10);
        Write("home/Projects/ios/Pods/Alamofire/z.swift", 80);
        Write("home/Projects/py/pyproject.toml", 10);
        Write("home/Projects/py/pkg/mod.py", 10);
        Write("home/Projects/py/pkg/__pycache__/mod.cpython-312.pyc", 15);

        var rules = CleanupCatalog.For(env);
        async Task<CleanupFinding> Measure(string id) => await rules.Single(r => r.Id == id).MeasureAsync(env, CancellationToken.None);
        var ides = await Measure("dev.jetbrains");
        Assert.Equal(["Rider2024.3"], ides.Items.Select(i => Path.GetFileName(i.Path)));
        Assert.Equal(0, (await Measure("mac.caches")).Size); // the developer rules have their caches
        var images = await Measure("dev.androidimages");
        Assert.Equal([Path.Combine(Home, "Library", "Android", "sdk", "system-images", "android-33", "google_apis", "arm64-v8a")], images.Items.Select(i => i.Path));
        Assert.Equal(20, (await Measure("dev.androidcache")).Size);
        Assert.Equal(70, (await Measure("dev.cocoapods")).Size);
        var projects = await Measure("dev.projects");
        Assert.Equal(["Pods", "__pycache__"], projects.Items.Select(i => Path.GetFileName(i.Path)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Old_kernels_of_apt_keep_the_running_and_the_newest()
    {
        // dpkg-query's lines: package, size in KB, status, separated by tabs (a raw literal keeps "\t" as two characters)
        var dpkg = """
            linux-image-6.8.0-31-generic|14000|ii
            linux-modules-6.8.0-31-generic|90000|ii
            linux-headers-6.8.0-31|80000|ii
            linux-headers-6.8.0-31-generic|20000|ii
            linux-image-6.8.0-40-generic|14000|ii
            linux-modules-6.8.0-40-generic|90000|ii
            linux-image-6.8.0-45-generic|14000|ii
            linux-modules-6.8.0-45-generic|90000|ii
            linux-image-6.8.0-9-generic|14000|ii
            linux-image-6.8.0-20-generic|14000|rc
            linux-image-generic|10|ii
            """.Replace('|', '\t');
        // 6.8.0-40 runs, 6.8.0-45 is the newest; 6.8.0-9 is autoremove's
        var old = CleanupCatalog.OldAptKernels(dpkg, "6.8.0-40-generic", ["linux-image-6.8.0-9-generic"]);
        Assert.Equal(["linux-image-6.8.0-31-generic", "linux-modules-6.8.0-31-generic", "linux-headers-6.8.0-31", "linux-headers-6.8.0-31-generic"], old.Select(o => o.Package));
        Assert.Equal((14000L + 90000 + 80000 + 20000) * 1024, old.Sum(o => o.Size));
        Assert.Empty(CleanupCatalog.OldAptKernels(dpkg, "5.15.0-1-generic", [])); // the running kernel not among them
        Assert.Equal("6.8.0-45-generic", CleanupCatalog.KernelVersion("linux-image-unsigned-6.8.0-45-generic"));
        Assert.Null(CleanupCatalog.KernelVersion("linux-headers-generic"));
    }

    [Fact]
    public void AutoCleanIsDueByTheSchedule()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0);
        Assert.False(CleanupAuto.IsDue(CleanupSchedule.Off, null, now));
        Assert.True(CleanupAuto.IsDue(CleanupSchedule.Daily, null, now)); // never ran: at once
        Assert.False(CleanupAuto.IsDue(CleanupSchedule.Daily, now.AddHours(-23), now));
        Assert.True(CleanupAuto.IsDue(CleanupSchedule.Daily, now.AddDays(-1), now));
        Assert.False(CleanupAuto.IsDue(CleanupSchedule.Weekly, now.AddDays(-6), now));
        Assert.True(CleanupAuto.IsDue(CleanupSchedule.Weekly, now.AddDays(-8), now));
        Assert.False(CleanupAuto.IsDue(CleanupSchedule.Monthly, new DateTime(2026, 11, 8), now));
        Assert.True(CleanupAuto.IsDue(CleanupSchedule.Monthly, new DateTime(2026, 11, 7, 12, 0, 0), now));
        Assert.Equal(90, CleanupAuto.FullPercent(1000, 100));
        Assert.Null(CleanupAuto.FullPercent(0, 0));
        Assert.Null(CleanupAuto.FullPercent(100, 200));
    }

    [Fact]
    public void AutoCleanTakesOnlyTheSafeRulesSwitchedOn()
    {
        var all = CleanupCatalog.For(Environment(CleanupOs.MacOS, trash: () => (10, 1)));
        var options = new CleanupOptions();
        var rules = CleanupAuto.Rules(all, options);
        Assert.NotEmpty(rules);
        Assert.All(rules, r =>
        {
            Assert.Equal(CleanupScope.User, r.Scope);
            Assert.Equal(CleanupRisk.Safe, r.Risk);
            Assert.Equal(CleanupDelete.Permanent, r.Delete);
            Assert.False(r.PicksItems);
        });
        Assert.DoesNotContain(rules, r => r is TrashRule);
        var first = rules[0];
        options.Choices[first.Id] = false; // a switch turned off in the view
        Assert.DoesNotContain(CleanupAuto.Rules(all, options), r => r.Id == first.Id);
    }

    [Fact]
    public async Task AutoCleanDeletesAndTellsWhatWasFreed()
    {
        var env = Environment(CleanupOs.Linux);
        Write("temp/cache/a.bin", 3000);
        Write("temp/cache/b/c.bin", 2000);
        var rule = new PathRule("test.cache", CleanupCategory.AppCache, "Test", "Test") { Roots = [Path.Combine(_root, "temp", "cache")] };
        var freed = await CleanupAuto.RunAsync([rule], env, CancellationToken.None);
        Assert.Equal(5000, freed);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "temp", "cache")));
        Assert.True(Directory.Exists(Path.Combine(_root, "temp", "cache"))); // the root stays
        Assert.Equal(0, await CleanupAuto.RunAsync([rule], env, CancellationToken.None)); // nothing left
    }

    [Fact]
    public void TheSystemTaskRunsTheProgramEveryHour()
    {
        string[] command = ["/Applications/A & B.app/Contents/MacOS/NextCommander", CleanupTask.Switch];
        var plist = CleanupTask.LaunchAgent(command, "/Users/u/Library/LaunchAgents/com.nextcommander.cleanup.plist");
        Assert.Contains("<string>/bin/sh</string>", plist, StringComparison.Ordinal);
        Assert.Contains("exec '/Applications/A &amp; B.app/Contents/MacOS/NextCommander' '--cleanup'", plist, StringComparison.Ordinal);
        Assert.Contains("rm -f '/Users/u/Library/LaunchAgents/com.nextcommander.cleanup.plist'; launchctl remove com.nextcommander.cleanup", plist, StringComparison.Ordinal);
        Assert.Contains("<integer>3600</integer>", plist, StringComparison.Ordinal);
        Assert.Contains($"<string>{CleanupTask.LaunchAgentLabel}</string>", plist, StringComparison.Ordinal);
        System.Xml.Linq.XDocument.Parse(plist, System.Xml.Linq.LoadOptions.None); // well formed (no DTD read)

        var service = CleanupTask.SystemdService(["/opt/Next Commander/NextCommander", "--cleanup"], "/h/.config/systemd/user");
        Assert.Contains("ExecStart=/bin/sh -c \"if [ -e '/opt/Next Commander/NextCommander' ]; then exec '/opt/Next Commander/NextCommander' '--cleanup'; fi; "
            + "systemctl --user disable nextcommander-cleanup.timer; rm -f ", service, StringComparison.Ordinal);
        Assert.Contains("'/h/.config/systemd/user/nextcommander-cleanup.timer'; systemctl --user daemon-reload\"\n", service, StringComparison.Ordinal);
        Assert.Contains("$$HOME", CleanupTask.SystemdService(["/opt/$HOME/n", "--cleanup"], "/f"), StringComparison.Ordinal); // systemd's own $ doubled
        Assert.Contains("OnCalendar=hourly", CleanupTask.SystemdTimer(), StringComparison.Ordinal);
        Assert.Contains("Persistent=true", CleanupTask.SystemdTimer(), StringComparison.Ordinal);

        Assert.Equal(["/Create", "/F", "/TN", CleanupTask.TaskName, "/XML", @"C:\t\task.xml"], CleanupTask.TaskSchedulerCreate(@"C:\t\task.xml"));
        var xml = CleanupTask.TaskSchedulerXml([@"C:\Tools & More\NextCommander.exe", "--cleanup"],
            new DateTime(2026, 12, 7, 10, 0, 0), new DateTime(2027, 1, 6, 10, 0, 0));
        var task = System.Xml.Linq.XDocument.Parse(xml);
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal(@"C:\Tools & More\NextCommander.exe", task.Descendants(ns + "Command").Single().Value);
        Assert.Equal("--cleanup", task.Descendants(ns + "Arguments").Single().Value);
        Assert.Equal("2027-01-06T10:00:00", task.Descendants(ns + "EndBoundary").Single().Value); // Windows deletes it then ...
        Assert.Equal("PT0S", task.Descendants(ns + "DeleteExpiredTaskAfter").Single().Value);
        Assert.Equal("PT1H", task.Descendants(ns + "Interval").Single().Value);
        var now = new DateTime(2026, 12, 7);
        Assert.False(CleanupTask.NeedsRenewal(null, now)); // ... unless made longer about once a week
        Assert.False(CleanupTask.NeedsRenewal(now.AddDays(29), now));
        Assert.True(CleanupTask.NeedsRenewal(now.AddDays(22), now));
        Assert.Equal(Path.Combine("/h", ".config", "systemd", "user"), CleanupTask.SystemdFolder("/h", null));
    }

    [Fact]
    public void TheOptionsGiveTheEnvironmentTheirDaysAndSizes()
    {
        var env = new CleanupOptions { ProjectDays = 10, LargeFileMegabytes = 2, ProjectFolders = ["/p"] }.ApplyTo(Environment(CleanupOs.Linux));
        Assert.Equal(TimeSpan.FromDays(10), env.ProjectAge);
        Assert.Equal(2L * 1024 * 1024, env.LargeFileSize);
        Assert.Equal(["/p"], env.ProjectFolders);
    }

    [Fact]
    public async Task TheTaskRunsTheProgramOrTakesItselfAway()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // the shell line is for macOS and Linux
        }
        var folder = Path.Combine(_root, "it's task");
        Directory.CreateDirectory(folder);
        var marker = Path.Combine(folder, "ran");
        var program = Path.Combine(folder, "program");
        File.WriteAllText(program, $"#!/bin/sh\necho \"$1\" > {CleanupTask.ShellQuote(marker)}\n");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var taskFile = Path.Combine(folder, "task.plist");
        File.WriteAllText(taskFile, "x");
        var line = CleanupTask.SelfRemoving([program, CleanupTask.Switch], $"rm -f {CleanupTask.ShellQuote(taskFile)}");

        async Task Run()
        {
            var info = new System.Diagnostics.ProcessStartInfo("/bin/sh") { UseShellExecute = false };
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(line);
            using var process = System.Diagnostics.Process.Start(info)!;
            await process.WaitForExitAsync();
        }

        await Run();
        Assert.Equal("--cleanup", File.ReadAllText(marker).Trim()); // the program ran with the switch
        Assert.True(File.Exists(taskFile));

        File.Delete(program); // the program was deleted
        File.Delete(marker);
        await Run();
        Assert.False(File.Exists(marker));
        Assert.False(File.Exists(taskFile)); // the task took itself away
    }

    [Fact]
    public void TheHistoryKeepsTheLastCleanings()
    {
        var options = new CleanupOptions();
        var start = new DateTime(2026, 11, 1);
        for (var i = 0; i < CleanupOptions.MaxHistory + 5; i++)
        {
            options.AddRun(new CleanupRun(start.AddDays(i), 100, CleanupRunKind.ByItself));
        }
        Assert.Equal(CleanupOptions.MaxHistory, options.History.Count);
        Assert.Equal(start.AddDays(5), options.History[0].Time); // the oldest went
        Assert.Equal(300, options.FreedSince(start.AddDays(CleanupOptions.MaxHistory + 2)));
        var copy = options.Clone();
        copy.AddRun(new CleanupRun(start, 1, CleanupRunKind.ByHand));
        Assert.Equal(CleanupOptions.MaxHistory, options.History.Count); // a copy of its own
    }
}
