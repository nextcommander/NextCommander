using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Columns;

/// <summary>A change of one song's tags.</summary>
public sealed record MusicTagEdit(VfsPath Path, MusicTagChange Change);

/// <summary>A song whose tags were changed: its tags before and the change written (undo writes them back).</summary>
public sealed record MusicTagDone(VfsPath Path, MusicTagValues Before, MusicTagChange Change);

/// <summary>
/// Writes the music tag editor's changes (user's request, 20 December 2026): a local song in place; a song of a server
/// downloaded into a temp file, changed there and uploaded back through its provider; a song in an archive (or another
/// place that cannot be written) is refused with the reason. <see cref="Done"/> keeps what each song had, for Ctrl+Z.
/// </summary>
public sealed class MusicTagJob : FileJob
{
    private readonly ProviderRegistry _registry;
    private readonly IReadOnlyList<MusicTagEdit> _edits;
    private readonly List<MusicTagDone> _done = [];

    public MusicTagJob(ProviderRegistry registry, IReadOnlyList<MusicTagEdit> edits, string title = "Edit music tags")
        : base(title)
    {
        _registry = registry;
        _edits = edits;
    }

    /// <summary>The changes this job writes (the session restore keeps them).</summary>
    public IReadOnlyList<MusicTagEdit> Edits => _edits;

    /// <summary>The songs changed, with their tags before.</summary>
    public IReadOnlyList<MusicTagDone> Done
    {
        get
        {
            lock (_done)
            {
                return [.. _done];
            }
        }
    }

    /// <summary>The changes that write the old tags back (in the order they were written).</summary>
    public IReadOnlyList<MusicTagEdit> UndoEdits() => [.. Done.Select(d => new MusicTagEdit(d.Path, d.Change.Restoring(d.Before)))];

    public override IReadOnlyList<VfsPath> Places => [.. _edits.Select(e => e.Path.Parent ?? e.Path).Distinct()];

    /// <summary>Why the tags of a song at <paramref name="path"/> cannot be changed (null: they can).</summary>
    public static string? ReasonFor(ProviderRegistry registry, VfsPath path)
    {
        if (path.Scheme == VfsPath.ArchiveScheme)
        {
            return "Music tags cannot be changed inside an archive: unpack the songs first.";
        }
        return ReadOnlyPlaces.ReasonFor(registry, path);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.SetTotals(0, _edits.Count);
        foreach (var edit in _edits)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            var shown = edit.Path.ToDisplayString();
            Progress.BeginItem(shown, 0);
            var ok = await WithErrorHandlingAsync(shown, async () =>
            {
                if (ReasonFor(_registry, edit.Path) is { } reason)
                {
                    throw new NotSupportedException(reason);
                }
                var before = edit.Path.IsLocal
                    ? await Task.Run(() => MusicTagWriter.Write(edit.Path.Path, edit.Change), ct).ConfigureAwait(false)
                    : await WriteRemoteAsync(edit, ct).ConfigureAwait(false);
                lock (_done)
                {
                    _done.Add(new MusicTagDone(edit.Path, before, edit.Change));
                }
            }, ct).ConfigureAwait(false);
            if (ok)
            {
                Progress.CompleteFile();
            }
        }
    }

    /// <summary>A song of another place: into a temp file, changed, back through its provider.</summary>
    private async Task<MusicTagValues> WriteRemoteAsync(MusicTagEdit edit, CancellationToken ct)
    {
        var provider = _registry.Resolve(edit.Path);
        var temp = PrivateTemp.FilePath("NextCommander-musictags", Path.GetExtension(edit.Path.Name));
        try
        {
            await using (var source = await provider.OpenReadAsync(edit.Path, ct).ConfigureAwait(false))
            await using (var target = File.Create(temp))
            {
                await source.CopyToAsync(target, ct).ConfigureAwait(false);
            }
            var before = await Task.Run(() => MusicTagWriter.Write(temp, edit.Change), ct).ConfigureAwait(false);
            await using (var source = File.OpenRead(temp))
            await using (var target = await provider.OpenWriteAsync(edit.Path, overwrite: true, ct).ConfigureAwait(false))
            {
                await source.CopyToAsync(target, ct).ConfigureAwait(false);
            }
            return before;
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the temp folder is cleaned later
            }
        }
    }
}
