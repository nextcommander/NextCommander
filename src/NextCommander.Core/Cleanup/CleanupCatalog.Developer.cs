using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Cleanup;

/// <summary>
/// Developer files (step 3, user's request, 7 December 2026): the build output of projects not changed for a while,
/// the package caches of the developer tools, Xcode's build data and simulators, Docker's unused data.
/// </summary>
public static partial class CleanupCatalog
{
    /// <summary>The folders in the home folder where projects usually are (looked up by these names, any case).</summary>
    public static readonly IReadOnlyList<string> UsualProjectFolders =
        ["Projects", "Developer", "Development", "dev", "src", "source", "code", "repos", "git", "GitHub", "work", "workspace", "workspaces"];

    /// <summary>The tool caches inside ~/Library/Caches the developer rules take (left out of the app caches).</summary>
    private static readonly string[] s_macDeveloperCaches = ["Homebrew", "pip", "go-build", "Yarn", "CocoaPods", "JetBrains"];

    private static readonly string[] s_linuxDeveloperCaches = ["Homebrew", "pip", "go-build", "yarn", "JetBrains"];

    /// <summary>The usual project folders that are there, by their real names (no folder twice on a case-blind disk).</summary>
    public static IReadOnlyList<string> DefaultProjectFolders(string home)
    {
        try
        {
            var found = new DirectoryInfo(home).EnumerateDirectories()
                .Where(d => UsualProjectFolders.Contains(d.Name, StringComparer.OrdinalIgnoreCase) && !d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Select(d => d.FullName).ToList();
            // Visual Studio's own place
            var repos = Path.Combine(home, "source", "repos");
            return found.Any(f => string.Equals(Path.GetFileName(f), "source", StringComparison.OrdinalIgnoreCase)) || !Directory.Exists(repos) ? found : [.. found, repos];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    private static void AddDeveloper(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        var home = environment.Home;
        var os = environment.Os;
        var local = environment.LocalAppData;
        var caches = os switch
        {
            CleanupOs.MacOS => Path.Combine(home, "Library", "Caches"),
            CleanupOs.Linux => environment.CacheHome,
            _ => local,
        };
        rules.Add(new ProjectRule("dev.projects", "Build output of old projects",
            "node_modules, bin / obj, target, build, .gradle, .venv, Pods and __pycache__ folders of projects not changed for a while; made again by the next build or install.")
        {
            Risk = CleanupRisk.Review,
        });
        PathRule Cache(string id, string name, string description, params string[] roots) =>
            new(id, CleanupCategory.Developer, name, description) { Roots = [.. roots.Where(r => r.Length > 0)] };

        var nuget = new List<string> { Path.Combine(home, ".nuget", "packages") };
        nuget.AddRange(os == CleanupOs.Windows
            ? [Path.Combine(local, "NuGet", "v3-cache"), Path.Combine(local, "NuGet", "http-cache"), Path.Combine(local, "NuGet", "plugins-cache")]
            : [Path.Combine(home, ".local", "share", "NuGet", "v3-cache"), Path.Combine(home, ".local", "share", "NuGet", "http-cache"), Path.Combine(home, ".local", "share", "NuGet", "plugins-cache")]);
        rules.Add(new PathRule("dev.nuget", CleanupCategory.Developer, "NuGet packages", "Packages .NET projects downloaded; downloaded again by the next restore.")
        {
            Roots = nuget,
            Risk = CleanupRisk.Review,
        });
        rules.Add(Cache("dev.npm", "npm cache", "Packages npm downloaded; node_modules folders keep their copies.",
            os == CleanupOs.Windows ? Path.Combine(local, "npm-cache", "_cacache") : Path.Combine(home, ".npm", "_cacache")));
        rules.Add(new PathRule("dev.pnpm", CleanupCategory.Developer, "pnpm store", "The packages pnpm links into projects; downloaded again by the next install.")
        {
            Roots = [os switch
            {
                CleanupOs.Windows => Path.Combine(local, "pnpm", "store"),
                CleanupOs.MacOS => Path.Combine(home, "Library", "pnpm", "store"),
                _ => Path.Combine(home, ".local", "share", "pnpm", "store"),
            }],
            Risk = CleanupRisk.Review,
        });
        rules.Add(Cache("dev.yarn", "Yarn cache", "Packages Yarn downloaded; downloaded again when needed.",
            os switch { CleanupOs.Windows => Path.Combine(local, "Yarn", "Cache"), CleanupOs.MacOS => Path.Combine(caches, "Yarn"), _ => Path.Combine(caches, "yarn") }));
        rules.Add(Cache("dev.pip", "pip cache", "Python packages pip downloaded and built; downloaded again when needed.",
            os == CleanupOs.Windows ? Path.Combine(local, "pip", "Cache") : Path.Combine(caches, "pip")));
        rules.Add(Cache("dev.go", "Go build cache", "What the Go compiler keeps of earlier builds; built again when needed.", Path.Combine(caches, "go-build")));
        if (environment.FindProgram("go") is not null)
        {
            rules.Add(new CommandRule("dev.gomod", CleanupCategory.Developer, "Go module cache", "Modules Go downloaded for builds; downloaded again by the next build.")
            {
                Measure = MeasureGoModulesAsync,
                // its files are read-only: Go removes them itself
                Clean = async (env, _, ct) => await CleanupPrograms.CleanWithAsync(env, "go", ["clean", "-modcache"], ct).ConfigureAwait(false) is { } error ? [error] : [],
                Risk = CleanupRisk.Review,
            });
        }
        if (os != CleanupOs.Windows)
        {
            rules.Add(Cache("dev.homebrew", "Homebrew downloads", "Packages Homebrew downloaded to install or upgrade; the installed ones stay.", Path.Combine(caches, "Homebrew")));
        }
        rules.Add(new PathRule("dev.gradle", CleanupCategory.Developer, "Gradle caches", "Libraries and build data Gradle keeps; downloaded again by the next build.")
        {
            Roots = [Path.Combine(home, ".gradle", "caches")],
            Risk = CleanupRisk.Review,
        });
        rules.Add(new PathRule("dev.cargo", CleanupCategory.Developer, "Cargo downloads", "Crates and git sources Cargo downloaded; downloaded again by the next build.")
        {
            Roots = [Path.Combine(home, ".cargo", "registry", "cache"), Path.Combine(home, ".cargo", "registry", "src"), Path.Combine(home, ".cargo", "git", "checkouts")],
            Risk = CleanupRisk.Review,
        });
        rules.Add(new PathRule("dev.jetbrains", CleanupCategory.Developer, "Caches of older JetBrains IDEs",
            "Caches and indexes of IDE versions a newer one replaced; the newest of each IDE stays.")
        {
            Roots = [Path.Combine(caches, "JetBrains")],
            Keep = IsNewestIde,
        });
        var sdk = os switch
        {
            CleanupOs.MacOS => Path.Combine(home, "Library", "Android", "sdk"),
            CleanupOs.Windows => Path.Combine(local, "Android", "Sdk"),
            _ => Path.Combine(home, "Android", "Sdk"),
        };
        rules.Add(Cache("dev.androidcache", "Android build caches", "What Android's build tools keep of earlier builds; made again when needed.",
            Path.Combine(home, ".android", "cache"), Path.Combine(home, ".android", "build-cache")));
        var used = AndroidImagesInUse(Path.Combine(home, ".android", "avd"));
        rules.Add(new PathRule("dev.androidimages", CleanupCategory.Developer, "Unused Android system images",
            "Emulator system images no virtual device uses; the SDK manager downloads them again when needed.")
        {
            Roots = [Path.Combine(sdk, "system-images", "*", "*")],
            Keep = path => used.Contains("*") || used.Contains(Path.GetRelativePath(sdk, path).Replace('\\', '/')),
            Risk = CleanupRisk.Review,
        });
        if (os == CleanupOs.MacOS)
        {
            rules.Add(Cache("dev.cocoapods", "CocoaPods cache", "Pods CocoaPods downloaded; downloaded again by the next pod install.", Path.Combine(caches, "CocoaPods")));
            var developer = Path.Combine(home, "Library", "Developer");
            rules.Add(new PathRule("dev.deriveddata", CleanupCategory.Developer, "Xcode build data", "DerivedData: builds and indexes of Xcode projects; made again by the next build.")
            {
                Roots = [Path.Combine(developer, "Xcode", "DerivedData")],
                RunningPrograms = ["Xcode"],
                ProgramName = "Xcode",
            });
            rules.Add(new PathRule("dev.archives", CleanupCategory.Developer, "Xcode archives", "Archived builds of apps with their debug symbols, needed to read crash reports of those versions.")
            {
                Roots = [Path.Combine(developer, "Xcode", "Archives")],
                Delete = CleanupDelete.Trash,
                Risk = CleanupRisk.Review,
            });
            rules.Add(Cache("dev.simulatorcaches", "Simulator caches", "Caches of the iOS simulators; made again when needed.", Path.Combine(developer, "CoreSimulator", "Caches")));
            if (environment.FindProgram("xcrun") is not null)
            {
                rules.Add(new CommandRule("dev.simulators", CleanupCategory.Developer, "Unavailable simulators", "Simulators of system versions no longer installed; they cannot be started any more.")
                {
                    Measure = MeasureSimulatorsAsync,
                    Clean = async (env, _, ct) => await CleanupPrograms.CleanWithAsync(env, "xcrun", ["simctl", "delete", "unavailable"], ct).ConfigureAwait(false) is { } error ? [error] : [],
                });
            }
        }
        if (environment.FindProgram("docker") is not null)
        {
            rules.Add(new CommandRule("dev.docker", CleanupCategory.Developer, "Docker's unused data",
                "Stopped containers, images no container uses and the build cache; volumes stay. Images are downloaded again when needed.")
            {
                Measure = MeasureDockerAsync,
                Clean = async (env, _, ct) => await CleanupPrograms.CleanWithAsync(env, "docker", ["system", "prune", "--all", "--force"], ct).ConfigureAwait(false) is { } error ? [error] : [],
                Risk = CleanupRisk.Review,
            });
        }
    }

    /// <summary>A JetBrains folder ("Rider2025.1") that is the newest of its IDE there; anything else is kept too.</summary>
    internal static bool IsNewestIde(string path)
    {
        if (IdeVersion(Path.GetFileName(path)) is not { } mine || Path.GetDirectoryName(path) is not { } parent)
        {
            return true;
        }
        try
        {
            return !Directory.EnumerateDirectories(parent).Select(d => IdeVersion(Path.GetFileName(d)))
                .Any(v => v is { } other && string.Equals(other.Product, mine.Product, StringComparison.OrdinalIgnoreCase) && other.Version > mine.Version);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static (string Product, Version Version)? IdeVersion(string name)
    {
        var match = IdeFolder().Match(name);
        return match.Success && Version.TryParse(match.Groups[2].Value, out var version) ? (match.Groups[1].Value, version) : null;
    }

    [GeneratedRegex(@"^([A-Za-z][A-Za-z-]*?)(\d{4}\.\d+(?:\.\d+)?)$")]
    private static partial Regex IdeFolder();

    /// <summary>The system images the Android virtual devices use ("system-images/android-34/google_apis/arm64-v8a").</summary>
    internal static HashSet<string> AndroidImagesInUse(string avdFolder)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var config in Directory.Exists(avdFolder) ? Directory.EnumerateFiles(avdFolder, "config.ini", SearchOption.AllDirectories) : [])
            {
                foreach (var line in File.ReadLines(config))
                {
                    var eq = line.IndexOf('=', StringComparison.Ordinal);
                    if (eq > 0 && line[..eq].Trim().StartsWith("image.sysdir.", StringComparison.Ordinal))
                    {
                        used.Add(line[(eq + 1)..].Trim().Replace('\\', '/').TrimEnd('/'));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // an unreadable device: every image counts as used
            used.Add("*");
        }
        return used;
    }

    private static async Task<CleanupFinding> MeasureGoModulesAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var result = await CleanupPrograms.TryRunAsync(environment, "go", ["env", "GOMODCACHE"], ct).ConfigureAwait(false);
        var folder = result is { ExitCode: 0 } done ? CleanupPrograms.Lines(done.Output).FirstOrDefault() : null;
        if (folder is null || !Path.IsPathRooted(folder) || !Directory.Exists(folder))
        {
            return new CleanupFinding(Pending, []);
        }
        var (size, files, newest, unreadable) = await Task.Run(() => CleanupPaths.Measure(new DirectoryInfo(folder), ct), ct).ConfigureAwait(false);
        IReadOnlyList<CleanupItem> items = files > 0 ? [new CleanupItem(string.Empty, true, size, files, newest.ToLocalTime(), folder)] : [];
        return new CleanupFinding(Pending, items) { Incomplete = unreadable };
    }

    /// <summary>A part of <c>docker system df</c>: its type and what pruning frees.</summary>
    internal sealed record DockerUsage(string Type, long Reclaimable);

    /// <summary>The lines of <c>docker system df --format "{{json .}}"</c>, volumes left out (they are data).</summary>
    internal static IReadOnlyList<DockerUsage> ParseDockerUsage(string output)
    {
        var parts = new List<DockerUsage>();
        foreach (var line in CleanupPrograms.Lines(output).Where(l => l.StartsWith('{')))
        {
            try
            {
                using var json = JsonDocument.Parse(line);
                var type = json.RootElement.TryGetProperty("Type", out var t) ? t.GetString() ?? string.Empty : string.Empty;
                var reclaimable = json.RootElement.TryGetProperty("Reclaimable", out var r) ? r.GetString() ?? string.Empty : string.Empty;
                if (type.Length > 0 && !type.Contains("Volume", StringComparison.OrdinalIgnoreCase) && DockerSize(reclaimable) is > 0 and var size)
                {
                    parts.Add(new DockerUsage(type, size));
                }
            }
            catch (JsonException)
            {
            }
        }
        return parts;
    }

    /// <summary>Docker's sizes: "1.234GB (40%)", "512MB", "12.5kB", "0B" (powers of 1000).</summary>
    internal static long DockerSize(string text)
    {
        var match = DockerSizeText().Match(text);
        if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return 0;
        }
        var power = match.Groups[2].Value.ToUpperInvariant() switch
        {
            "K" => 1,
            "M" => 2,
            "G" => 3,
            "T" => 4,
            "P" => 5,
            _ => 0,
        };
        return (long)(value * Math.Pow(1000, power));
    }

    [GeneratedRegex(@"^\s*([\d.]+)\s*([kKMGTP]?)i?B")]
    private static partial Regex DockerSizeText();

    private static string DockerLabel(string type) => type switch
    {
        "Images" => "Images no container uses",
        "Containers" => "Stopped containers",
        "Build Cache" => "Build cache",
        _ => type,
    };

    /// <summary>Docker's socket refused the user (Linux).</summary>
    public const string DockerPermissionProblem = "Docker did not let you in: add yourself to the docker group (sudo usermod -aG docker $USER), then sign in again.";

    private static async Task<CleanupFinding> MeasureDockerAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        // a Docker that is not running answers at once; one that hangs is not waited for
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        (int ExitCode, string Output)? result;
        try
        {
            result = await CleanupPrograms.TryRunAsync(environment, "docker", ["system", "df", "--format", "{{json .}}"], timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            result = null;
        }
        if (result is not { ExitCode: 0 } done)
        {
            // Linux: a user outside the docker group may not use its socket; say so instead of finding nothing
            return new CleanupFinding(Pending, [])
            {
                Problem = environment.Os == CleanupOs.Linux && result is { } failed && failed.Output.Contains("permission denied", StringComparison.OrdinalIgnoreCase)
                    ? DockerPermissionProblem
                    : null,
            };
        }
        return new CleanupFinding(Pending, [.. ParseDockerUsage(done.Output).Select(p => new CleanupItem(string.Empty, false, p.Reclaimable, 0, environment.Now, DockerLabel(p.Type)))]);
    }

    /// <summary>A simulator of <c>xcrun simctl list devices unavailable -j</c>.</summary>
    internal sealed record Simulator(string Name, string Runtime, string Udid, string? DataPath, long Size);

    internal static IReadOnlyList<Simulator> ParseSimulators(string output)
    {
        var simulators = new List<Simulator>();
        try
        {
            using var json = JsonDocument.Parse(output);
            if (!json.RootElement.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Object)
            {
                return simulators;
            }
            foreach (var runtime in devices.EnumerateObject())
            {
                foreach (var device in runtime.Value.EnumerateArray())
                {
                    if (device.TryGetProperty("isAvailable", out var available) && available.ValueKind == JsonValueKind.True)
                    {
                        continue;
                    }
                    var name = device.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                    var udid = device.TryGetProperty("udid", out var u) ? u.GetString() ?? string.Empty : string.Empty;
                    var path = device.TryGetProperty("dataPath", out var p) ? p.GetString() : null;
                    var size = device.TryGetProperty("dataPathSize", out var s) && s.TryGetInt64(out var bytes) ? bytes : -1;
                    simulators.Add(new Simulator(name, RuntimeName(runtime.Name), udid, path, size));
                }
            }
        }
        catch (JsonException)
        {
        }
        return simulators;
    }

    /// <summary>"com.apple.CoreSimulator.SimRuntime.iOS-16-4" → "iOS 16.4".</summary>
    internal static string RuntimeName(string id)
    {
        var name = id[(id.LastIndexOf('.') + 1)..];
        var dash = name.IndexOf('-', StringComparison.Ordinal);
        return dash < 0 ? name : name[..dash] + " " + name[(dash + 1)..].Replace('-', '.');
    }

    private static async Task<CleanupFinding> MeasureSimulatorsAsync(CleanupEnvironment environment, CancellationToken ct)
    {
        var result = await CleanupPrograms.TryRunAsync(environment, "xcrun", ["simctl", "list", "devices", "unavailable", "-j"], ct).ConfigureAwait(false);
        if (result is not { ExitCode: 0 } done)
        {
            return new CleanupFinding(Pending, []);
        }
        var items = new List<CleanupItem>();
        var incomplete = false;
        foreach (var simulator in ParseSimulators(done.Output))
        {
            var size = simulator.Size;
            if (size < 0 && simulator.DataPath is { } path && Directory.Exists(path))
            {
                var (measured, _, _, unreadable) = CleanupPaths.Measure(new DirectoryInfo(path), ct);
                size = measured;
                incomplete |= unreadable;
            }
            items.Add(new CleanupItem(string.Empty, false, Math.Max(0, size), 0, environment.Now, $"{simulator.Name} ({simulator.Runtime})", simulator.Udid));
        }
        return new CleanupFinding(Pending, items) { Incomplete = incomplete };
    }
}
