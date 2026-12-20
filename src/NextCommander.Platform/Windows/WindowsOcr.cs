using System.Diagnostics;
using System.Text;

namespace NextCommander.Platform.Windows;

/// <summary>
/// Windows' own text recognition (Windows.Media.Ocr, user's request 19 December 2026), without a WinRT projection in the
/// program: Windows PowerShell 5.1 loads the WinRT types and runs <see cref="Script"/>. Since 20 December 2026 one
/// PowerShell serves every picture (it took about a second to start for each): the script reads a request per line
/// (the picture's path as UTF-8 in Base64, so no path is ever put into a command) and answers "L text" per recognized
/// line, then "NC-END 0" (read) or "NC-END 1" (the picture could not be decoded); "NC-NOENGINE" when Windows has no OCR
/// language of the user's languages. The process is kept while pictures come and ends after <see cref="IdleTime"/>.
/// Null when Windows could not read a picture (tesseract is tried then). Not yet tried on a real Windows.
/// </summary>
public static class WindowsOcr
{
    /// <summary>The server script.</summary>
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
        if ($null -eq $engine) { [Console]::Out.WriteLine('NC-NOENGINE'); [Console]::Out.Flush(); exit 3 }
        [Console]::Out.WriteLine('NC-READY')
        [Console]::Out.Flush()
        while ($null -ne ($request = [Console]::In.ReadLine())) {
            try {
                $path = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($request))
                $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
                $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
                try {
                    $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
                    $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
                    $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
                    foreach ($line in $result.Lines) { [Console]::Out.WriteLine('L ' + $line.Text) }
                    [Console]::Out.WriteLine('NC-END 0')
                } finally { $stream.Dispose() }
            } catch { [Console]::Out.WriteLine('NC-END 1') }
            [Console]::Out.Flush()
        }
        """;

    /// <summary>How long the PowerShell is kept without a picture.</summary>
    public static TimeSpan IdleTime { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Tests: starts the server in place of Windows PowerShell (its standard input and output).</summary>
    public static Func<(TextWriter Input, TextReader Output, IDisposable Process)?>? StartOverride { get; set; }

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

    public static bool Available => StartOverride is not null || PowerShell is not null;

    /// <summary>The arguments running <see cref="Script"/> (as -EncodedCommand: UTF-16 in Base64, no quoting).</summary>
    public static IReadOnlyList<string> Arguments =>
        ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(Script))];

    /// <summary>A request line: the path as UTF-8 in Base64.</summary>
    public static string Request(string path) => Convert.ToBase64String(Encoding.UTF8.GetBytes(path));

    /// <summary>One answer of the server: the text (empty when the picture has none), null when it could not be read; throws at the end of its output.</summary>
    public static async Task<string?> ReadAnswerAsync(TextReader output, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        while (true)
        {
            var line = await output.ReadLineAsync(cancellationToken).ConfigureAwait(false) ?? throw new EndOfStreamException("The OCR server ended.");
            if (line.StartsWith("NC-END ", StringComparison.Ordinal))
            {
                return line == "NC-END 0" ? text.ToString().TrimEnd('\n') : null;
            }
            if (line.StartsWith("L ", StringComparison.Ordinal))
            {
                text.Append(line, 2, line.Length - 2).Append('\n');
            }
        }
    }

    private static readonly SemaphoreSlim s_gate = new(1, 1);
    private static (TextWriter Input, TextReader Output, IDisposable Process)? s_server;
    private static Timer? s_idle;
    private static bool s_noEngine;

    /// <summary>The picture's text (empty when it has none); null when Windows could not read it.</summary>
    public static async Task<string?> RecognizeAsync(string path, CancellationToken cancellationToken)
    {
        if (!Available || s_noEngine)
        {
            return null;
        }
        await s_gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            s_idle?.Dispose();
            s_idle = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (s_server is null && !await StartAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }
                var (input, output, _) = s_server!.Value;
                try
                {
                    await input.WriteLineAsync(Request(Path.GetFullPath(path)).AsMemory(), cancellationToken).ConfigureAwait(false);
                    await input.FlushAsync(cancellationToken).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(60));
                    return await ReadAnswerAsync(output, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // a server that ended or hangs is not asked again: a new one for the next try
                    Stop();
                    if (e is OperationCanceledException)
                    {
                        throw;
                    }
                }
            }
            return null;
        }
        finally
        {
            if (s_server is not null)
            {
                s_idle = new Timer(_ => StopWhenIdle(), null, IdleTime, Timeout.InfiniteTimeSpan);
            }
            s_gate.Release();
        }
    }

    private static async Task<bool> StartAsync(CancellationToken cancellationToken)
    {
        if (StartOverride is { } start)
        {
            s_server = start();
        }
        else if (PowerShell is { } program)
        {
            var info = new ProcessStartInfo(program)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var argument in Arguments)
            {
                info.ArgumentList.Add(argument);
            }
            try
            {
                var process = Process.Start(info);
                if (process is null)
                {
                    return false;
                }
                _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
                s_server = (process.StandardInput, process.StandardOutput, new ProcessEnd(process));
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }
        if (s_server is not { } server)
        {
            return false;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            var first = await server.Output.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            if (first == "NC-READY")
            {
                return true;
            }
            s_noEngine = first == "NC-NOENGINE"; // no OCR language: not started again
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
        Stop();
        return false;
    }

    private static void StopWhenIdle()
    {
        if (s_gate.Wait(0))
        {
            try
            {
                Stop();
            }
            finally
            {
                s_gate.Release();
            }
        }
    }

    private static void Stop()
    {
        if (s_server is { } server)
        {
            s_server = null;
            try
            {
                server.Input.Dispose(); // the script's loop ends with its input
            }
            catch (IOException)
            {
            }
            server.Process.Dispose();
        }
    }

    /// <summary>Tests: forgets the server and the missing engine.</summary>
    public static void Reset()
    {
        s_gate.Wait();
        try
        {
            s_idle?.Dispose();
            s_idle = null;
            Stop();
            s_noEngine = false;
        }
        finally
        {
            s_gate.Release();
        }
    }

    /// <summary>Ends the PowerShell when it does not end by itself within a few seconds of its input's close.</summary>
    private sealed class ProcessEnd(Process process) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (!process.WaitForExit(3000))
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            process.Dispose();
        }
    }
}
