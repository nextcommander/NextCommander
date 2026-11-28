using System.Diagnostics;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The shell commands of SCP and ADB: quoting, the listing script run in a real POSIX shell, and its output.</summary>
public sealed class PosixShellTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fm-shell-" + Guid.NewGuid().ToString("N")[..8]);

    public PosixShellTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("plain", "'plain'")]
    [InlineData("it's", "'it'\\''s'")]
    [InlineData("$(rm -rf /)", "'$(rm -rf /)'")]
    public void Paths_are_quoted_for_the_shell(string text, string quoted) => Assert.Equal(quoted, PosixShell.Quote(text));

    [Fact]
    public void Lines_of_gnu_and_bsd_stat()
    {
        var gnu = PosixShell.ParseLine("0/12/1700000000/regular file/a b.txt")!.Value;
        Assert.Equal(("a b.txt", false, false, 12L), (gnu.Name, gnu.IsDirectory, gnu.IsLink, gnu.Size));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000).LocalDateTime, gnu.Modified);
        var link = PosixShell.ParseLine("1/7/1700000000/symbolic link/docs")!.Value;
        Assert.True(link.IsDirectory && link.IsLink); // a link to a folder
        var bsd = PosixShell.ParseLine("1/96/1700000000/Directory/Music")!.Value;
        Assert.Equal(("Music", true), (bsd.Name, bsd.IsDirectory));
        Assert.Equal("x/y", PosixShell.ParseLine("0/1/1/regular file/x/y")!.Value.Name); // only the first four slashes split
        Assert.Null(PosixShell.ParseLine("garbage"));
        Assert.Null(PosixShell.ParseLine("0/size/1/regular file/a"));
    }

    /// <summary>A POSIX shell here: /bin/sh, or Git for Windows' sh.</summary>
    private static string? Shell()
    {
        foreach (var candidate in new[] { "/bin/sh", @"C:\Program Files\Git\usr\bin\sh.exe" })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    private static string RunShell(string shell, string command)
    {
        var info = new ProcessStartInfo(shell) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(command);
        if (OperatingSystem.IsWindows())
        {
            info.Environment["PATH"] = Path.GetDirectoryName(shell) + ";" + info.Environment["PATH"]; // Git's stat, tr ...
        }
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    /// <summary>The folder as the shell sees it (Git for Windows: /c/Users/...).</summary>
    private string ShellPath(string shell) => OperatingSystem.IsWindows()
        ? RunShell(shell, "cygpath -u " + PosixShell.Quote(_root)).Trim()
        : _root;

    [Fact]
    public void The_listing_script_runs_in_a_posix_shell()
    {
        if (Shell() is not { } shell)
        {
            return; // no POSIX shell on this machine
        }
        File.WriteAllText(Path.Combine(_root, "a b.txt"), "12345");
        File.WriteAllText(Path.Combine(_root, "it's.txt"), "x");
        File.WriteAllText(Path.Combine(_root, ".hidden"), "");
        Directory.CreateDirectory(Path.Combine(_root, "sub folder"));
        var folder = ShellPath(shell);

        var lines = RunShell(shell, PosixShell.ListCommand(folder)).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => PosixShell.ParseLine(l.TrimEnd('\r'))).ToList();
        Assert.All(lines, l => Assert.NotNull(l));
        var items = lines.Select(l => l!.Value).ToDictionary(l => l.Name);
        Assert.Equal([".hidden", "a b.txt", "it's.txt", "sub folder"], items.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(5, items["a b.txt"].Size);
        Assert.True(items["sub folder"].IsDirectory);
        Assert.False(items["it's.txt"].IsDirectory);

        var one = RunShell(shell, PosixShell.StatCommand(folder + "/a b.txt")).Trim();
        Assert.Equal("a b.txt", PosixShell.ParseLine(one)!.Value.Name);
        Assert.Equal(string.Empty, RunShell(shell, PosixShell.StatCommand(folder + "/missing")).Trim());
    }

    [Fact]
    public void Permissions_of_gnu_busybox_and_bsd_stat()
    {
        var gnu = PosixShell.ParsePermissions("4755/root/wheel/0/0\n")!;
        Assert.Equal((PermissionKind.Unix, "4755", "root", "wheel", false),
            (gnu.Kind, PermissionChange.Octal(gnu.Mode!.Value), gnu.Owner, gnu.Group, gnu.NumericOwner));
        var unknown = PosixShell.ParsePermissions("644/UNKNOWN/UNKNOWN/1000/1001")!; // BusyBox without a passwd entry
        Assert.Equal(("1000", "1001", true), (unknown.Owner, unknown.Group, unknown.NumericOwner));
        var bsd = PosixShell.ParsePermissions("0750/me/staff/501/20")!;
        Assert.Equal(("0750", "me"), (PermissionChange.Octal(bsd.Mode!.Value), bsd.Owner));
        Assert.Null(PosixShell.ParsePermissions("stat: cannot stat"));
        Assert.Null(PosixShell.ParsePermissions("9999/a/b/1/2"));
    }

    [Fact]
    public void Changes_become_chmod_chown_and_chgrp()
    {
        var mode = (UnixFileMode)Convert.ToInt32("644", 8);
        var execute = new PermissionChange { Set = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute };
        Assert.Equal("chmod 00755 -- '/srv/it'\\''s'",PosixShell.ChangePermissionsCommand("/srv/it's", execute, mode));
        Assert.Null(PosixShell.ChangePermissionsCommand("/a", new PermissionChange { Clear = UnixFileMode.SetUser }, mode)); // nothing changes
        Assert.Equal("chown -- 'www-data' '/a' && chgrp -- 'staff' '/a'",
            PosixShell.ChangePermissionsCommand("/a", new PermissionChange { Owner = "www-data", Group = " staff " }, mode));
        // a folder's set-group bit is cleared too (five digits)
        var folder = (UnixFileMode)Convert.ToInt32("2775", 8);
        Assert.Equal("chmod 00775 -- '/d'", PosixShell.ChangePermissionsCommand("/d", new PermissionChange { Clear = UnixFileMode.SetGroup }, folder));
    }

    [Fact]
    public void The_permission_commands_run_in_a_posix_shell()
    {
        if (Shell() is not { } shell)
        {
            return; // no POSIX shell on this machine
        }
        File.WriteAllText(Path.Combine(_root, "it's.sh"), "echo");
        var file = ShellPath(shell) + "/it's.sh";
        var before = PosixShell.ParsePermissions(RunShell(shell, PosixShell.PermissionsCommand(file)));
        Assert.NotNull(before);
        Assert.False(string.IsNullOrEmpty(before.Owner));
        if (OperatingSystem.IsWindows())
        {
            return; // Git for Windows only pretends the mode bits of NTFS files
        }
        var change = new PermissionChange { Set = UnixFileMode.UserExecute, Clear = UnixFileMode.OtherRead };
        RunShell(shell, PosixShell.ChangePermissionsCommand(file, change, before.Mode!.Value)!);
        var after = PosixShell.ParsePermissions(RunShell(shell, PosixShell.PermissionsCommand(file)))!;
        Assert.Equal(change.Apply(before.Mode!.Value), after.Mode);
    }
}
