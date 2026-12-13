using System.Globalization;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Cleanup;

/// <summary>
/// The system's own space (step 2, user's request, 7 December 2026): cleaned by the elevated helper with administrator
/// / root rights; measured here with the user's (what cannot be read makes the size "at least").
/// </summary>
public static partial class CleanupCatalog
{
    private static readonly TimeSpan s_day = TimeSpan.FromDays(1);

    /// <summary>A rotated log: "syslog.1", "kern.log.2.gz", "system.log.0.bz2", "dpkg.log.old".</summary>
    internal static bool IsRotatedLog(string name) => RotatedLog().IsMatch(name);

    [GeneratedRegex(@"(\.\d+(\.(gz|bz2|xz|zst))?|\.(gz|bz2|xz|zst)|\.old)$", RegexOptions.IgnoreCase)]
    private static partial Regex RotatedLog();

    private static void AddWindowsSystem(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        var windows = environment.WindowsFolder;
        if (windows.Length == 0)
        {
            return;
        }
        rules.Add(new PathRule("win.systemtemp", CleanupCategory.SystemCache, "Windows temp files", "Files Windows and services left in its own temp folder, older than a day.")
        {
            Roots = [Path.Combine(windows, "Temp")],
            OlderThan = s_day,
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("win.updates", CleanupCategory.OsUpdates, "Windows Update downloads", "Updates Windows downloaded and installed; downloaded again if they are needed.")
        {
            Roots = [Path.Combine(windows, "SoftwareDistribution", "Download")],
            OlderThan = s_day,
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("win.deliveryoptimization", CleanupCategory.OsUpdates, "Delivery Optimization cache", "Update pieces Windows keeps to share with other computers.")
        {
            Roots = [Path.Combine(windows, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache")],
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("win.memorydumps", CleanupCategory.CrashReports, "System memory dumps", "What Windows wrote when it stopped with an error (MEMORY.DMP, Minidump).")
        {
            Roots = [windows, Path.Combine(windows, "Minidump")],
            Include = name => name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase),
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("win.systemwer", CleanupCategory.CrashReports, "System error reports", "Windows Error Reporting's reports for all users.")
        {
            Roots = [Path.Combine(environment.ProgramData, "Microsoft", "Windows", "WER", "ReportArchive"), Path.Combine(environment.ProgramData, "Microsoft", "Windows", "WER", "ReportQueue")],
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("win.windowsold", CleanupCategory.OsUpdates, "Previous Windows installation", "Windows.old and the leftovers of an upgrade: going back to the earlier Windows is no longer possible.")
        {
            Roots = [environment.SystemDrive],
            Include = name => name is "Windows.old" or "$Windows.~BT" or "$Windows.~WS",
            Scope = CleanupScope.System,
            Risk = CleanupRisk.Review,
            BeforeDelete = TakeOverAsync,
        });
        if (environment.FindProgram("dism") is not null)
        {
            rules.Add(new CommandRule("win.components", CleanupCategory.OsUpdates, "Superseded system components", "Older versions of updated Windows components (WinSxS), removed by Windows itself; it can take a while.")
            {
                Measure = (env, _) => Task.FromResult(new CleanupFinding(Pending, [new CleanupItem(string.Empty, false, 0, 0, env.Now, "WinSxS")]) { SizeUnknown = true }),
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "dism", ["/Online", "/Cleanup-Image", "/StartComponentCleanup"], ct).ConfigureAwait(false)),
                Scope = CleanupScope.System,
                Risk = CleanupRisk.Review,
            });
        }
        if (environment.FindProgram("pnputil") is not null)
        {
            rules.Add(new CommandRule("win.drivers", CleanupCategory.Drivers, "Old driver versions", "Driver packages a newer version of the same driver replaced; drivers in use are never removed, but rolling back to them is no longer possible.")
            {
                Measure = MeasureDriversAsync,
                Clean = async (env, finding, ct) =>
                {
                    var errors = new List<string>();
                    foreach (var item in finding.Items.Where(i => i.Argument is not null))
                    {
                        if (await CleanupPrograms.CleanWithAsync(env, "pnputil", ["/delete-driver", item.Argument!], ct).ConfigureAwait(false) is { } error)
                        {
                            errors.Add(error);
                        }
                    }
                    return errors;
                },
                Scope = CleanupScope.System,
                Risk = CleanupRisk.Review,
            });
        }
    }

    /// <summary>The helper takes over a folder the system owns (Windows.old) before deleting it.</summary>
    private static async Task TakeOverAsync(CleanupEnvironment environment, CleanupItem item, CancellationToken ct)
    {
        await CleanupPrograms.TryRunAsync(environment, "takeown", ["/F", item.Path, "/R", "/A"], ct).ConfigureAwait(false);
        await CleanupPrograms.TryRunAsync(environment, "icacls", [item.Path, "/grant", "*S-1-5-32-544:F", "/T", "/C", "/Q"], ct).ConfigureAwait(false);
    }

    private static IReadOnlyList<string> Errors(string? error) => error is null ? [] : [error];

    /// <summary>The rule of a finding a command rule's measure makes (<see cref="CommandRule"/> puts itself there).</summary>
    private static readonly CleanupRule Pending = new PathRule("pending", CleanupCategory.SystemCache, string.Empty, string.Empty) { Roots = [] };

    /// <summary>A driver package of <c>pnputil /enum-drivers</c>.</summary>
    internal sealed record DriverPackage(string Published, string Original, string Provider, string Class, Version Version, string VersionText);

    /// <summary>
    /// The driver packages of <c>pnputil /enum-drivers</c>, whatever the language of its labels: a block per package,
    /// its values told apart by their form (oemN.inf, another .inf, the provider after it, a version at the end of the
    /// date line).
    /// </summary>
    internal static IReadOnlyList<DriverPackage> ParseDrivers(string output)
    {
        var packages = new List<DriverPackage>();
        foreach (var block in output.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
        {
            var values = block.Split('\n').Select(l => l.IndexOf(':', StringComparison.Ordinal) is var colon and > 0 ? l[(colon + 1)..].Trim() : null)
                .Where(v => v is { Length: > 0 }).Select(v => v!).ToList();
            var published = values.FirstOrDefault(v => OemInf().IsMatch(v));
            var originalIndex = values.FindIndex(v => v.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) && !OemInf().IsMatch(v));
            if (published is null || originalIndex < 0)
            {
                continue;
            }
            Version? version = null;
            string? text = null;
            foreach (var value in values)
            {
                var last = value.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1];
                if (value.Contains(' ', StringComparison.Ordinal) && DriverVersion().IsMatch(last) && Version.TryParse(last, out var parsed))
                {
                    (version, text) = (parsed, last);
                    break;
                }
            }
            if (version is null)
            {
                continue;
            }
            packages.Add(new DriverPackage(published, values[originalIndex],
                originalIndex + 1 < values.Count ? values[originalIndex + 1] : string.Empty,
                originalIndex + 2 < values.Count ? values[originalIndex + 2] : string.Empty,
                version, text!));
        }
        return packages;
    }

    [GeneratedRegex(@"^oem\d+\.inf$", RegexOptions.IgnoreCase)]
    private static partial Regex OemInf();

    [GeneratedRegex(@"^\d+(\.\d+){1,3}$")]
    private static partial Regex DriverVersion();

    /// <summary>
    /// The packages a newer one of the same driver (its .inf name and provider) replaced, but none a device uses:
    /// pnputil refuses to delete those whatever the rights (user's report, 7 December 2026: 13 of the 15 offered here
    /// were in use, among them every version of an extension driver, which are all active together, each with an
    /// extension id of its own, and an older version still installed on its device).
    /// </summary>
    internal static IEnumerable<DriverPackage> OldDrivers(IEnumerable<DriverPackage> packages, IReadOnlySet<string>? active = null) =>
        packages.GroupBy(p => (p.Original.ToUpperInvariant(), p.Provider.ToUpperInvariant()))
            // the newest stays; of two of the same version the one in use (a copy of it, "outranked", can go)
            .SelectMany(g => g.OrderByDescending(p => p.Version).ThenByDescending(p => active?.Contains(p.Published) == true).Skip(1))
            .Where(p => active is null || !active.Contains(p.Published));

    /// <summary>
    /// The packages devices use, from <c>pnputil /enum-devices /drivers</c>, whatever the language of its labels: per
    /// device its driver and its extension drivers are on lines of its own (not indented) and their continuation lines
    /// (no label); the packages that would only match it are listed indented, each with a label, and do not count.
    /// </summary>
    internal static IReadOnlySet<string> ActiveDrivers(string output)
    {
        var active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in output.ReplaceLineEndings("\n").Split('\n'))
        {
            if (OemName().Match(line) is { Success: true } name && (line.Length > 0 && !char.IsWhiteSpace(line[0]) || !line.Contains(':', StringComparison.Ordinal)))
            {
                active.Add(name.Value);
            }
        }
        return active;
    }

    [GeneratedRegex(@"oem\d+\.inf", RegexOptions.IgnoreCase)]
    private static partial Regex OemName();

    private static async Task<CleanupFinding> MeasureDriversAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var rule = Pending;
        var result = await CleanupPrograms.TryRunAsync(environment, "pnputil", ["/enum-drivers"], ct).ConfigureAwait(false);
        if (result is not { ExitCode: 0 } done)
        {
            return new CleanupFinding(rule, []) { Incomplete = result is not null };
        }
        // the packages devices use are never offered (an older Windows without /enum-devices: pnputil still refuses them)
        var devices = await CleanupPrograms.TryRunAsync(environment, "pnputil", ["/enum-devices", "/drivers"], ct).ConfigureAwait(false);
        var active = devices is { ExitCode: 0 } listed ? ActiveDrivers(listed.Output) : null;
        var repository = Path.Combine(environment.WindowsFolder, "System32", "DriverStore", "FileRepository");
        var items = new List<CleanupItem>();
        foreach (var driver in OldDrivers(ParseDrivers(done.Output), active))
        {
            ct.ThrowIfCancellationRequested();
            var (size, files) = DriverFolderSize(repository, driver);
            items.Add(new CleanupItem(string.Empty, false, size, files, environment.Now,
                $"{driver.Provider} · {driver.Class} · {driver.Original} {driver.VersionText}", driver.Published));
        }
        return new CleanupFinding(rule, items);
    }

    /// <summary>The size of a package in the driver store: its folder is "&lt;inf&gt;_&lt;arch&gt;_&lt;hash&gt;", the one whose .inf has its version.</summary>
    private static (long Size, long Files) DriverFolderSize(string repository, DriverPackage driver)
    {
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(repository, driver.Original + "_*"))
            {
                var inf = Path.Combine(folder, driver.Original);
                if (File.Exists(inf) && File.ReadLines(inf).Any(l => l.TrimStart().StartsWith("DriverVer", StringComparison.OrdinalIgnoreCase) && l.Contains(driver.VersionText, StringComparison.Ordinal)))
                {
                    var (size, files, _, _) = CleanupPaths.Measure(new DirectoryInfo(folder), CancellationToken.None);
                    return (size, files);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return (0, 0);
    }

    private static void AddLinuxSystem(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        if (environment.FindProgram("apt-get") is not null)
        {
            rules.Add(new CommandRule("linux.apt", CleanupCategory.SystemCache, "Package cache", "Packages apt downloaded to install; downloaded again if they are needed.")
            {
                Measure = (env, ct) => MeasureFilesAsync(env, "linux.apt", [env.System("var/cache/apt/archives")], n => n.EndsWith(".deb", StringComparison.Ordinal), null, ct),
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "apt-get", ["clean"], ct).ConfigureAwait(false)),
                Scope = CleanupScope.System,
            });
            rules.Add(new CommandRule("linux.autoremove", CleanupCategory.OsUpdates, "Packages no longer needed", "Old kernels and packages installed for others that are gone (apt autoremove).")
            {
                Measure = MeasureAutoremoveAsync,
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "apt-get", ["-y", "autoremove", "--purge"], ct).ConfigureAwait(false)),
                Scope = CleanupScope.System,
                Risk = CleanupRisk.Review,
            });
            if (environment.FindProgram("dpkg-query") is not null)
            {
                // kernels installed by hand are not autoremove's: the running one and the newest stay
                rules.Add(new CommandRule("linux.aptkernels", CleanupCategory.OsUpdates, "Old kernels", "Kernels apt autoremove leaves (installed by hand), with their modules and headers; the running one and the newest stay.")
                {
                    Measure = MeasureAptKernelsAsync,
                    Clean = async (env, finding, ct) => finding.Items.Count == 0 ? []
                        : Errors(await CleanupPrograms.CleanWithAsync(env, "apt-get", ["-y", "purge", .. finding.Items.Select(i => i.Argument!)], ct).ConfigureAwait(false)),
                    Scope = CleanupScope.System,
                    Risk = CleanupRisk.Review,
                });
            }
        }
        if (environment.FindProgram("dnf") is not null)
        {
            rules.Add(new CommandRule("linux.dnf", CleanupCategory.SystemCache, "Package cache", "Packages dnf downloaded to install; downloaded again if they are needed.")
            {
                Measure = (env, ct) => MeasureFilesAsync(env, "linux.dnf", [env.System("var/cache/dnf"), env.System("var/cache/libdnf5")], n => n.EndsWith(".rpm", StringComparison.Ordinal), null, ct),
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "dnf", ["clean", "packages"], ct).ConfigureAwait(false)),
                Scope = CleanupScope.System,
            });
            rules.Add(new CommandRule("linux.oldkernels", CleanupCategory.OsUpdates, "Old kernels", "Kernels older than the two newest (dnf).")
            {
                Measure = MeasureOldKernelsAsync,
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "dnf", ["-y", "remove", "--oldinstallonly", "--setopt", "installonly_limit=2"], ct).ConfigureAwait(false)),
                Scope = CleanupScope.System,
                Risk = CleanupRisk.Review,
            });
        }
        if (environment.FindProgram("pacman") is not null)
        {
            // like paccache -rk2: the two newest versions of each package stay (a downgrade stays possible)
            rules.Add(new CommandRule("linux.pacman", CleanupCategory.SystemCache, "Package cache", "Older versions of the packages pacman downloaded; the two newest of each stay.")
            {
                Measure = (env, ct) => Task.Run(() => new CleanupFinding(Pending, OldPacmanPackages(env.System("var/cache/pacman/pkg"), 2)), ct),
                Clean = (env, finding, ct) => Task.Run<IReadOnlyList<string>>(() =>
                {
                    var root = env.System("var/cache/pacman/pkg");
                    var errors = new List<string>();
                    foreach (var item in finding.Items.Where(i => CleanupSafety.IsSafe(i.Path, root, env)))
                    {
                        ct.ThrowIfCancellationRequested();
                        CleanupPaths.Delete(item.Path, errors);
                        if (File.Exists(item.Path + ".sig"))
                        {
                            CleanupPaths.Delete(item.Path + ".sig", errors);
                        }
                    }
                    return errors;
                }, ct),
                Scope = CleanupScope.System,
            });
        }
        if (environment.FindProgram("flatpak") is not null)
        {
            // flatpak tells what it would remove only by asking: the size is known after
            rules.Add(new CommandRule("linux.flatpak.user", CleanupCategory.OsUpdates, "Unused Flatpak runtimes (yours)", "Runtimes and extensions of your own Flatpak installation no app uses any more.")
            {
                Measure = (env, ct) => MeasureFlatpakAsync(env, "--user", ct),
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "flatpak", ["uninstall", "--user", "--unused", "--noninteractive"], ct).ConfigureAwait(false)),
                Risk = CleanupRisk.Review,
            });
            rules.Add(new CommandRule("linux.flatpak", CleanupCategory.OsUpdates, "Unused Flatpak runtimes", "Runtimes and extensions of the system's Flatpak installation no app uses any more.")
            {
                Measure = (env, ct) => MeasureFlatpakAsync(env, "--system", ct),
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "flatpak", ["uninstall", "--system", "--unused", "--noninteractive"], ct).ConfigureAwait(false)),
                Scope = CleanupScope.System,
                Risk = CleanupRisk.Review,
            });
        }
        if (environment.FindProgram("journalctl") is not null)
        {
            rules.Add(new CommandRule("linux.journal", CleanupCategory.Logs, "Old system journal", "The system's journal older than two weeks.")
            {
                Measure = (env, ct) => MeasureFilesAsync(env, "linux.journal", [env.System("var/log/journal")],
                    n => n.Contains('@', StringComparison.Ordinal) && (n.EndsWith(".journal", StringComparison.Ordinal) || n.EndsWith(".journal~", StringComparison.Ordinal)), TimeSpan.FromDays(14), ct),
                Clean = async (env, _, ct) => Errors(await CleanupPrograms.CleanWithAsync(env, "journalctl", ["--vacuum-time=2weeks"], ct).ConfigureAwait(false)),
                Scope = CleanupScope.System,
            });
        }
        if (environment.FindProgram("snap") is not null)
        {
            rules.Add(new CommandRule("linux.snap", CleanupCategory.OsUpdates, "Disabled snap revisions", "Older revisions snap keeps after an update.")
            {
                Measure = MeasureSnapsAsync,
                Clean = async (env, finding, ct) =>
                {
                    var errors = new List<string>();
                    foreach (var item in finding.Items.Where(i => i.Argument is not null))
                    {
                        var (name, revision) = (item.Argument![..item.Argument!.IndexOf(' ', StringComparison.Ordinal)], item.Argument![(item.Argument!.IndexOf(' ', StringComparison.Ordinal) + 1)..]);
                        if (await CleanupPrograms.CleanWithAsync(env, "snap", ["remove", name, "--revision=" + revision], ct).ConfigureAwait(false) is { } error)
                        {
                            errors.Add(error);
                        }
                    }
                    return errors;
                },
                Scope = CleanupScope.System,
            });
        }
        rules.Add(new PathRule("linux.crash", CleanupCategory.CrashReports, "System crash reports", "Reports of programs that crashed (/var/crash).")
        {
            Roots = [environment.System("var/crash")],
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("linux.rotatedlogs", CleanupCategory.Logs, "Rotated system logs", "Older system logs already set aside (/var/log: .1, .gz ...).")
        {
            Roots = [environment.System("var/log")],
            Deep = true,
            Include = IsRotatedLog,
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("linux.vartmp", CleanupCategory.SystemCache, "Old system temp files", "Files in /var/tmp not changed for 30 days.")
        {
            Roots = [environment.System("var/tmp")],
            // the private temp folders of running services (PrivateTmp): systemd removes them when the service stops;
            // one running for weeks with an empty temp folder looks old
            Include = name => !name.StartsWith("systemd-private-", StringComparison.Ordinal),
            OlderThan = TimeSpan.FromDays(30),
            Scope = CleanupScope.System,
        });
    }

    /// <summary>The files a program removes, measured as files (the package caches, the journal).</summary>
    private static Task<CleanupFinding> MeasureFilesAsync(CleanupEnvironment environment, string id, IReadOnlyList<string> roots, Func<string, bool> include, TimeSpan? olderThan, CancellationToken ct) =>
        Task.Run(async () =>
        {
            var measured = await new PathRule(id, CleanupCategory.SystemCache, string.Empty, string.Empty) { Roots = roots, Include = include, Deep = true, OlderThan = olderThan }
                .MeasureAsync(environment, ct).ConfigureAwait(false);
            return new CleanupFinding(Pending, measured.Items) { Incomplete = measured.Incomplete };
        }, ct);

    /// <summary>A package file of pacman's cache: "name-version-release-arch.pkg.tar.zst" → name.</summary>
    internal static string? PacmanPackageName(string file)
    {
        var at = file.IndexOf(".pkg.tar", StringComparison.Ordinal);
        if (at < 0 || file.EndsWith(".sig", StringComparison.Ordinal) || file.EndsWith(".part", StringComparison.Ordinal))
        {
            return null;
        }
        var parts = file[..at].Split('-');
        return parts.Length >= 4 ? string.Join('-', parts[..^3]) : null;
    }

    /// <summary>The package files of the cache but the newest <paramref name="keep"/> of each package (and architecture).</summary>
    internal static IReadOnlyList<CleanupItem> OldPacmanPackages(string folder, int keep)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }
        try
        {
            return [.. new DirectoryInfo(folder).EnumerateFiles()
                .Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint) && PacmanPackageName(f.Name) is not null)
                .GroupBy(f => PacmanPackageName(f.Name) + "|" + f.Name[..f.Name.IndexOf(".pkg.tar", StringComparison.Ordinal)].Split('-')[^1], StringComparer.Ordinal)
                .SelectMany(g => g.OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
                .Select(f => new CleanupItem(f.FullName, false, f.Length + (File.Exists(f.FullName + ".sig") ? new FileInfo(f.FullName + ".sig").Length : 0), 1, f.LastWriteTime))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static async Task<CleanupFinding> MeasureFlatpakAsync(CleanupEnvironment environment, string installation, CancellationToken ct)
    {
        var result = await CleanupPrograms.TryRunAsync(environment, "flatpak", ["list", installation, "--runtime", "--columns=application"], ct).ConfigureAwait(false);
        var runtimes = result is { ExitCode: 0 } done ? CleanupPrograms.Lines(done.Output).Count() : 0;
        IReadOnlyList<CleanupItem> items = runtimes > 0 ? [new CleanupItem(string.Empty, false, 0, 0, environment.Now, "Runtimes no installed app uses")] : [];
        return new CleanupFinding(Pending, items) { SizeUnknown = runtimes > 0 };
    }

    private static readonly string[] s_kernelPrefixes = ["linux-image-unsigned-", "linux-image-", "linux-modules-extra-", "linux-modules-", "linux-headers-"];

    /// <summary>The kernel version of a kernel package ("linux-modules-6.8.0-45-generic" → "6.8.0-45-generic"); null: none.</summary>
    internal static string? KernelVersion(string package) =>
        s_kernelPrefixes.FirstOrDefault(p => package.StartsWith(p, StringComparison.Ordinal)) is { } prefix
        && package.Length > prefix.Length && char.IsDigit(package[prefix.Length]) ? package[prefix.Length..] : null;

    /// <summary>"6.8.0-45-generic" → its numbers (6, 8, 0, 45), to order versions.</summary>
    private static long[] KernelNumbers(string version) =>
        [.. Regex.Matches(version, @"\d+").Select(m => long.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0)];

    private static int CompareKernels(string a, string b)
    {
        var (x, y) = (KernelNumbers(a), KernelNumbers(b));
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            if (x[i] != y[i])
            {
                return x[i].CompareTo(y[i]);
            }
        }
        return x.Length.CompareTo(y.Length);
    }

    /// <summary>
    /// The kernel packages to purge from <c>dpkg-query</c>'s lines ("package\tsize KB\tstatus"): every kernel but the
    /// running one and the newest, with its modules and headers ("linux-headers-6.8.0-45" too), autoremove's left to it.
    /// </summary>
    internal static IReadOnlyList<(string Package, long Size)> OldAptKernels(string dpkgOutput, string running, IReadOnlyCollection<string> autoremove)
    {
        var installed = new List<(string Package, string Version, long Size)>();
        foreach (var line in CleanupPrograms.Lines(dpkgOutput))
        {
            var parts = line.Split('\t');
            if (parts.Length >= 3 && parts[2].StartsWith("ii", StringComparison.Ordinal) && KernelVersion(parts[0]) is { } version)
            {
                _ = long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb);
                installed.Add((parts[0], version, kb * 1024));
            }
        }
        var kernels = installed.Where(p => p.Package.StartsWith("linux-image-", StringComparison.Ordinal)).Select(p => p.Version).Distinct(StringComparer.Ordinal).ToList();
        if (kernels.Count < 2 || running.Length == 0 || !kernels.Contains(running, StringComparer.Ordinal))
        {
            return []; // the running kernel not known among them: nothing is touched
        }
        var newest = kernels.Max(Comparer<string>.Create(CompareKernels))!;
        var old = kernels.Where(k => k != running && k != newest).ToList();
        // a header package without the flavor ("linux-headers-6.8.0-45") belongs to "6.8.0-45-generic"
        bool Belongs(string version, string kernel) => version == kernel || kernel.StartsWith(version + "-", StringComparison.Ordinal);
        var keep = new[] { running, newest };
        return [.. installed.Where(p => old.Any(k => Belongs(p.Version, k)) && !keep.Any(k => Belongs(p.Version, k)) && !autoremove.Contains(p.Package))
            .Select(p => (p.Package, p.Size))];
    }

    private static async Task<CleanupFinding> MeasureAptKernelsAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var uname = await CleanupPrograms.TryRunAsync(environment, "uname", ["-r"], ct).ConfigureAwait(false);
        var query = await CleanupPrograms.TryRunAsync(environment, "dpkg-query",
            ["-W", "-f", "${Package}\t${Installed-Size}\t${db:Status-Abbrev}\n", "linux-image-*", "linux-modules-*", "linux-headers-*"], ct).ConfigureAwait(false);
        if (uname is not { ExitCode: 0 } running || query is not { } packages)
        {
            return new CleanupFinding(Pending, []);
        }
        var autoremove = await CleanupPrograms.TryRunAsync(environment, "apt-get", ["-s", "autoremove", "--purge"], ct).ConfigureAwait(false) is { ExitCode: 0 } done
            ? ParseAutoremove(done.Output) : [];
        IReadOnlyList<CleanupItem> items = [.. OldAptKernels(packages.Output, running.Output.Trim(), autoremove)
            .Select(p => new CleanupItem(string.Empty, false, p.Size, 0, environment.Now, p.Package, p.Package))];
        return new CleanupFinding(Pending, items);
    }

    /// <summary>The packages of <c>apt-get -s autoremove</c> ("Remv name [version]" / "Purg name [version]").</summary>
    internal static IReadOnlyList<string> ParseAutoremove(string output) =>
        [.. CleanupPrograms.Lines(output).Where(l => l.StartsWith("Remv ", StringComparison.Ordinal) || l.StartsWith("Purg ", StringComparison.Ordinal))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]).Distinct(StringComparer.Ordinal)];

    private static async Task<CleanupFinding> MeasureAutoremoveAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var rule = Pending;
        var result = await CleanupPrograms.TryRunAsync(environment, "apt-get", ["-s", "autoremove", "--purge"], ct).ConfigureAwait(false);
        if (result is not { ExitCode: 0 } done)
        {
            return new CleanupFinding(rule, []) { Incomplete = result is not null };
        }
        var packages = ParseAutoremove(done.Output);
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        if (packages.Count > 0 && await CleanupPrograms.TryRunAsync(environment, "dpkg-query", ["-W", "-f", "${Package}\t${Installed-Size}\n", .. packages], ct).ConfigureAwait(false) is { } query)
        {
            foreach (var line in CleanupPrograms.Lines(query.Output))
            {
                var parts = line.Split('\t');
                if (parts.Length == 2 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb))
                {
                    sizes[parts[0]] = kb * 1024;
                }
            }
        }
        IReadOnlyList<CleanupItem> items = [.. packages.Select(p => new CleanupItem(string.Empty, false, sizes.GetValueOrDefault(p.Split(':')[0]), 0, environment.Now, p, p))];
        return new CleanupFinding(rule, items);
    }

    private static async Task<CleanupFinding> MeasureOldKernelsAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var rule = Pending;
        var result = await CleanupPrograms.TryRunAsync(environment, "dnf", ["repoquery", "--installonly", "--latest-limit=-2", "-q"], ct).ConfigureAwait(false);
        if (result is not { ExitCode: 0 } done)
        {
            return new CleanupFinding(rule, []) { Incomplete = result is not null };
        }
        var packages = CleanupPrograms.Lines(done.Output).ToList();
        var items = new List<CleanupItem>();
        foreach (var package in packages)
        {
            long size = 0;
            if (await CleanupPrograms.TryRunAsync(environment, "rpm", ["-q", "--qf", "%{SIZE}", package], ct).ConfigureAwait(false) is { ExitCode: 0 } rpm)
            {
                _ = long.TryParse(rpm.Output.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
            }
            items.Add(new CleanupItem(string.Empty, false, size, 0, environment.Now, package, package));
        }
        return new CleanupFinding(rule, items);
    }

    /// <summary>The disabled revisions of <c>snap list --all</c>: (name, revision).</summary>
    internal static IReadOnlyList<(string Name, string Revision)> ParseDisabledSnaps(string output) =>
        [.. CleanupPrograms.Lines(output).Skip(1).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(f => f.Length >= 4 && f[^1].Contains("disabled", StringComparison.Ordinal)).Select(f => (f[0], f[2]))];

    private static async Task<CleanupFinding> MeasureSnapsAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var rule = Pending;
        var result = await CleanupPrograms.TryRunAsync(environment, "snap", ["list", "--all"], ct).ConfigureAwait(false);
        if (result is not { ExitCode: 0 } done)
        {
            return new CleanupFinding(rule, []) { Incomplete = result is not null };
        }
        IReadOnlyList<CleanupItem> items = [.. ParseDisabledSnaps(done.Output).Select(s =>
        {
            var file = new FileInfo(environment.System(Path.Combine("var/lib/snapd/snaps", $"{s.Name}_{s.Revision}.snap")));
            return new CleanupItem(string.Empty, false, file.Exists ? file.Length : 0, 1, environment.Now, $"{s.Name} ({s.Revision})", $"{s.Name} {s.Revision}");
        })];
        return new CleanupFinding(rule, items);
    }

    private static void AddMacSystem(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        rules.Add(new PathRule("mac.systemcaches", CleanupCategory.SystemCache, "System caches", "Caches of the system and its services for all users (/Library/Caches).")
        {
            Roots = [environment.System("Library/Caches")],
            Scope = CleanupScope.System,
            Risk = CleanupRisk.Review,
        });
        rules.Add(new PathRule("mac.rotatedlogs", CleanupCategory.Logs, "Rotated system logs", "Older system logs already set aside (/var/log: .0, .gz ...).")
        {
            Roots = [environment.System("private/var/log")],
            Deep = true,
            Include = IsRotatedLog,
            Scope = CleanupScope.System,
        });
        rules.Add(new PathRule("mac.updates", CleanupCategory.OsUpdates, "Downloaded macOS updates", "Updates macOS downloaded (/Library/Updates); downloaded again if they are needed.")
        {
            Roots = [environment.System("Library/Updates")],
            Scope = CleanupScope.System,
        });
        if (environment.FindProgram("tmutil") is not null)
        {
            rules.Add(new CommandRule("mac.snapshots", CleanupCategory.OsUpdates, "Time Machine local snapshots", "Snapshots of the disk Time Machine keeps until it can back up; macOS frees them itself when space runs low.")
            {
                Measure = MeasureSnapshotsAsync,
                Clean = async (env, finding, ct) =>
                {
                    var errors = new List<string>();
                    foreach (var item in finding.Items.Where(i => i.Argument is not null))
                    {
                        if (await CleanupPrograms.CleanWithAsync(env, "tmutil", ["deletelocalsnapshots", item.Argument!], ct).ConfigureAwait(false) is { } error)
                        {
                            errors.Add(error);
                        }
                    }
                    return errors;
                },
                Scope = CleanupScope.System,
                Risk = CleanupRisk.Review,
            });
        }
        var developer = Path.Combine(environment.Home, "Library", "Developer", "Xcode");
        rules.Add(new PathRule("mac.devicesupport", CleanupCategory.Drivers, "Old device support files", "What Xcode copied from iPhones, watches and TVs of earlier system versions; the two newest of each stay.")
        {
            Roots = [Path.Combine(developer, "iOS DeviceSupport"), Path.Combine(developer, "watchOS DeviceSupport"), Path.Combine(developer, "tvOS DeviceSupport"), Path.Combine(developer, "visionOS DeviceSupport")],
            KeepNewest = 2,
        });
    }

    /// <summary>The dates of <c>tmutil listlocalsnapshotdates /</c> ("2026-12-01-101010").</summary>
    internal static IReadOnlyList<string> ParseSnapshotDates(string output) =>
        [.. CleanupPrograms.Lines(output).Where(l => SnapshotDate().IsMatch(l))];

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}-\d{6}$")]
    private static partial Regex SnapshotDate();

    private static async Task<CleanupFinding> MeasureSnapshotsAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var rule = Pending;
        var result = await CleanupPrograms.TryRunAsync(environment, "tmutil", ["listlocalsnapshotdates", "/"], ct).ConfigureAwait(false);
        if (result is not { ExitCode: 0 } done)
        {
            return new CleanupFinding(rule, []);
        }
        IReadOnlyList<CleanupItem> items = [.. ParseSnapshotDates(done.Output).Select(d => new CleanupItem(string.Empty, false, 0, 0, environment.Now, d, d))];
        return new CleanupFinding(rule, items) { SizeUnknown = items.Count > 0 };
    }
}
