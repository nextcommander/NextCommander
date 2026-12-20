using NextCommander.Core.Imaging;
using NextCommander.Core.Operations;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// The picture tool's job (user's request, 6 December 2026): each picture read through its provider, made by
/// <see cref="PictureProcessor"/> on a worker and written into the other panel's folder, next to the original or in
/// its place. A name taken there is asked about like a copy (overwrite, skip, a new name). In place: written under a
/// temporary name first, then the original goes to the Recycle Bin (local) or is deleted (elsewhere), then the new
/// file takes its name. A name taken in the target folder is handled as the window chose (a new name, overwrite, skip).
/// What it made and sent to the Recycle Bin is kept for Ctrl+Z; each picture's start and end are told for the window.
/// </summary>
public sealed class PictureJob : FileJob
{
    private readonly ProviderRegistry _registry;
    private readonly IReadOnlyList<VfsEntry> _sources;
    private readonly PictureOptions _options;
    private readonly VfsPath? _targetDirectory;
    private readonly ITrashService? _trash;

    public PictureJob(ProviderRegistry registry, IReadOnlyList<VfsEntry> sources, PictureOptions options, VfsPath? targetDirectory, ITrashService? trash)
        : base("Picture tool")
    {
        if (options.Output == PictureOutput.OtherPanel && targetDirectory is null)
        {
            throw new ArgumentException("The other panel's folder is needed.", nameof(targetDirectory));
        }
        _registry = registry;
        _sources = sources;
        _options = options.Clone();
        _targetDirectory = targetDirectory;
        _trash = trash;
    }

    /// <summary>The pictures written as new files (Ctrl+Z removes them).</summary>
    public List<VfsPath> Created { get; } = [];

    /// <summary>The pictures, the options and the folder (the session restore keeps them).</summary>
    public IReadOnlyList<VfsEntry> Sources => _sources;

    /// <summary>The folders it reads and writes (the queue runs it beside jobs of other devices).</summary>
    public override IReadOnlyList<VfsPath> Places => [.. _sources.Select(s => s.Path.Parent ?? s.Path).Concat(_targetDirectory is { } t ? [t] : []).Distinct()];

    public PictureOptions Options => _options;

    public VfsPath? TargetDirectory => _targetDirectory;

    /// <summary>Files the tool wrote over (they cannot come back).</summary>
    public List<VfsPath> Overwritten { get; } = [];

    /// <summary>Originals replaced in place that went to the Recycle Bin (Ctrl+Z brings them back).</summary>
    public List<VfsPath> Trashed { get; } = [];

    /// <summary>Originals replaced in place that were deleted for good (not local, or no Recycle Bin).</summary>
    public List<VfsPath> Deleted { get; } = [];

    /// <summary>The bytes of the pictures written.</summary>
    public long WrittenBytes { get; private set; }

    /// <summary>A picture is being made (on the job's thread).</summary>
    public event EventHandler<VfsEntry>? ItemStarted;

    /// <summary>A picture is done: true when it was written (on the job's thread).</summary>
    public event EventHandler<(VfsEntry Entry, bool Written)>? ItemFinished;

    /// <summary>When the originals started going to the Recycle Bin (their entries there are not older).</summary>
    public DateTime? TrashedSince { get; private set; }

    public override (string Source, string Target)? Route =>
        (_sources.Count > 0 && _sources[0].Path.Parent is { } parent ? parent.ToDisplayString() : string.Empty,
         _options.Output == PictureOutput.OtherPanel ? _targetDirectory!.ToDisplayString() : _options.Output == PictureOutput.Replace ? "In place" : "Same folder");

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.SetTotals(_sources.Sum(s => Math.Max(0, s.Size)), _sources.Count);
        foreach (var source in _sources)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            if (StopAfterCurrentFile)
            {
                break;
            }
            Progress.BeginItem(source.Name, source.Size);
            ItemStarted?.Invoke(this, source);
            var written = false;
            await WithErrorHandlingAsync(source.Path.ToDisplayString(), async () => written = await MakeAsync(source, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            ItemFinished?.Invoke(this, (source, written));
            Progress.AddBytes(Math.Max(0, source.Size));
            Progress.CompleteFile();
        }
    }

    /// <summary>Makes one picture; false when it was skipped (its name taken).</summary>
    private async Task<bool> MakeAsync(VfsEntry source, CancellationToken ct)
    {
        var provider = _registry.Resolve(source.Path);
        byte[] data;
        await using (var input = await provider.OpenReadAsync(source.Path, ct).ConfigureAwait(false))
        {
            data = await LimitedRead.ReadAllAsync(input, PictureProcessor.MaxFileBytes, source.Name, ct).ConfigureAwait(false);
        }
        PictureResult result;
        try
        {
            if (SystemPictureConverter.Handles(source.Extension))
            {
                data = await SystemPictureConverter.ToJpegAsync(data, source.Extension, ct).ConfigureAwait(false);
            }
            result = await PictureProcessor.ProcessAsync(data, source.Extension, _options, ct).ConfigureAwait(false);
        }
        catch (InvalidDataException ex)
        {
            throw new IOException(ex.Message, ex); // reported like any other error of the item
        }

        var directory = _options.Output == PictureOutput.OtherPanel ? _targetDirectory! : source.Path.Parent ?? throw new IOException("The picture has no folder.");
        var target = directory.Combine(_options.TargetName(source.Name));
        var targetProvider = _registry.Resolve(target);
        if (_options.Output == PictureOutput.Replace)
        {
            await ReplaceAsync(source, target, result.Data, ct).ConfigureAwait(false);
            WrittenBytes += result.Data.Length;
            return true;
        }
        var overwrite = false;
        if (await targetProvider.GetEntryAsync(target, ct).ConfigureAwait(false) is not null)
        {
            if (target == source.Path)
            {
                throw new IOException("The result would replace the original: choose a suffix or another folder.");
            }
            switch (_options.Conflict)
            {
                case PictureConflict.Skip:
                    AddSkipped(source.Path.ToDisplayString());
                    return false;
                case PictureConflict.Overwrite:
                    overwrite = true;
                    break;
                default:
                    target = directory.Combine(await ConflictNaming.NextFreeNameAsync(target.Name, false,
                        async name => await targetProvider.GetEntryAsync(directory.Combine(name), ct).ConfigureAwait(false) is not null).ConfigureAwait(false));
                    break;
            }
        }
        await WriteAsync(target, result.Data, overwrite, ct).ConfigureAwait(false);
        lock (Created)
        {
            (overwrite ? Overwritten : Created).Add(target);
        }
        WrittenBytes += result.Data.Length;
        return true;
    }

    /// <summary>In place: the new picture under a temporary name, the original away, then the new one under its name.</summary>
    private async Task ReplaceAsync(VfsEntry source, VfsPath target, byte[] data, CancellationToken ct)
    {
        var directory = target.Parent!;
        var provider = _registry.Resolve(target);
        if (target != source.Path && await provider.GetEntryAsync(target, ct).ConfigureAwait(false) is not null)
        {
            // another file has the new name (photo.png next to photo.jpg made into PNG): not overwritten
            throw new IOException($"{target.Name} is there already.");
        }
        var temp = directory.Combine("." + target.Name + ".nc~" + Guid.NewGuid().ToString("N")[..6]);
        await WriteAsync(temp, data, overwrite: false, ct).ConfigureAwait(false);
        try
        {
            if (_trash is { IsAvailable: true } && source.Path.IsLocal)
            {
                TrashedSince ??= DateTime.Now;
                await _trash.MoveToTrashAsync(source.Path.Path, ct).ConfigureAwait(false);
                lock (Created)
                {
                    Trashed.Add(source.Path);
                }
            }
            else
            {
                await _registry.Resolve(source.Path).DeleteAsync(source.Path, recursive: false, ct).ConfigureAwait(false);
                lock (Created)
                {
                    Deleted.Add(source.Path);
                }
            }
        }
        catch
        {
            await provider.DeleteAsync(temp, recursive: false, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        await provider.MoveAsync(temp, target, overwrite: false, ct).ConfigureAwait(false);
        lock (Created)
        {
            Created.Add(target);
        }
    }

    private async Task WriteAsync(VfsPath target, byte[] data, bool overwrite, CancellationToken ct)
    {
        await using var output = await _registry.Resolve(target).OpenWriteAsync(target, overwrite, ct).ConfigureAwait(false);
        await output.WriteAsync(data, ct).ConfigureAwait(false);
    }
}
