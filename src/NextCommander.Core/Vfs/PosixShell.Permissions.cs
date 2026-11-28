namespace NextCommander.Core.Vfs;

/// <summary>
/// Permissions through a POSIX shell (SCP, Docker; user's request, 28 November 2026): the mode, owner and group with
/// stat (by name, where the other side knows one), changed with chmod / chown / chgrp.
/// </summary>
public static partial class PosixShell
{
    /// <summary>
    /// The command that prints "mode/owner/group/uid/gid" of a path ("4755/root/wheel/0/0"): GNU, BusyBox and toybox
    /// stat first, BSD stat (macOS) when that fails.
    /// </summary>
    public static string PermissionsCommand(string path) =>
        $"stat -c '%a/%U/%G/%u/%g' -- {Quote(path)} 2>/dev/null || stat -f '%Mp%Lp/%Su/%Sg/%u/%g' -- {Quote(path)}";

    /// <summary>
    /// The output of <see cref="PermissionsCommand"/> as permissions; a name the other side does not know ("UNKNOWN",
    /// empty) is given by its number. Null when the output cannot be read.
    /// </summary>
    public static FilePermissions? ParsePermissions(string output)
    {
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        var parts = line?.Split('/');
        if (parts is not { Length: 5 } || parts[0].Length is 0 or > 5 || parts[0].Any(c => c is < '0' or > '7'))
        {
            return null;
        }
        var mode = (UnixFileMode)(Convert.ToInt32(parts[0], 8) & 0xFFF);
        static bool Known(string name) => name.Length > 0 && !name.Equals("UNKNOWN", StringComparison.Ordinal);
        var owner = Known(parts[1]) ? parts[1] : parts[3];
        var group = Known(parts[2]) ? parts[2] : parts[4];
        return new FilePermissions
        {
            Kind = PermissionKind.Unix, Mode = mode, Owner = owner, Group = group,
            NumericOwner = !Known(parts[1]) && !Known(parts[2]),
        };
    }

    /// <summary>
    /// The commands that make a change on one path, joined with &amp;&amp; (null: nothing to change). The mode goes as
    /// five octal digits, so chmod also clears the set-user / set-group bits of a folder (GNU keeps them with four).
    /// </summary>
    public static string? ChangePermissionsCommand(string path, PermissionChange change, UnixFileMode current)
    {
        var commands = new List<string>();
        if (change.Set != 0 || change.Clear != 0)
        {
            var mode = change.Apply(current);
            if (mode != current)
            {
                commands.Add($"chmod 0{PermissionChange.Octal(mode)} -- {Quote(path)}");
            }
        }
        if (change.Owner is { Length: > 0 } owner)
        {
            commands.Add($"chown -- {Quote(owner.Trim())} {Quote(path)}");
        }
        if (change.Group is { Length: > 0 } group)
        {
            commands.Add($"chgrp -- {Quote(group.Trim())} {Quote(path)}");
        }
        return commands.Count == 0 ? null : string.Join(" && ", commands);
    }
}
