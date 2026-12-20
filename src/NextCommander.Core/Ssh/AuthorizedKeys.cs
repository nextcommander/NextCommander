using NextCommander.Core.Vfs;

namespace NextCommander.Core.Ssh;

/// <summary>What installing a public key on a server did.</summary>
public enum AuthorizedKeyResult
{
    /// <summary>The key was added to ~/.ssh/authorized_keys.</summary>
    Added,
    /// <summary>The key was there already: nothing written.</summary>
    AlreadyThere,
}

/// <summary>A file system that can put a public key into the login user's ~/.ssh/authorized_keys (SFTP, SCP).</summary>
public interface IAuthorizedKeysSupport
{
    /// <summary>
    /// Adds <paramref name="publicKeyLine"/> to ~/.ssh/authorized_keys of the user <paramref name="server"/> logs in
    /// as: ~/.ssh made with mode 700 and the file with 600 when missing, nothing written when the key is there.
    /// </summary>
    Task<AuthorizedKeyResult> AddAuthorizedKeyAsync(VfsPath server, string publicKeyLine, CancellationToken cancellationToken);
}

/// <summary>The text of an authorized_keys file: finding a key in it, adding one.</summary>
public static class AuthorizedKeys
{
    /// <summary>Whether a line of the file has the same key (type and data; options before it and comments do not count).</summary>
    public static bool Contains(string fileText, SshPublicKey key)
    {
        foreach (var raw in fileText.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }
            // a line may start with options ("from=...,no-pty ssh-ed25519 AAAA..."): look at every word pair
            var words = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i + 1 < words.Length; i++)
            {
                if (words[i] == key.Type && words[i + 1] == key.Base64)
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>The file with the key's line added (a missing last line end written first).</summary>
    public static string Append(string fileText, string publicKeyLine)
    {
        var line = publicKeyLine.Trim();
        if (fileText.Length > 0 && !fileText.EndsWith('\n'))
        {
            fileText += "\n";
        }
        return fileText + line + "\n";
    }

    /// <summary>
    /// A POSIX shell command doing the same through an SSH shell (SCP): makes ~/.ssh (700) and the file (600) when
    /// missing, prints "NC_ALREADY" when the key is there, else appends it and prints "NC_ADDED".
    /// </summary>
    public static string ShellCommand(SshPublicKey key)
    {
        var line = PosixShell.Quote(key.Line);
        var find = PosixShell.Quote(key.Type + " " + key.Base64);
        return "d=\"$HOME/.ssh\"; f=\"$d/authorized_keys\"; "
            + "if [ ! -d \"$d\" ]; then mkdir \"$d\" && chmod 700 \"$d\" || exit 3; fi; "
            + "if [ ! -f \"$f\" ]; then (umask 077; : > \"$f\") && chmod 600 \"$f\" || exit 4; fi; "
            + $"if grep -qF {find} \"$f\"; then echo NC_ALREADY; exit 0; fi; "
            + "if [ -s \"$f\" ] && [ \"$(tail -c 1 \"$f\")\" != \"\" ]; then echo >> \"$f\"; fi; "
            + $"printf '%s\\n' {line} >> \"$f\" && echo NC_ADDED";
    }
}
