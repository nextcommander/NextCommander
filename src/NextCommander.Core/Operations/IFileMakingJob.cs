namespace NextCommander.Core.Operations;

/// <summary>
/// A job that makes new files and may replace originals in place (the PDF tools, encryption): what Ctrl+Z
/// takes away and brings back.
/// </summary>
public interface IFileMakingJob
{
    string Title { get; }

    /// <summary>Files made (full local paths).</summary>
    IReadOnlyList<string> Made { get; }

    /// <summary>Files made, of any place (Convert to PDF writes to servers too); by default <see cref="Made"/>.</summary>
    IReadOnlyList<Vfs.VfsPath> MadePaths => [.. Made.Select(Vfs.VfsPath.Local)];

    /// <summary>Originals replaced in place that went to the Recycle Bin.</summary>
    IReadOnlyList<string> TrashedOriginals { get; }

    /// <summary>Originals replaced in place that were deleted for good.</summary>
    IReadOnlyList<string> DeletedOriginals { get; }

    /// <summary>When the originals started going to the Recycle Bin.</summary>
    DateTime? TrashedSince { get; }

    /// <summary>
    /// Files of other places written over, each with a copy of what was there before (a local file): Ctrl+Z writes the
    /// copy back instead of removing the file made.
    /// </summary>
    IReadOnlyList<(Vfs.VfsPath Path, string Copy)> KeptOriginals => [];
}
