using System.Diagnostics;
using NextCommander.Platform;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// Pictures SkiaSharp has no decoder for here, read by the picture tool through a program of the system that turns them
/// into a JPEG at the highest quality, its EXIF data (orientation, date taken, place) kept; the tool then reads that
/// JPEG, and with *Keep the format* the new picture is a JPEG:
/// <list type="bullet">
/// <item>HEIC / HEIF / AVIF (7 December 2026): macOS's own sips, else libheif's heif-dec / heif-convert, else ImageMagick.</item>
/// <item>Camera RAW (CR2, CR3, NEF, ARW, DNG, ORF, RW2, RAF ...; user's request, 7 December 2026): sips (Apple's RAW
/// decoder), else ImageMagick (with its libraw delegate), else darktable-cli.</item>
/// </list>
/// </summary>
public static class SystemPictureConverter
{
    private static readonly Lazy<(string Program, Func<string, string, string[]> Arguments)?> s_heic = new(() => FindProgram(raw: false));
    private static readonly Lazy<(string Program, Func<string, string, string[]> Arguments)?> s_raw = new(() => FindProgram(raw: true));

    /// <summary>Whether a file of <paramref name="extension"/> goes through a converter.</summary>
    public static bool Handles(string extension) => Core.Imaging.PictureOptions.ReadAsJpeg(extension);

    /// <summary>The converter to use (tests set their own; null: the system's).</summary>
    internal static Func<string, string, CancellationToken, Task>? Override { get; set; }

    /// <summary>The program and its arguments for <c>input</c> → <c>output</c> (null: none is installed).</summary>
    internal static (string Program, Func<string, string, string[]> Arguments)? FindProgram(bool raw)
    {
        if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/sips"))
        {
            return ("/usr/bin/sips", (input, output) => ["-s", "format", "jpeg", "-s", "formatOptions", "100", input, "--out", output]);
        }
        if (!raw)
        {
            foreach (var name in new[] { "heif-dec", "heif-convert" })
            {
                if (Find(name) is { } path)
                {
                    return (path, (input, output) => ["-q", "100", input, output]);
                }
            }
        }
        if (Find("magick") is { } magick)
        {
            // -auto-orient: the pixels upright and the orientation tag reset, whatever the delegate did
            return (magick, (input, output) => [input, "-auto-orient", "-quality", "100", output]);
        }
        if (raw && Find("darktable-cli") is { } darktable)
        {
            return (darktable, (input, output) => [input, output, "--core", "--conf", "plugins/imageio/format/jpeg/quality=100"]);
        }
        return null;
    }

    /// <summary>Whether a file of <paramref name="extension"/> goes through a converter and one is there.</summary>
    public static bool Available(string extension) => Handles(extension)
        && (Override is not null || (Core.Imaging.PictureOptions.IsRaw(extension) ? s_raw : s_heic).Value is not null);

    /// <summary>The picture <paramref name="data"/> as a JPEG.</summary>
    /// <exception cref="InvalidDataException">No converter is installed, or it could not read the picture.</exception>
    public static async Task<byte[]> ToJpegAsync(byte[] data, string extension, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), "NextCommander-picture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var input = Path.Combine(folder, "picture." + extension.ToLowerInvariant());
            var output = Path.Combine(folder, "picture.jpg");
            await File.WriteAllBytesAsync(input, data, cancellationToken).ConfigureAwait(false);
            if (Override is { } convert)
            {
                await convert(input, output, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var raw = Core.Imaging.PictureOptions.IsRaw(extension);
                var (program, arguments) = (raw ? s_raw : s_heic).Value
                    ?? throw new InvalidDataException(raw
                        ? "Camera RAW pictures need ImageMagick or darktable on this system."
                        : "HEIC pictures need heif-dec (libheif) or ImageMagick on this system.");
                await RunAsync(program, arguments(input, output), cancellationToken).ConfigureAwait(false);
            }
            return File.Exists(output) && new FileInfo(output).Length > 0
                ? await File.ReadAllBytesAsync(output, cancellationToken).ConfigureAwait(false)
                : throw new InvalidDataException("The picture could not be converted.");
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // left in the temp folder
            }
        }
    }

    private static readonly string[] s_extraFolders = ["/opt/homebrew/bin", "/usr/local/bin"];

    private static string? Find(string name)
    {
        if (PlatformServiceBase.FindOnPath(name) is { } found)
        {
            return found;
        }
        // a GUI app on macOS starts with a short PATH
        return s_extraFolders.Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
    }

    private static async Task RunAsync(string program, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new InvalidDataException($"{Path.GetFileName(program)} did not start.");
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        await output.ConfigureAwait(false);
        var message = (await error.ConfigureAwait(false)).Trim();
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException(message.Length > 0 ? message : $"{Path.GetFileName(program)} could not convert the picture.");
        }
    }
}
