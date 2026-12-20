using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Rsync;

/// <summary>A command running on the server: its input, output and end (an SSH exec channel; a local process in tests).</summary>
public interface IRemoteProcess : IAsyncDisposable
{
    /// <summary>What is written goes to the command's standard input; disposing it ends the input.</summary>
    Stream Input { get; }

    /// <summary>The command's standard output; ends when the command ends.</summary>
    Stream Output { get; }

    /// <summary>The exit code (null when the server gave none).</summary>
    Task<int?> Completion { get; }

    /// <summary>What the command wrote to its error output (once it ended).</summary>
    string Error { get; }

    /// <summary>Stops the command.</summary>
    void Cancel();
}

/// <summary>Runs commands on the server for the delta copy.</summary>
public interface IRemoteExec
{
    /// <summary>The output of a short command and its exit code (null: none).</summary>
    Task<(int? ExitCode, string Output)> RunAsync(string command, CancellationToken cancellationToken);

    /// <summary>Starts a command whose input and output are streamed.</summary>
    IRemoteProcess Start(string command);
}

/// <summary>
/// Delta copy over SSH with the rsync of this computer and of the server, through the program's own SSH login (agent, key,
/// password, jump host, proxy, host key check: none of it has to be set up again for an <c>ssh</c> program).
/// <para>
/// rsync talks to its other side through a "remote shell" it starts (<c>-e</c>) with the server's name and the command to run
/// there (<c>rsync --server ...</c>). That shell is the program itself (<see cref="RsyncBridge"/>, through a small script)
/// that writes the command into a file and joins its standard input and output to two named pipes (FIFOs) in a folder only
/// the user can enter. The program doing the copy reads the command,
/// checks it (only <c>rsync --server</c> with options; the path given to rsync is a placeholder, replaced by the real one in
/// single quotes), runs it on an exec channel of its SSH session and pumps the pipes to and from that channel. So the data
/// goes through the session already logged in, and no other program needs the password or the keys.
/// </para>
/// <para>
/// rsync writes into a temporary file beside the target and renames it over the target at the end (no <c>--inplace</c>):
/// a cancelled or failed copy leaves the old version whole. The whole file is checked by rsync's own checksum after the
/// transfer. Times: <c>-t</c> when the copy keeps them; permissions are not sent (an existing target keeps its own, as with
/// the normal copy; the copy job sets the source's afterwards where it does so for the normal copy). <c>--ignore-times</c>:
/// the file is always compared, as the normal copy always copies.
/// </para>
/// Windows is left out: an rsync there (Cygwin, MSYS) sees other paths, and the named pipes are POSIX ones.
/// </summary>
public static partial class RsyncDelta
{
    /// <summary>The server's name given to rsync (only passed to the script, which ignores it).</summary>
    internal const string Host = "nc";

    /// <summary>The remote path given to rsync, replaced by the real one in the command run on the server.</summary>
    internal const string Placeholder = "/nc-delta-target";

    /// <summary>Tests: the local rsync to use (null: none found).</summary>
    public static Func<string?> FindLocal { get; set; } = FindOnPath;

    /// <summary>The rsync on this computer's PATH (not on Windows).</summary>
    public static string? FindOnPath()
    {
        if (OperatingSystem.IsWindows())
        {
            return null;
        }
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin").Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Concat(["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"]))
        {
            var candidate = Path.Combine(folder, "rsync");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    /// <summary>The command telling whether the server has rsync (its path on the output, exit code 0).</summary>
    public const string ProbeCommand = "command -v rsync";

    /// <summary>Whether a probe's answer says the server has rsync.</summary>
    public static bool ProbeFound(int? exitCode, string output) => exitCode == 0 && output.Trim().Length > 0;

    /// <summary>The arguments of the local rsync.</summary>
    internal static List<string> LocalArguments(DeltaCopyRequest request, string remoteShell)
    {
        var arguments = new List<string> { "--ignore-times", "--progress", "--stats" };
        if (request.PreserveTimes)
        {
            arguments.Add("-t");
        }
        if (request.BytesPerSecond > 0)
        {
            arguments.Add("--bwlimit=" + Math.Max(1, request.BytesPerSecond / 1024).ToString(CultureInfo.InvariantCulture));
        }
        arguments.Add("-e");
        arguments.Add(remoteShell);
        var remote = Host + ":" + Placeholder;
        if (request.Direction == DeltaDirection.Upload)
        {
            arguments.Add(request.LocalPath);
            arguments.Add(remote);
        }
        else
        {
            arguments.Add(remote);
            arguments.Add(request.LocalPath);
        }
        return arguments;
    }

    /// <summary>
    /// The command run on the server from the arguments rsync gave its remote shell (the server's name, then
    /// <c>rsync --server [--sender] options . path</c>): options only, the placeholder path replaced by
    /// <paramref name="remotePath"/>, every word in single quotes. Null when they are not such a command.
    /// </summary>
    internal static string? RemoteCommand(IReadOnlyList<string> shellArguments, string remotePath)
    {
        var server = -1;
        for (var i = 0; i < shellArguments.Count; i++)
        {
            if (shellArguments[i] == "--server")
            {
                server = i;
                break;
            }
        }
        if (server < 1 || Path.GetFileName(shellArguments[server - 1]) != "rsync")
        {
            return null;
        }
        var dot = -1;
        for (var i = server + 1; i < shellArguments.Count; i++)
        {
            if (shellArguments[i] == ".")
            {
                dot = i;
                break;
            }
            if (!shellArguments[i].StartsWith('-'))
            {
                return null; // only options before the "."
            }
        }
        // the path must be the placeholder: with protected arguments (-s) the paths would come later, over the connection
        if (dot < 0 || dot != shellArguments.Count - 2 || shellArguments[^1].Replace("\\", string.Empty, StringComparison.Ordinal) != Placeholder)
        {
            return null;
        }
        var command = new StringBuilder("rsync");
        for (var i = server; i < dot; i++)
        {
            command.Append(' ').Append(PosixShell.Quote(shellArguments[i]));
        }
        command.Append(" . ").Append(PosixShell.Quote(remotePath));
        return command.ToString();
    }

    private static readonly Regex s_progress = new(@"^\s*(?<bytes>[\d,.']+)\s+\d{1,3}%", RegexOptions.CultureInvariant);

    /// <summary>The bytes done in one progress line of rsync ("  1,234,567  42%  1.20MB/s  0:00:10"), else null.</summary>
    internal static long? ParseProgress(string line)
    {
        var match = s_progress.Match(line);
        if (!match.Success)
        {
            return null;
        }
        var digits = new string([.. match.Groups["bytes"].Value.Where(char.IsAsciiDigit)]);
        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var bytes) ? bytes : null;
    }

    private static readonly Regex s_sentReceived = new(@"^sent\s+(?<sent>[\d,.']+)\s+bytes\s+received\s+(?<received>[\d,.']+)\s+bytes",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    private static readonly Regex s_literal = new(@"^(?:Literal|Unmatched) data:\s+(?<bytes>[\d,.']+)", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>
    /// The statistics of rsync's output (<c>--stats</c>): the bytes sent and received by this side and the data that went
    /// over as it is ("Literal data" of rsync 3, "Unmatched data" of openrsync).
    /// </summary>
    internal static (long Sent, long Received, long? Literal) ParseStats(string output)
    {
        static long Number(string text) =>
            long.TryParse(new string([.. text.Where(char.IsAsciiDigit)]), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var totals = s_sentReceived.Match(output);
        var literal = s_literal.Match(output);
        return (totals.Success ? Number(totals.Groups["sent"].Value) : 0, totals.Success ? Number(totals.Groups["received"].Value) : 0,
            literal.Success ? Number(literal.Groups["bytes"].Value) : null);
    }

    /// <summary>
    /// The program started as the bridge (<see cref="RsyncBridge"/>): this program's file, or "dotnet" and its dll when it
    /// was started so. Tests set another one. Null: none (no delta copy).
    /// </summary>
    public static Func<IReadOnlyList<string>?> BridgeProgram { get; set; } = DefaultBridge;

    private static IReadOnlyList<string>? DefaultBridge()
    {
        if (Environment.ProcessPath is not { Length: > 0 } program)
        {
            return null;
        }
        if (string.Equals(Path.GetFileNameWithoutExtension(program), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var dll = Environment.GetCommandLineArgs().FirstOrDefault();
            return dll is { Length: > 0 } && dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && File.Exists(dll) ? [program, Path.GetFullPath(dll)] : null;
        }
        return [program];
    }

    /// <summary>
    /// The remote shell rsync starts (a script, as rsync splits its <c>-e</c> at spaces): the bridge with the folder and
    /// rsync's arguments.
    /// </summary>
    internal static string Script(string folder, IReadOnlyList<string> bridge) =>
        "#!/bin/sh\n"
        + "exec " + string.Join(' ', bridge.Select(PosixShell.Quote)) + " " + RsyncBridge.Switch + " " + PosixShell.Quote(folder) + " \"$@\"\n";

    /// <summary>
    /// Copies a file with rsync through <paramref name="remote"/>. Not done (nothing changed) when rsync is missing here,
    /// when the command it wants to run is not the expected one, or when it fails; cancelling stops both sides.
    /// </summary>
    public static async Task<DeltaCopyResult> RunAsync(IRemoteExec remote, DeltaCopyRequest request, Action<long>? progress, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows() || FindLocal() is not { } rsync)
        {
            return DeltaCopyResult.NotDone("rsync is not installed on this computer.");
        }
        if (BridgeProgram() is not { Count: > 0 } bridge)
        {
            return DeltaCopyResult.NotDone("The program's own file is not known (it runs the connection for rsync).");
        }
        var folder = PrivateTemp.Folder("nc-rsync");
        try
        {
            if (folder.Any(char.IsWhiteSpace))
            {
                return DeltaCopyResult.NotDone("The temporary folder's path has spaces, which rsync cannot take as its remote shell.");
            }
            var up = Path.Combine(folder, "up");
            var down = Path.Combine(folder, "down");
            var script = Path.Combine(folder, "rsh");
            if (!await MakeFifoAsync(up, down, cancellationToken).ConfigureAwait(false))
            {
                return DeltaCopyResult.NotDone("Could not make the named pipes for rsync.");
            }
            await File.WriteAllTextAsync(script, Script(folder, bridge), cancellationToken).ConfigureAwait(false);
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return await RunInAsync(remote, request, rsync, folder, script, up, down, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a pipe still open: left in the private temp folder
            }
        }
    }

    private static async Task<bool> MakeFifoAsync(string up, string down, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("mkfifo") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        start.ArgumentList.Add("-m");
        start.ArgumentList.Add("600");
        start.ArgumentList.Add(up);
        start.ArgumentList.Add(down);
        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return false;
            }
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0 && File.Exists(up) && File.Exists(down);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static async Task<DeltaCopyResult> RunInAsync(IRemoteExec remote, DeltaCopyRequest request, string rsync, string folder, string script,
        string up, string down, Action<long>? progress, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(rsync)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in LocalArguments(request, script))
        {
            start.ArgumentList.Add(argument);
        }
        start.Environment["LC_ALL"] = "C"; // numbers without the locale's separators
        start.Environment["RSYNC_PROTECT_ARGS"] = "0"; // the paths in the command (the placeholder is replaced there)
        start.Environment.Remove("RSYNC_OLD_ARGS");
        start.Environment.Remove("RSYNC_RSH");

        using var process = Process.Start(start) ?? throw new IOException("rsync could not be started.");
        process.StandardInput.Close();
        var output = new StringBuilder();
        var reading = ReadOutputAsync(process.StandardOutput, output, progress);
        var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        IRemoteProcess? running = null;
        Task? pumpUp = null;
        Task? pumpDown = null;
        try
        {
            // the script has run once its file of arguments is there
            var arguments = Path.Combine(folder, "args");
            while (!File.Exists(arguments))
            {
                if (process.HasExited)
                {
                    await reading.ConfigureAwait(false);
                    return DeltaCopyResult.NotDone("rsync ended before connecting: " + LastLine(await errors.ConfigureAwait(false)));
                }
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }
            var words = (await File.ReadAllTextAsync(arguments, cancellationToken).ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (RemoteCommand(words, request.RemotePath.Path) is not { } command)
            {
                Kill(process);
                return DeltaCopyResult.NotDone("rsync asked for an unexpected command on the server.");
            }

            running = remote.Start(command);
            var channel = running;
            pumpUp = Task.Run(async () =>
            {
                try
                {
                    await using var from = new FileStream(up, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, useAsync: false);
                    await CopyAsync(from, channel.Input).ConfigureAwait(false);
                }
                finally
                {
                    await channel.Input.DisposeAsync().ConfigureAwait(false); // the end of the server's input
                }
            }, CancellationToken.None);
            pumpDown = Task.Run(async () =>
            {
                await using var to = new FileStream(down, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1, useAsync: false);
                await CopyAsync(channel.Output, to).ConfigureAwait(false);
            }, CancellationToken.None);

            using (PauseWatch(process, request.IsPaused))
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            await reading.ConfigureAwait(false);
            var problem = await errors.ConfigureAwait(false);
            // the server's side ends with the connection's end; a hung one is stopped
            try
            {
                await running.Completion.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                running.Cancel();
            }
            if (process.ExitCode != 0)
            {
                var serverError = running.Completion.IsCompleted ? running.Error : string.Empty;
                var pumpError = (pumpUp.Exception ?? pumpDown.Exception)?.InnerException?.Message;
                return DeltaCopyResult.NotDone($"rsync failed (exit code {process.ExitCode}): "
                    + LastLine(serverError.Length > 0 ? serverError : pumpError ?? problem));
            }
            var stats = ParseStats(output.ToString());
            return new DeltaCopyResult(true, stats.Sent, stats.Received, stats.Literal);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            running?.Cancel();
            throw;
        }
        finally
        {
            if (!process.HasExited)
            {
                Kill(process);
            }
            if (pumpUp is not null || pumpDown is not null)
            {
                Unblock(up, FileAccess.Write);
                Unblock(down, FileAccess.Read);
                try
                {
                    await Task.WhenAll(pumpUp ?? Task.CompletedTask, pumpDown ?? Task.CompletedTask).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or ObjectDisposedException or UnauthorizedAccessException
                    or InvalidOperationException or OperationCanceledException or Renci.SshNet.Common.SshException)
                {
                    // a pump ended by the other side going away
                }
            }
            if (running is not null)
            {
                await running.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Opens a named pipe's other end a moment without waiting (O_NONBLOCK), so that a pump still waiting to open it returns
    /// (and then sees its end); nothing happens when no one waits.
    /// </summary>
    private static void Unblock(string fifo, FileAccess access)
    {
        var flags = (access == FileAccess.Write ? 1 : 0) | (OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD() ? 0x4 : 0x800);
        var handle = Native.Open(fifo, flags);
        if (handle >= 0)
        {
            _ = Native.Close(handle);
        }
    }

    /// <summary>
    /// Stops the local rsync while the job is paused and lets it go on when it is resumed (SIGSTOP / SIGCONT, looked at
    /// every quarter second; 20 December 2026: a paused job's rsync went on); null when nothing can pause it.
    /// </summary>
    private static IDisposable? PauseWatch(Process process, Func<bool>? isPaused)
    {
        if (isPaused is null || OperatingSystem.IsWindows())
        {
            return null;
        }
        var stop = OperatingSystem.IsLinux() ? 19 : 17; // SIGSTOP
        var go = OperatingSystem.IsLinux() ? 18 : 19; // SIGCONT
        var gate = new object();
        var stopped = false;
        var ended = false;
        int id;
        try
        {
            id = process.Id;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        var timer = new Timer(_ =>
        {
            lock (gate)
            {
                if (ended)
                {
                    return; // a tick after the end
                }
                var paused = isPaused();
                if (paused != stopped)
                {
                    stopped = paused;
                    _ = Native.Signal(id, paused ? stop : go);
                }
            }
        }, null, 250, 250);
        return new PauseWatcher(timer, () =>
        {
            lock (gate)
            {
                ended = true;
                if (stopped)
                {
                    stopped = false;
                    _ = Native.Signal(id, go); // never left stopped
                }
            }
        });
    }

    private sealed class PauseWatcher(Timer timer, Action end) : IDisposable
    {
        public void Dispose()
        {
            timer.Dispose();
            end();
        }
    }

    private static partial class Native
    {
        [System.Runtime.InteropServices.LibraryImport("libc", EntryPoint = "kill")]
        public static partial int Signal(int process, int signal);

        [System.Runtime.InteropServices.LibraryImport("libc", EntryPoint = "open", StringMarshalling = System.Runtime.InteropServices.StringMarshalling.Utf8)]
        public static partial int Open(string path, int flags);

        [System.Runtime.InteropServices.LibraryImport("libc", EntryPoint = "close")]
        public static partial int Close(int handle);
    }

    private static async Task CopyAsync(Stream from, Stream to)
    {
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await from.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
            await to.FlushAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Reads rsync's output: progress lines (ended by \r or \n) as they come, the rest kept for the statistics.</summary>
    private static async Task ReadOutputAsync(StreamReader reader, StringBuilder output, Action<long>? progress)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        int read;
        while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                var c = buffer[i];
                if (c is '\r' or '\n')
                {
                    if (line.Length > 0 && ParseProgress(line.ToString()) is { } done)
                    {
                        progress?.Invoke(done);
                    }
                    else if (output.Length < 64 * 1024)
                    {
                        output.Append(line).Append('\n');
                    }
                    line.Clear();
                }
                else if (line.Length < 4096)
                {
                    line.Append(c);
                }
            }
        }
        if (line.Length > 0 && output.Length < 64 * 1024)
        {
            output.Append(line);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // ended already
        }
    }

    private static string LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "no message";
}
