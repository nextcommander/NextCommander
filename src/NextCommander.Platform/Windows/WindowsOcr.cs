using System.Diagnostics;
using System.Text;

namespace NextCommander.Platform.Windows;

/// <summary>
/// Windows' own text recognition (Windows.Media.Ocr, user's request 19 December 2026), without a WinRT projection in the
/// program: Windows PowerShell 5.1 loads the WinRT types and runs <see cref="Script"/> (the picture decoded by
/// BitmapDecoder, read by OcrEngine.TryCreateFromUserProfileLanguages, one line of output per recognized line). About a
/// second a picture for PowerShell's start. Null when Windows has no OCR language of the user's languages, or the picture
/// cannot be decoded (tesseract is tried then). Not yet tried on a real Windows.
/// </summary>
public static class WindowsOcr
{
    /// <summary>The script; the picture's path comes in NC_OCR_PATH (never put into the command).</summary>
    public const string Script = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
        $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
        $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
        $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
        function Await($operation, [Type]$type) { $task = $asTask.MakeGenericMethod($type).Invoke($null, @($operation)); $null = $task.Wait(-1); $task.Result }
        $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
        if ($null -eq $engine) { exit 3 }
        $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($env:NC_OCR_PATH)) ([Windows.Storage.StorageFile])
        $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
        $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
        $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
        $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
        foreach ($line in $result.Lines) { [Console]::Out.WriteLine($line.Text) }
        """;

    /// <summary>Windows PowerShell 5.1 (the one with WinRT), when it is there.</summary>
    public static string? PowerShell
    {
        get
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10))
            {
                return null;
            }
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
            return File.Exists(path) ? path : null;
        }
    }

    public static bool Available => PowerShell is not null;

    /// <summary>The arguments running <see cref="Script"/> (as -EncodedCommand: UTF-16 in Base64, no quoting).</summary>
    public static IReadOnlyList<string> Arguments =>
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(Script))];

    /// <summary>The picture's text (empty when it has none); null when Windows could not read it.</summary>
    public static async Task<string?> RecognizeAsync(string path, CancellationToken cancellationToken)
    {
        if (PowerShell is not { } program)
        {
            return null;
        }
        var info = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var argument in Arguments)
        {
            info.ArgumentList.Add(argument);
        }
        info.Environment["NC_OCR_PATH"] = Path.GetFullPath(path);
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
}
