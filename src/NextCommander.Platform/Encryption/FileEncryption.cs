using System.Diagnostics;

namespace NextCommander.Platform.Encryption;

/// <summary>How files are encrypted.</summary>
public enum EncryptionMethod
{
    /// <summary>For the program's own age key (kept in the password store): only this user decrypts them again.</summary>
    AgeMyKey,

    /// <summary>For other people's age or SSH public keys (and the program's own key too, so the user can open them).</summary>
    AgeRecipients,

    /// <summary>With a password, by GnuPG (AES-256): anyone who knows it decrypts them.</summary>
    GpgPassword,
}

/// <summary>Runs the encryption programs (a fake one in tests).</summary>
public interface ICryptoPrograms
{
    /// <summary>The full path of a program, or null when it is not installed.</summary>
    string? Find(string program);

    /// <summary>Runs a program with <paramref name="input"/> on its standard input; its exit code, output and error output.</summary>
    Task<(int ExitCode, string Output, string Error)> RunAsync(string program, IReadOnlyList<string> arguments, string? input, CancellationToken cancellationToken);
}

/// <summary>
/// File encryption (user's request, 19 December 2026) through the installed age and GnuPG: age for the program's own key
/// (made with age-keygen the first time and kept in the password store as <see cref="IdentitySecretId"/>, never on the
/// disk) and for other people's public keys; GnuPG for a password (AES-256), which age cannot take without a terminal.
/// Secrets go to the programs on their standard input, never as arguments.
/// </summary>
public static class FileEncryption
{
    /// <summary>The password store's id of the program's own age key.</summary>
    public const string IdentitySecretId = "crypto:age-identity";

    public static ICryptoPrograms Programs { get; set; } = new ProcessPrograms();

    public static readonly string[] EncryptedExtensions = [".age", ".gpg", ".pgp", ".asc"];

    public static string? Age => Programs.Find("age");

    public static string? AgeKeygen => Programs.Find("age-keygen");

    public static string? Gpg => Programs.Find("gpg") ?? Programs.Find("gpg2");

    /// <summary>The methods the installed programs allow.</summary>
    public static IReadOnlyList<EncryptionMethod> Available()
    {
        var methods = new List<EncryptionMethod>();
        if (Age is not null && AgeKeygen is not null)
        {
            methods.Add(EncryptionMethod.AgeMyKey);
            methods.Add(EncryptionMethod.AgeRecipients);
        }
        if (Gpg is not null)
        {
            methods.Add(EncryptionMethod.GpgPassword);
        }
        return methods;
    }

    public static bool IsEncrypted(string path) =>
        EncryptedExtensions.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>The extension an encrypted file gets.</summary>
    public static string ExtensionOf(EncryptionMethod method) => method == EncryptionMethod.GpgPassword ? ".gpg" : ".age";

    /// <summary>A new age key: the key file's text (the secret line and its public key as a comment).</summary>
    public static async Task<string> NewIdentityAsync(CancellationToken ct)
    {
        var keygen = AgeKeygen ?? throw new IOException("age-keygen is not installed.");
        var (code, output, error) = await Programs.RunAsync(keygen, [], null, ct).ConfigureAwait(false);
        if (code != 0 || !output.Contains("AGE-SECRET-KEY-", StringComparison.Ordinal))
        {
            throw new IOException(Problem("age-keygen", error));
        }
        return output.Trim() + "\n";
    }

    /// <summary>The public key (recipient) of an age key file's text, from its comment or from age-keygen -y.</summary>
    public static async Task<string> RecipientOfAsync(string identity, CancellationToken ct)
    {
        foreach (var line in identity.Split('\n'))
        {
            var text = line.Trim();
            if (text.StartsWith("# public key:", StringComparison.Ordinal))
            {
                return text["# public key:".Length..].Trim();
            }
        }
        var keygen = AgeKeygen ?? throw new IOException("age-keygen is not installed.");
        var (code, output, error) = await Programs.RunAsync(keygen, ["-y"], identity, ct).ConfigureAwait(false);
        return code == 0 && output.Trim().StartsWith("age1", StringComparison.Ordinal) ? output.Trim() : throw new IOException(Problem("age-keygen", error));
    }

    /// <summary>A public key age takes: an age key (age1…) or an SSH key (ssh-ed25519 / ssh-rsa …); null: fine.</summary>
    public static string? RecipientProblem(string text)
    {
        var key = text.Trim();
        if (key.StartsWith("age1", StringComparison.Ordinal) && key.Length > 50 && !key.Contains(' ', StringComparison.Ordinal))
        {
            return null;
        }
        if (key.StartsWith("ssh-ed25519 ", StringComparison.Ordinal) || key.StartsWith("ssh-rsa ", StringComparison.Ordinal))
        {
            return null;
        }
        return "Not a public key age takes (age1… or ssh-ed25519 / ssh-rsa …).";
    }

    /// <summary>Encrypts <paramref name="source"/> into <paramref name="target"/> for the recipients (age) or with the password (GnuPG).</summary>
    public static async Task EncryptAsync(string source, string target, EncryptionMethod method, IReadOnlyList<string> recipients, string? password, CancellationToken ct)
    {
        if (method == EncryptionMethod.GpgPassword)
        {
            var gpg = Gpg ?? throw new IOException("GnuPG (gpg) is not installed.");
            var (code, _, error) = await Programs.RunAsync(gpg,
                ["--batch", "--yes", "--pinentry-mode", "loopback", "--passphrase-fd", "0", "--symmetric", "--cipher-algo", "AES256", "--output", target, source],
                (password ?? string.Empty) + "\n", ct).ConfigureAwait(false);
            Check(code, "gpg", error, target);
            return;
        }
        var age = Age ?? throw new IOException("age is not installed.");
        var arguments = new List<string>();
        foreach (var recipient in recipients)
        {
            arguments.Add("-r");
            arguments.Add(recipient.Trim());
        }
        arguments.AddRange(["-o", target, source]);
        var result = await Programs.RunAsync(age, arguments, null, ct).ConfigureAwait(false);
        Check(result.ExitCode, "age", result.Error, target);
    }

    /// <summary>A GnuPG file needs a password (it was encrypted symmetrically) rather than a key of the user's keyring.</summary>
    public static async Task<bool> NeedsPasswordAsync(string source, CancellationToken ct)
    {
        if (!IsGpgFile(source))
        {
            return false;
        }
        var gpg = Gpg ?? throw new IOException("GnuPG (gpg) is not installed.");
        var (_, output, error) = await Programs.RunAsync(gpg, ["--batch", "--list-packets", source], null, ct).ConfigureAwait(false);
        return (output + error).Contains(":symkey enc packet:", StringComparison.Ordinal);
    }

    public static bool IsGpgFile(string path) => !path.EndsWith(".age", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Decrypts: an age file with the program's own key (<paramref name="identity"/>, on age's standard input), a GnuPG
    /// file with the password when it has one, else with the user's keyring (gpg's agent asks for its passphrase itself).
    /// </summary>
    public static async Task DecryptAsync(string source, string target, string? identity, string? password, CancellationToken ct)
    {
        if (!IsGpgFile(source))
        {
            var age = Age ?? throw new IOException("age is not installed.");
            if (identity is null)
            {
                throw new IOException("There is no age key in the password store to decrypt it with.");
            }
            var (code, _, error) = await Programs.RunAsync(age, ["-d", "-i", "-", "-o", target, source], identity, ct).ConfigureAwait(false);
            Check(code, "age", error, target);
            return;
        }
        var gpg = Gpg ?? throw new IOException("GnuPG (gpg) is not installed.");
        var result = password is null
            ? await Programs.RunAsync(gpg, ["--batch", "--yes", "--output", target, "--decrypt", source], null, ct).ConfigureAwait(false)
            : await Programs.RunAsync(gpg, ["--batch", "--yes", "--pinentry-mode", "loopback", "--passphrase-fd", "0", "--output", target, "--decrypt", source],
                password + "\n", ct).ConfigureAwait(false);
        Check(result.ExitCode, "gpg", result.Error, target);
    }

    /// <summary>The name a decrypted file gets: without its .age / .gpg ending (a name without one gets ".decrypted").</summary>
    public static string DecryptedName(string path)
    {
        foreach (var extension in EncryptedExtensions)
        {
            if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && path.Length > extension.Length)
            {
                return path[..^extension.Length];
            }
        }
        return path + ".decrypted";
    }

    private static void Check(int code, string program, string error, string target)
    {
        if (code == 0)
        {
            return;
        }
        try
        {
            File.Delete(target); // a part written before the error
        }
        catch (IOException)
        {
        }
        throw new IOException(Problem(program, error));
    }

    private static string Problem(string program, string error)
    {
        var line = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        if (line is not null && (line.Contains("Bad session key", StringComparison.Ordinal) || line.Contains("bad passphrase", StringComparison.OrdinalIgnoreCase)
            || line.Contains("incorrect passphrase", StringComparison.OrdinalIgnoreCase)))
        {
            return "The password is not right.";
        }
        if (line is not null && line.Contains("no identity matched", StringComparison.OrdinalIgnoreCase))
        {
            return "The file was not encrypted for this computer's key.";
        }
        return line is null ? $"{program} failed." : $"{program}: {line}";
    }

    private sealed class ProcessPrograms : ICryptoPrograms
    {
        /// <summary>On the PATH, else where Extra programs finds age / GnuPG (Homebrew, GnuPG's Windows folder), age-keygen beside age.</summary>
        public string? Find(string program)
        {
            if (ExternalTools.Runner.Find(program) is { } found)
            {
                return found;
            }
            var tool = ExternalTools.All.FirstOrDefault(t => t.Programs.Contains(program == "age-keygen" ? "age" : program));
            if (tool is null || ExternalTools.Find(tool) is not { } path)
            {
                return null;
            }
            if (program != "age-keygen")
            {
                return path;
            }
            var keygen = Path.Combine(Path.GetDirectoryName(path)!, OperatingSystem.IsWindows() ? "age-keygen.exe" : "age-keygen");
            return File.Exists(keygen) ? keygen : null;
        }

        public async Task<(int ExitCode, string Output, string Error)> RunAsync(string program, IReadOnlyList<string> arguments, string? input, CancellationToken cancellationToken)
        {
            var info = new ProcessStartInfo(program)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
            using var process = Process.Start(info) ?? throw new IOException($"{program} could not be started.");
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
            process.StandardInput.Close();
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
    }
}
