using System.Diagnostics;
using System.Text;

namespace NextCommander.Platform.Linux;

/// <summary>What a .deb / .rpm says about itself, and the version of it this computer has.</summary>
public sealed record LinuxPackageInfo(string Name, string Version, string Architecture, string Summary, string? InstalledVersion);

/// <summary>The programs the installer runs (a fake one in tests).</summary>
public interface ILinuxPackageTools
{
    /// <summary>The full path of a program on the PATH, or null.</summary>
    string? Find(string program);

    /// <summary>Runs a program; every output line (stdout and stderr) goes to <paramref name="line"/>.</summary>
    Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? line, CancellationToken cancellationToken);

    /// <summary>The program runs as root already (no pkexec needed).</summary>
    bool IsRoot { get; }
}

/// <summary>
/// Linux: installing a .deb / .rpm the way a .dmg is installed on macOS (user's request, 13 December 2026): the package's
/// name, version and summary read with dpkg-deb / rpm, the installed version with dpkg-query / rpm -q, the install through
/// the system's package manager (apt-get / dnf / zypper / yum, else dpkg / rpm) behind pkexec's password dialog, so its
/// dependencies come along.
/// </summary>
public static class LinuxPackageInstaller
{
    /// <summary>The programs used; tests put a fake one here.</summary>
    public static ILinuxPackageTools Tools { get; set; } = new SystemTools();

    /// <summary>Tests on other systems turn the Linux behavior on.</summary>
    public static bool? SupportedOverride { get; set; }

    /// <summary>The program installs packages here (Linux).</summary>
    public static bool Supported => SupportedOverride ?? OperatingSystem.IsLinux();

    public static bool IsDeb(string name) => name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase);

    public static bool IsRpm(string name) => name.EndsWith(".rpm", StringComparison.OrdinalIgnoreCase);

    /// <summary>A .deb or .rpm by its name.</summary>
    public static bool IsPackage(string name) => IsDeb(name) || IsRpm(name);

    /// <summary>The package's own fields; what cannot be read (no dpkg-deb / rpm) comes from the file name.</summary>
    public static async Task<LinuxPackageInfo> ReadInfoAsync(string path, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (IsDeb(path) && Tools.Find("dpkg-deb") is { } dpkgDeb
            && await TryRunAsync(dpkgDeb, ["-f", path, "Package", "Version", "Architecture", "Description"], lines, cancellationToken).ConfigureAwait(false))
        {
            ReadControlFields(lines, fields);
        }
        else if (IsRpm(path) && Tools.Find("rpm") is { } rpm
            && await TryRunAsync(rpm, ["-qp", "--nosignature", "--queryformat", "Package: %{NAME}\nVersion: %{VERSION}-%{RELEASE}\nArchitecture: %{ARCH}\nDescription: %{SUMMARY}\n", path],
                lines, cancellationToken).ConfigureAwait(false))
        {
            ReadControlFields(lines, fields);
        }
        var name = fields.GetValueOrDefault("Package") is { Length: > 0 } n ? n : NameFromFile(path);
        var info = new LinuxPackageInfo(name, fields.GetValueOrDefault("Version") ?? string.Empty,
            fields.GetValueOrDefault("Architecture") ?? string.Empty, fields.GetValueOrDefault("Description") ?? string.Empty, null);
        return info with { InstalledVersion = await InstalledVersionAsync(path, name, cancellationToken).ConfigureAwait(false) };
    }

    /// <summary>The installed version of the package's name, or null when it is not installed (or nothing can tell).</summary>
    public static async Task<string?> InstalledVersionAsync(string path, string name, CancellationToken cancellationToken)
    {
        var lines = new List<string>();
        if (IsDeb(path) && Tools.Find("dpkg-query") is { } query)
        {
            // "install ok installed" only: a removed package keeps its configuration and a version
            if (await TryRunAsync(query, ["-W", "-f=${Status}\t${Version}\n", name], lines, cancellationToken).ConfigureAwait(false))
            {
                return lines.Select(l => l.Split('\t')).FirstOrDefault(p => p.Length == 2 && p[0].EndsWith(" installed", StringComparison.Ordinal))?[1];
            }
        }
        else if (IsRpm(path) && Tools.Find("rpm") is { } rpm
            && await TryRunAsync(rpm, ["-q", "--queryformat", "%{VERSION}-%{RELEASE}\n", name], lines, cancellationToken).ConfigureAwait(false))
        {
            return lines.FirstOrDefault(l => l.Length > 0);
        }
        return null;
    }

    /// <summary>
    /// The command installing the package: the package manager (it brings the dependencies), else dpkg / rpm; behind
    /// pkexec unless the program is root. Null: no tool for this package (or no pkexec).
    /// </summary>
    public static (string Program, IReadOnlyList<string> Arguments)? InstallCommand(string path)
    {
        var full = Path.GetFullPath(path);
        List<string>? command = null;
        if (IsDeb(full))
        {
            command = Tools.Find("apt-get") is { } apt ? [Tools.Find("env") ?? "/usr/bin/env", "DEBIAN_FRONTEND=noninteractive", apt, "install", "-y", full]
                : Tools.Find("dpkg") is { } dpkg ? [dpkg, "-i", full] : null;
        }
        else if (IsRpm(full))
        {
            command = Tools.Find("dnf") is { } dnf ? [dnf, "install", "-y", full]
                : Tools.Find("zypper") is { } zypper ? [zypper, "--non-interactive", "install", "--allow-unsigned-rpm", full]
                : Tools.Find("yum") is { } yum ? [yum, "install", "-y", full]
                : Tools.Find("rpm") is { } rpm ? [rpm, "-U", "--replacepkgs", full] : null;
        }
        if (command is null)
        {
            return null;
        }
        if (Tools.IsRoot)
        {
            return (command[0], command[1..]);
        }
        return Tools.Find("pkexec") is { } pkexec ? (pkexec, command) : null;
    }

    /// <summary>
    /// Installs the package (lines of the tools' output to <paramref name="line"/>). Throws <see cref="OperationCanceledException"/>
    /// when the password dialog was dismissed, an <see cref="IOException"/> with the last lines when the install failed.
    /// </summary>
    public static async Task InstallAsync(string path, Action<string>? line, CancellationToken cancellationToken)
    {
        if (InstallCommand(path) is not { } command)
        {
            throw new IOException(IsDeb(path)
                ? "No apt-get or dpkg here to install a .deb package (and pkexec is needed to ask for the password)."
                : "No dnf, zypper, yum or rpm here to install an .rpm package (and pkexec is needed to ask for the password).");
        }
        var tail = new Queue<string>();
        var exit = await Tools.RunAsync(command.Program, command.Arguments, l =>
        {
            line?.Invoke(l);
            lock (tail)
            {
                tail.Enqueue(l);
                if (tail.Count > 6)
                {
                    tail.Dequeue();
                }
            }
        }, cancellationToken).ConfigureAwait(false);
        if (exit == 0)
        {
            return;
        }
        if (Path.GetFileName(command.Program) == "pkexec" && exit is 126 or 127)
        {
            throw new OperationCanceledException("The password was not given."); // dismissed or not authorized
        }
        string reason;
        lock (tail)
        {
            reason = string.Join('\n', tail).Trim();
        }
        throw new IOException(reason.Length > 0 ? reason : "Exit code " + exit + ".");
    }

    /// <summary>"name_1.2-3_amd64.deb" → "name", "name-1.2-3.x86_64.rpm" → "name".</summary>
    public static string NameFromFile(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (IsDeb(path))
        {
            return name.Split('_')[0];
        }
        var parts = name.Split('-');
        var cut = Array.FindIndex(parts, p => p.Length > 0 && char.IsDigit(p[0]));
        return cut > 0 ? string.Join('-', parts[..cut]) : name;
    }

    /// <summary>"Field: value" lines; continuation lines (starting with a space) belong to the long description, left out.</summary>
    private static void ReadControlFields(IEnumerable<string> lines, Dictionary<string, string> fields)
    {
        foreach (var line in lines)
        {
            if (line.Length == 0 || char.IsWhiteSpace(line[0]))
            {
                continue;
            }
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && !fields.ContainsKey(line[..colon]))
            {
                fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }
    }

    private static async Task<bool> TryRunAsync(string program, IReadOnlyList<string> arguments, List<string> lines, CancellationToken cancellationToken)
    {
        try
        {
            return await Tools.RunAsync(program, arguments, l =>
            {
                lock (lines)
                {
                    lines.Add(l);
                }
            }, cancellationToken).ConfigureAwait(false) == 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private sealed class SystemTools : ILinuxPackageTools
    {
        public bool IsRoot => Environment.IsPrivilegedProcess;

        public string? Find(string program) => PlatformServiceBase.FindOnPath(program);

        public async Task<int> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? line, CancellationToken cancellationToken)
        {
            var info = new ProcessStartInfo(program)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
            info.Environment["LC_ALL"] = "C.UTF-8"; // fields and messages the program can read
            try
            {
                using var process = new Process { StartInfo = info };
                process.OutputDataReceived += (_, e) => Send(e.Data);
                process.ErrorDataReceived += (_, e) => Send(e.Data);
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                try
                {
                    await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(entireProcessTree: true);
                    throw;
                }
                process.WaitForExit(); // the last lines of the output
                return process.ExitCode;
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                throw new IOException($"{program} is not available: {ex.Message}", ex);
            }

            void Send(string? data)
            {
                if (data is not null)
                {
                    line?.Invoke(data);
                }
            }
        }
    }
}
