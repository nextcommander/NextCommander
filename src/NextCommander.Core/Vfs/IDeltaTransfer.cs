namespace NextCommander.Core.Vfs;

/// <summary>Which way a delta copy goes: from this computer to the server or back.</summary>
public enum DeltaDirection
{
    /// <summary>A local file onto an older version on the server.</summary>
    Upload,

    /// <summary>A file of the server onto an older local version.</summary>
    Download,
}

/// <summary>
/// A delta copy: <paramref name="LocalPath"/> (a file of this computer) and <paramref name="RemotePath"/> (a file of the
/// provider's server), the target of the two already there in an older version.
/// </summary>
public sealed record DeltaCopyRequest(string LocalPath, VfsPath RemotePath, DeltaDirection Direction)
{
    /// <summary>The target gets the source's modification time.</summary>
    public bool PreserveTimes { get; init; } = true;

    /// <summary>The speed limit in bytes per second (0: none).</summary>
    public long BytesPerSecond { get; init; }

    /// <summary>Whether the job is paused now: the running tool is stopped meanwhile (null: never paused).</summary>
    public Func<bool>? IsPaused { get; init; }
}

/// <summary>
/// The outcome of a delta copy. Not <see cref="Done"/>: nothing was changed (the tool is missing on one side, or it
/// failed before replacing the target), and the file is copied the normal way; <see cref="Problem"/> says why.
/// </summary>
public sealed record DeltaCopyResult(bool Done, long BytesSent = 0, long BytesReceived = 0, long? LiteralBytes = null, string? Problem = null)
{
    public static DeltaCopyResult NotDone(string problem) => new(false, Problem: problem);
}

/// <summary>
/// A provider that can bring an older version of a file up to date by sending only its changed blocks (rsync over SSH).
/// The copy job asks it for big files whose target exists; when it answers "not done" the normal copy runs.
/// </summary>
public interface IDeltaTransfer
{
    /// <summary>
    /// Copies <see cref="DeltaCopyRequest.LocalPath"/> onto <see cref="DeltaCopyRequest.RemotePath"/> (or back) sending
    /// only the changed blocks. <paramref name="progress"/> gets the bytes of the file done so far (from any thread).
    /// The target is replaced only once the new version is complete: a cancelled or failed copy leaves the old one.
    /// </summary>
    Task<DeltaCopyResult> TryDeltaCopyAsync(DeltaCopyRequest request, Action<long>? progress, CancellationToken cancellationToken);
}
