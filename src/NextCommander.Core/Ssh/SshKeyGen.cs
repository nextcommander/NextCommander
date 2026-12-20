using System.Diagnostics;
using System.Text;
using NextCommander.Core.Ai;

namespace NextCommander.Core.Ssh;

/// <summary>The kinds of key the key manager makes.</summary>
public enum NewKeyKind
{
    Ed25519,
    Rsa4096,
    Ecdsa,
}

/// <summary>
/// The installed ssh-keygen (OpenSSH; Windows 10+ has it in System32\OpenSSH): new keys and new passphrases. The
/// passphrases go as arguments (-N / -P): ssh-keygen reads them from the terminal otherwise.
/// </summary>
public sealed class SshKeyGen(string program, ProgramRunner? runner = null)
{
    private readonly ProgramRunner _run = runner ?? RunAsync;

    public string Program { get; } = program;

    /// <summary>FM_SSH_KEYGEN, the PATH, then the usual places; null when ssh-keygen is not installed.</summary>
    public static string? Find()
    {
        if (Environment.GetEnvironmentVariable("FM_SSH_KEYGEN") is { Length: > 0 } set)
        {
            return File.Exists(set) ? set : null;
        }
        var name = OperatingSystem.IsWindows() ? "ssh-keygen.exe" : "ssh-keygen";
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (OperatingSystem.IsWindows())
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            dirs.Add(Path.Combine(windows, "System32", "OpenSSH"));
            dirs.Add(Path.Combine(windows, "Sysnative", "OpenSSH"));
            dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "usr", "bin"));
        }
        else
        {
            dirs.AddRange(["/usr/bin", "/usr/local/bin", "/opt/homebrew/bin", "/bin"]);
        }
        foreach (var dir in dirs)
        {
            var path = Path.Combine(dir.Trim('"'), name);
            if (File.Exists(path))
            {
                return path;
            }
        }
        return null;
    }

    /// <summary>The arguments of a new key at <paramref name="path"/> (the .pub beside it).</summary>
    public static IReadOnlyList<string> NewKeyArguments(NewKeyKind kind, string path, string comment, string passphrase)
    {
        var arguments = new List<string> { "-q", "-t" };
        switch (kind)
        {
            case NewKeyKind.Rsa4096:
                arguments.AddRange(["rsa", "-b", "4096"]);
                break;
            case NewKeyKind.Ecdsa:
                arguments.AddRange(["ecdsa", "-b", "521"]);
                break;
            default:
                arguments.Add("ed25519");
                break;
        }
        arguments.AddRange(["-f", path, "-C", comment, "-N", passphrase]);
        return arguments;
    }

    /// <summary>The arguments that change a key's passphrase (empty: none).</summary>
    public static IReadOnlyList<string> ChangePassphraseArguments(string path, string oldPassphrase, string newPassphrase) =>
        ["-q", "-p", "-f", path, "-P", oldPassphrase, "-N", newPassphrase];

    /// <summary>The usual file name of a kind ("id_ed25519").</summary>
    public static string DefaultName(NewKeyKind kind) => kind switch
    {
        NewKeyKind.Rsa4096 => "id_rsa",
        NewKeyKind.Ecdsa => "id_ecdsa",
        _ => "id_ed25519",
    };

    /// <summary>Makes a key; the folder is made first (owner only on Unix). Throws an <see cref="IOException"/> with ssh-keygen's words.</summary>
    public async Task CreateAsync(NewKeyKind kind, string path, string comment, string passphrase, CancellationToken cancellationToken)
    {
        if (Path.GetDirectoryName(path) is { } folder && !Directory.Exists(folder))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(folder);
            }
            else
            {
                Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        await RunCheckedAsync(NewKeyArguments(kind, path, comment, passphrase), cancellationToken).ConfigureAwait(false);
        if (!File.Exists(path))
        {
            throw new IOException("ssh-keygen made no key file.");
        }
    }

    /// <summary>Gives a key another passphrase. A wrong old passphrase throws an <see cref="IOException"/>.</summary>
    public Task ChangePassphraseAsync(string path, string oldPassphrase, string newPassphrase, CancellationToken cancellationToken) =>
        RunCheckedAsync(ChangePassphraseArguments(path, oldPassphrase, newPassphrase), cancellationToken);

    private async Task RunCheckedAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var (exit, output) = await _run(Program, arguments, cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            var words = output.Trim();
            throw new IOException(words.Length > 0 ? words : $"ssh-keygen ended with code {exit}.");
        }
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new IOException($"{program} did not start.");
        process.StandardInput.Close(); // never waits for a question
        var output = new StringBuilder();
        var reading = Task.WhenAll(
            Task.Run(async () => { var text = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false); lock (output) { output.Append(text); } }, cancellationToken),
            Task.Run(async () => { var text = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false); lock (output) { output.Append(text); } }, cancellationToken));
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            await reading.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        lock (output)
        {
            return (process.ExitCode, output.ToString());
        }
    }
}
