using System.Diagnostics;
using NextCommander.Platform.MacOS;

namespace NextCommander.Platform;

/// <summary>
/// Offline text recognition of pictures (user's request, 19 December 2026): macOS' Vision (<see cref="MacTextRecognition"/>),
/// Windows' own (<see cref="Windows.WindowsOcr"/>), else the tesseract program when it is installed
/// (<c>tesseract picture stdout</c>; FM_TESSERACT names it).
/// </summary>
public static class TextRecognition
{
    private static readonly Lazy<string?> s_tesseract = new(FindTesseract);

    public static bool Available => MacTextRecognition.Available || Windows.WindowsOcr.Available || s_tesseract.Value is not null;

    /// <summary>The picture's text (empty when it has none); null when it could not be read.</summary>
    public static async Task<string?> RecognizeAsync(string path, CancellationToken cancellationToken)
    {
        if (MacTextRecognition.Available)
        {
            return await Task.Run(() => MacTextRecognition.Recognize(path), cancellationToken).ConfigureAwait(false);
        }
        if (Windows.WindowsOcr.Available && await Windows.WindowsOcr.RecognizeAsync(path, cancellationToken).ConfigureAwait(false) is { } text)
        {
            return text; // else (no OCR language, a format it cannot decode) tesseract when it is there
        }
        if (s_tesseract.Value is not { } program)
        {
            return null;
        }
        var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(path);
        info.ArgumentList.Add("stdout");
        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return null;
            }
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            _ = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            return process.ExitCode == 0 ? (await output.ConfigureAwait(false)).Trim() : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string? FindTesseract()
    {
        if (Environment.GetEnvironmentVariable("FM_TESSERACT") is { Length: > 0 } named && File.Exists(named))
        {
            return named;
        }
        var name = OperatingSystem.IsWindows() ? "tesseract.exe" : "tesseract";
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (OperatingSystem.IsWindows())
        {
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tesseract-OCR"));
        }
        else
        {
            folders.AddRange(["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"]);
        }
        return folders.Select(f => Path.Combine(f, name)).FirstOrDefault(File.Exists);
    }
}
