using System.Diagnostics;
using System.Text.Json;

namespace NextCommander.Core.Config;

/// <summary>
/// A job that had not ended when the session was saved: a copy or move (<see cref="Kind"/> null, the fields below), or
/// since 20 December 2026 (user's request) any other kind with its inputs in <see cref="Data"/>; passwords are never kept.
/// </summary>
public sealed class SessionJob
{
    /// <summary>What the job does ("pack", "delete" ...); null: a copy or move.</summary>
    public string? Kind { get; set; }

    /// <summary>The job's title as shown (said when it cannot be queued again).</summary>
    public string? Title { get; set; }

    /// <summary>The inputs of a <see cref="Kind"/> job, written by the program's own record of that kind.</summary>
    public JsonElement? Data { get; set; }

    /// <summary>The items copied or moved, as <c>VfsPath</c> texts.</summary>
    public List<string> Sources { get; set; } = [];

    public string Target { get; set; } = string.Empty;

    public bool Move { get; set; }

    /// <summary>Its priority in the queue (kept when it is queued again).</summary>
    public Operations.JobPriority Priority { get; set; } = Operations.JobPriority.Normal;
}

/// <summary>The session as it was a moment ago: the panels' tabs and split sides, the copies and moves not ended.</summary>
public sealed class SessionSnapshot
{
    /// <summary>The program that writes it (a living one: no crash).</summary>
    public int ProcessId { get; set; }

    public DateTime Saved { get; set; }

    public Workspace Tabs { get; set; } = new();

    public int LeftSplit { get; set; }

    public int LeftSecond { get; set; } = -1;

    public int RightSplit { get; set; }

    public int RightSecond { get; set; } = -1;

    public List<SessionJob> Jobs { get; set; } = [];

    /// <summary>
    /// Written by a clean exit that left copies or moves unfinished (<see cref="SessionGuard.End"/>): only these are
    /// offered again (the tabs come back with the settings).
    /// </summary>
    public bool CleanExit { get; set; }

    /// <summary>Worth offering again: tabs or unfinished jobs (after a clean exit only the jobs).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSomething => Jobs.Count > 0 || (!CleanExit && Tabs.Left.Count + Tabs.Right.Count > 0);
}

/// <summary>
/// The crash session restore (user's request, 19 December 2026): while the program runs, <see cref="FileName"/> in the
/// settings folder holds its process id and the session (saved again now and then); a clean exit deletes it, or keeps only
/// the copies and moves it left unfinished (<see cref="SessionSnapshot.CleanExit"/>; user's request, 20 December 2026).
/// At the next start a file whose program is not running any more means the program ended without closing, and its
/// session is offered again; a clean exit's file offers its jobs.
/// </summary>
public sealed class SessionGuard(string directory)
{
    public const string FileName = "session.json";

    private string? _lastWritten;

    public string FilePath { get; } = Path.Combine(directory, FileName);

    /// <summary>This program keeps the file (false: another one running at the same time does).</summary>
    public bool Active { get; private set; }

    /// <summary>
    /// Takes the file over: the previous session when its program ended without closing (null otherwise). While the
    /// writing program is still running (a second copy of the program), this one leaves the file alone.
    /// </summary>
    public SessionSnapshot? Begin(int processId, Func<int, bool>? isRunning = null)
    {
        isRunning ??= IsRunning;
        SessionSnapshot? previous = null;
        if (File.Exists(FilePath))
        {
            try
            {
                previous = JsonSerializer.Deserialize<SessionSnapshot>(File.ReadAllText(FilePath), SettingsStore.JsonOptions);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                previous = null; // unreadable (cut off by the crash): nothing to offer
            }
            if (previous is { CleanExit: false } && previous.ProcessId != processId && isRunning(previous.ProcessId))
            {
                return null;
            }
        }
        Active = true;
        Save(new SessionSnapshot { ProcessId = processId, Saved = DateTime.UtcNow });
        return previous is { HasSomething: true } ? previous : null;
    }

    /// <summary>Writes the session (only when it changed; through a temporary file so a crash never leaves half of it).</summary>
    public void Save(SessionSnapshot snapshot)
    {
        if (!Active)
        {
            return;
        }
        var saved = snapshot.Saved;
        snapshot.Saved = default;
        var text = JsonSerializer.Serialize(snapshot, SettingsStore.JsonOptions);
        snapshot.Saved = saved;
        if (text == _lastWritten)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            snapshot.Saved = DateTime.UtcNow;
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, SettingsStore.JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
            _lastWritten = text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // tried again at the next save
        }
    }

    /// <summary>
    /// A clean exit: the file goes, or, when copies or moves were not finished (<paramref name="unfinished"/>), it keeps
    /// only them, marked <see cref="SessionSnapshot.CleanExit"/>, to be offered at the next start.
    /// </summary>
    public void End(IReadOnlyList<SessionJob>? unfinished = null)
    {
        if (!Active)
        {
            return;
        }
        if (unfinished is { Count: > 0 })
        {
            var kept = new SessionSnapshot { ProcessId = Environment.ProcessId, CleanExit = true, Jobs = [.. unfinished] };
            _lastWritten = null;
            Save(kept);
            Active = false;
            return;
        }
        Active = false;
        try
        {
            File.Delete(FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A process with this id is running and is this program (an id used again by another program does not count).</summary>
    public static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            using var self = Process.GetCurrentProcess();
            return !process.HasExited && string.Equals(process.ProcessName, self.ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
