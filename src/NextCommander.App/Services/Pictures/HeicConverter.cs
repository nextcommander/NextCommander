using System.Diagnostics;
using NextCommander.Platform;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// HEIC / HEIF / AVIF pictures for the picture tool (7 December 2026): SkiaSharp has no decoder for them here, so a
/// program of the system turns them into a JPEG at the highest quality, its EXIF data (orientation, date taken, place)
/// kept: macOS's own sips, else libheif's heif-dec / heif-convert, else ImageMagick. The tool then reads that JPEG;
/// with *Keep the format* the new picture is a JPEG.
/// </summary>
public static class HeicConverter
{
    private static readonly Lazy<(string Program, Func<string, string, string[]> Arguments)?> s_program = new(FindProgram);

    /// <summary>Whether a file of <paramref name="extension"/> goes through a converter.</summary>
    public static bool Handles(string extension) => Core.Imaging.PictureOptions.ReadAsJpeg(extension);

    /// <summary>The converter to use (tests set their own; null: the system's).</summary>
    internal static Func<string, string, CancellationToken, Task>? Override { get; set; }

    /// <summary>The program and its arguments for <c>input</c> → <c>output</c> (null: none is installed).</summary>
    internal static (string Program, Func<string, string, string[]> Arguments)? FindProgram()
    {
        if (OperatingSystem.IsMacOS() && File.Exists("/usr/bin/sips"))
        {
            return ("/usr/bin/sips", (input, output) => ["-s", "format", "jpeg", "-s", "formatOptions", "100", input, "--out", output]);
        }
        foreach (var name in new[] { "heif-dec", "heif-convert" })
        {
            if (Find(name) is { } path)
            {
                return (path, (input, output) => ["-q", "100", input, output]);
            }
        }
        if (Find("magick") is { } magick)
        {
            return (magick, (input, output) => [input, "-quality", "100", output]);
        }
        return null;
    }

    /// <summary>Whether HEIC pictures can be read on this computer.</summary>
    public static bool Available => Override is not null || s_program.Value is not null;

    /// <summary>The picture <paramref name="data"/> as a JPEG.</summary>
    /// <exception cref="InvalidDataException">No converter is installed, or it could not read the picture.</exception>
    public static async Task<byte[]> ToJpegAsync(byte[] data, string extension, CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Path.GetTempPath(), "NextCommander-heic-" + Guid.NewGuid().ToString("N"));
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
                var (program, arguments) = s_program.Value
                    ?? throw new InvalidDataException("HEIC pictures need heif-dec (libheif) or ImageMagick on this system.");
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
