using System.Diagnostics;
using System.Text;

namespace NextCommander.Core.Ai;

/// <summary>What writes down the assistant's recordings.</summary>
public enum AiSpeechEngine
{
    /// <summary>The chosen AI service (OpenAI, Gemini, Groq ... ; not every service takes audio).</summary>
    Service,
    /// <summary>whisper.cpp's whisper-cli on this computer, with a ggml model file.</summary>
    WhisperCli,
    /// <summary>mlx_whisper (Apple silicon) on this computer, with a model of the Hugging Face hub.</summary>
    MlxWhisper,
    /// <summary>An OpenAI-compatible speech server (faster-whisper-server, LocalAI, whisper.cpp's server ...): <c>audio/transcriptions</c>.</summary>
    LocalServer,
}

/// <summary>Runs a program: its path, its arguments; the exit code and what it wrote (both outputs).</summary>
public delegate Task<(int ExitCode, string Output)> ProgramRunner(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken);

/// <summary>
/// Speech to text on this computer (user's request, 5 December 2026: Claude, DeepSeek, xAI, OpenRouter and Ollama take
/// no audio): whisper-cli (whisper.cpp) or mlx_whisper run on a temporary WAV file; the text file they write is read
/// back. Nothing leaves the computer.
/// </summary>
public sealed class LocalWhisper(AiSpeechEngine engine, string? program, string? model, ProgramRunner? runner = null) : IAiTranscriber
{
    /// <summary>mlx_whisper's model when none is set.</summary>
    public const string DefaultMlxModel = "mlx-community/whisper-large-v3-turbo";

    private readonly ProgramRunner _run = runner ?? RunAsync;

    public bool CanTranscribe => engine is AiSpeechEngine.WhisperCli or AiSpeechEngine.MlxWhisper;

    /// <summary>"whisper-cli on this computer".</summary>
    public string Description => engine == AiSpeechEngine.MlxWhisper ? "mlx_whisper" : "whisper-cli";

    /// <summary>The program's names, the first found on the PATH and the usual install folders is used.</summary>
    public static string[] ProgramNames(AiSpeechEngine engine) => engine switch
    {
        AiSpeechEngine.WhisperCli => OperatingSystem.IsWindows() ? ["whisper-cli.exe", "whisper-cpp.exe"] : ["whisper-cli", "whisper-cpp"],
        AiSpeechEngine.MlxWhisper => ["mlx_whisper"],
        _ => [],
    };

    /// <summary>The program to run: the one set, else the first of <see cref="ProgramNames"/> found; null when none.</summary>
    public static string? FindProgram(AiSpeechEngine engine, string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!OperatingSystem.IsWindows())
        {
            dirs.AddRange(["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", Path.Combine(home, ".local", "bin")]);
            // pip install --user on macOS: ~/Library/Python/3.x/bin
            var python = Path.Combine(home, "Library", "Python");
            if (Directory.Exists(python))
            {
                dirs.AddRange(Directory.GetDirectories(python).OrderDescending(StringComparer.Ordinal).Select(d => Path.Combine(d, "bin")));
            }
        }
        return ProgramNames(engine).SelectMany(name => dirs.Select(dir => Path.Combine(dir, name))).FirstOrDefault(File.Exists);
    }

    public async Task<string> TranscribeAsync(byte[] wav, string? language, CancellationToken cancellationToken)
    {
        var exe = FindProgram(engine, program)
            ?? throw new AiException(engine == AiSpeechEngine.MlxWhisper
                ? "mlx_whisper was not found: install it (pip install mlx-whisper) or set its path in Configuration > Operation > AI."
                : "whisper-cli was not found: install whisper.cpp (brew install whisper-cpp) or set its path in Configuration > Operation > AI.");
        if (engine == AiSpeechEngine.WhisperCli && (string.IsNullOrWhiteSpace(model) || !File.Exists(model.Trim())))
        {
            throw new AiException("whisper-cli needs a model file (ggml-*.bin, e.g. ggml-large-v3-turbo.bin from huggingface.co/ggerganov/whisper.cpp): Configuration > Operation > AI.");
        }
        var folder = Path.Combine(NextCommander.Core.Config.PrivateTemp.Root, "NextCommander", "speech", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var input = Path.Combine(folder, "speech.wav");
            await File.WriteAllBytesAsync(input, wav, cancellationToken).ConfigureAwait(false);
            var lang = string.IsNullOrWhiteSpace(language) ? null : language.Trim();
            List<string> arguments = engine == AiSpeechEngine.MlxWhisper
                ? [input, "--model", string.IsNullOrWhiteSpace(model) ? DefaultMlxModel : model.Trim(), "--output-format", "txt", "--output-dir", folder, "--verbose", "False", .. lang is null ? Array.Empty<string>() : ["--language", lang]]
                : ["-m", model!.Trim(), "-f", input, "-otxt", "-of", Path.Combine(folder, "speech"), "-nt", "-l", lang ?? "auto"];
            (int ExitCode, string Output) result;
            try
            {
                result = await _run(exe, arguments, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
            {
                throw new AiException($"{Path.GetFileName(exe)} could not be started: {ex.Message}");
            }
            var output = Path.Combine(folder, "speech.txt");
            if (!File.Exists(output))
            {
                var tail = result.Output.Trim();
                throw new AiException($"{Path.GetFileName(exe)} wrote nothing (exit code {result.ExitCode})." + (tail.Length > 0 ? "\n" + (tail.Length > 600 ? tail[^600..] : tail) : string.Empty));
            }
            var text = await File.ReadAllTextAsync(output, cancellationToken).ConfigureAwait(false);
            return string.Join(' ', text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Runs a program and waits for it (both outputs read, so it never blocks on a full pipe).</summary>
    private static async Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        // a GUI app on macOS starts with a short PATH: mlx_whisper needs ffmpeg from Homebrew
        if (!OperatingSystem.IsWindows())
        {
            start.Environment["PATH"] = string.Join(Path.PathSeparator, new[] { start.Environment.TryGetValue("PATH", out var path) ? path : null, "/opt/homebrew/bin", "/usr/local/bin" }.Where(p => !string.IsNullOrEmpty(p)));
        }
        using var process = Process.Start(start) ?? throw new IOException($"{program} did not start.");
        var output = new StringBuilder();
        var reading = Task.WhenAll(
            Task.Run(async () => output.Append(await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false)), cancellationToken),
            Task.Run(async () => output.Append(await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false)), cancellationToken));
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
