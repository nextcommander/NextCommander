using System.Diagnostics;
using System.Globalization;

namespace NextCommander.Core.Cleanup;

/// <summary>Finding and running the programs of the system the disk cleanup uses (pnputil, apt-get, tmutil ...).</summary>
public static class CleanupPrograms
{
    /// <summary>The full path of a program on the PATH or in the system's folders; null when it is not there.</summary>
    public static string? Find(string name)
    {
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (OperatingSystem.IsWindows())
        {
            dirs.Insert(0, Environment.SystemDirectory);
        }
        else
        {
            dirs.AddRange(["/usr/bin", "/bin", "/usr/sbin", "/sbin", "/usr/local/bin", "/opt/homebrew/bin", "/snap/bin"]);
        }
        var names = OperatingSystem.IsWindows() && !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? new[] { name + ".exe", name } : [name];
        return names.SelectMany(n => dirs.Select(d => Path.Combine(d, n))).FirstOrDefault(File.Exists);
    }

    /// <summary>Runs a program and waits for it; its standard output (its errors after it when it failed).</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true, // a question it asks gets no answer instead of waiting
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        if (!OperatingSystem.IsWindows())
        {
            start.Environment["LC_ALL"] = "C"; // the outputs read are the English ones
            start.Environment["DEBIAN_FRONTEND"] = "noninteractive";
        }
        using var process = Process.Start(start) ?? throw new IOException($"{program} did not start.");
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        var text = await output.ConfigureAwait(false);
        var failure = await errors.ConfigureAwait(false);
        return (process.ExitCode, process.ExitCode == 0 || failure.Length == 0 ? text : text + failure);
    }

    /// <summary>Runs a program found by name; null output when it is not there or could not start.</summary>
    internal static async Task<(int ExitCode, string Output)?> TryRunAsync(CleanupEnvironment environment, string name, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        if (environment.FindProgram(name) is not { } program)
        {
            return null;
        }
        try
        {
            return await environment.Run(program, arguments, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Runs a program for the cleaning; a failure is an error line.</summary>
    internal static async Task<string?> CleanWithAsync(CleanupEnvironment environment, string name, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        var result = await TryRunAsync(environment, name, arguments, ct).ConfigureAwait(false);
        if (result is null)
        {
            return $"{name}: could not be started.";
        }
        if (result.Value.ExitCode == 0)
        {
            return null;
        }
        var text = result.Value.Output.Trim();
        return $"{name} {string.Join(' ', arguments)}: exit code {result.Value.ExitCode.ToString(CultureInfo.InvariantCulture)}" + (text.Length > 0 ? " — " + (text.Length > 300 ? text[^300..] : text) : string.Empty);
    }

    /// <summary>The lines of an output, trimmed, without empty ones.</summary>
    internal static IEnumerable<string> Lines(string output) =>
        output.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
}
