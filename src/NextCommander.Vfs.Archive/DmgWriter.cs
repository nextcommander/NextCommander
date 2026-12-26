using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace NextCommander.Vfs.Archive;

/// <summary>
/// Makes a macOS disk image of a folder with hdiutil (<c>hdiutil create -srcfolder</c>): the compression by the pack
/// level, AES-256 encryption with a password given on standard input, the progress from <c>-puppetstrings</c>.
/// </summary>
public static class DmgWriter
{
    /// <summary>hdiutil is part of macOS; other systems cannot write a .dmg.</summary>
    public static bool IsAvailable => OperatingSystem.IsMacOS() && File.Exists(Program);

    /// <summary>The program (tests point it at a stand-in).</summary>
    public static string Program { get; set; } = "/usr/bin/hdiutil";

    /// <summary>
    /// The image format by the level: none = read-only without compression (UDRO), fastest = zlib level 1 (UDZO),
    /// normal = LZFSE (ULFO, fast to open), smallest = LZMA (ULMO).
    /// </summary>
    public static IReadOnlyList<string> FormatArguments(CompressionLevel level) => level switch
    {
        CompressionLevel.NoCompression => ["-format", "UDRO"],
        CompressionLevel.Fastest => ["-format", "UDZO", "-imagekey", "zlib-level=1"],
        CompressionLevel.SmallestSize => ["-format", "ULMO"],
        _ => ["-format", "ULFO"],
    };

    public static IReadOnlyList<string> Arguments(string folder, string image, string volumeName, CompressionLevel level, bool encrypted)
    {
        var arguments = new List<string> { "create", "-puppetstrings", "-srcfolder", folder, "-volname", volumeName, "-fs", "APFS" };
        arguments.AddRange(FormatArguments(level));
        if (encrypted)
        {
            arguments.AddRange(["-encryption", "AES-256", "-stdinpass"]);
        }
        arguments.AddRange(["-ov", image]);
        return arguments;
    }

    /// <summary>A line of <c>-puppetstrings</c> output: "PERCENT:37.5" → 37 (null for other lines and "-1", hdiutil's unknown).</summary>
    public static int? PercentOf(string line)
    {
        if (!line.StartsWith("PERCENT:", StringComparison.Ordinal)
            || !double.TryParse(line.AsSpan(8), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            return null;
        }
        return (int)Math.Min(100, value);
    }

    /// <summary>Writes the image of <paramref name="folder"/> to <paramref name="target"/> (any name: hdiutil's ".dmg" is moved there).</summary>
    public static async Task CreateAsync(string folder, string target, string volumeName, CompressionLevel level, string? password,
        Action<int>? percent, CancellationToken ct)
    {
        if (!IsAvailable)
        {
            throw new IOException("Disk images (.dmg) can only be made on macOS.");
        }
        // hdiutil adds ".dmg" to a name without it
        var image = target.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase) ? target : target + ".dmg";
        var encrypted = !string.IsNullOrEmpty(password);
        var info = new ProcessStartInfo(Program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = encrypted,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in Arguments(folder, image, volumeName, level, encrypted))
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info) ?? throw new IOException("hdiutil could not be started.");
        await using (ct.Register(() =>
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // already exited
            }
        }))
        {
            if (encrypted)
            {
                // -stdinpass reads up to a NUL or the end of the input
                await process.StandardInput.WriteAsync(password).ConfigureAwait(false);
                process.StandardInput.Close();
            }
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var output = new StringBuilder();
            while (await process.StandardOutput.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
            {
                if (PercentOf(line) is { } p)
                {
                    percent?.Invoke(p);
                }
                else if (line.StartsWith("myError:", StringComparison.Ordinal) || line.StartsWith("ERROR:", StringComparison.Ordinal))
                {
                    output.AppendLine(line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim());
                }
            }
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            if (ct.IsCancellationRequested)
            {
                if (File.Exists(image))
                {
                    File.Delete(image);
                }
                ct.ThrowIfCancellationRequested();
            }
            if (process.ExitCode != 0)
            {
                var message = (output.ToString() + await errors.ConfigureAwait(false)).Trim();
                if (File.Exists(image))
                {
                    File.Delete(image);
                }
                throw new IOException($"hdiutil exit code {process.ExitCode}: {(message.Length > 0 ? message : "unknown error")}");
            }
        }
        if (!string.Equals(image, target, StringComparison.Ordinal))
        {
            File.Move(image, target, overwrite: true);
        }
        percent?.Invoke(100);
    }
}
