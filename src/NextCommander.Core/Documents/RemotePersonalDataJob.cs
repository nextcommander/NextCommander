using NextCommander.Core.Ai;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Documents;

/// <summary>
/// Remove personal data from files of other places (servers, cloud drives, phones; user's request, 20 December 2026):
/// each file is copied into a private temporary folder, cleaned there by a <see cref="PersonalDataJob"/> and written back
/// through its provider, its time kept where the place can set it. A copy of each original stays in the temporary
/// folder, so <see cref="UndoEdits"/> can write the originals back. Archives and other read-only places are refused.
/// </summary>
public sealed class RemotePersonalDataJob : FileJob
{
    private readonly ProviderRegistry _registry;
    private readonly IReadOnlyList<VfsPath> _sources;
    private readonly string _work = PrivateTemp.Folder("NextCommander-personaldata");

    public RemotePersonalDataJob(ProviderRegistry registry, IReadOnlyList<VfsPath> sources, PersonalDataScope scope)
        : base(scope == PersonalDataScope.Location ? "Remove the location" : "Remove personal data")
    {
        _registry = registry;
        _sources = sources;
        Scope = scope;
    }

    public PersonalDataScope Scope { get; }

    public IReadOnlyList<VfsPath> Sources => _sources;

    /// <summary>The cleaning settings of <see cref="PersonalDataJob"/> (tests: fakes).</summary>
    public Func<byte[], PersonalDataScope, byte[]?>? CleanPhoto { get; init; }

    public string? ExifTool { get; init; }

    public string? Qpdf { get; init; }

    public ProgramRunner Run { get; init; } = CleanupPrograms.RunAsync;

    /// <summary>Files cleaned and written back, with the local copy of each original.</summary>
    public List<(VfsPath Path, string Original)> Cleaned { get; } = [];

    /// <summary>Files with nothing to take out.</summary>
    public List<VfsPath> Unchanged { get; } = [];

    /// <summary>Files left as they were, with why.</summary>
    public List<(VfsPath Path, string Reason)> NotCleaned { get; } = [];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.SetTotals(0, _sources.Count);
        var index = 0;
        foreach (var path in _sources)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            Progress.BeginItem(path.Name, 0);
            var folder = Path.Combine(_work, (index++).ToString(System.Globalization.CultureInfo.InvariantCulture));
            await WithErrorHandlingAsync(path.ToDisplayString(), () => CleanAsync(path, folder, ct), ct).ConfigureAwait(false);
            Progress.CompleteFile();
        }
    }

    private async Task CleanAsync(VfsPath path, string folder, CancellationToken ct)
    {
        if (ReadOnlyPlaces.ReasonFor(_registry, path) is { } reason)
        {
            NotCleaned.Add((path, reason));
            return;
        }
        var provider = _registry.Resolve(path);
        var entry = await provider.GetEntryAsync(path, ct).ConfigureAwait(false);
        var limit = PersonalData.KindOf(Path.GetExtension(path.Name)) == PersonalDataKind.Pdf ? PersonalDataJob.MaxPdfBytes : 512L * 1024 * 1024;
        if (entry is { Size: var size } && size > limit)
        {
            NotCleaned.Add((path, "The file is too large."));
            return;
        }
        Directory.CreateDirectory(Path.Combine(folder, "original"));
        Directory.CreateDirectory(Path.Combine(folder, "work"));
        var original = Path.Combine(folder, "original", path.Name);
        var work = Path.Combine(folder, "work", path.Name);
        await using (var source = await provider.OpenReadAsync(path, ct).ConfigureAwait(false))
        await using (var target = new FileStream(original, FileMode.CreateNew, FileAccess.Write))
        {
            await source.CopyToAsync(target, ct).ConfigureAwait(false);
        }
        File.Copy(original, work);
        var local = new PersonalDataJob([work], Scope, trash: null) { CleanPhoto = CleanPhoto, ExifTool = ExifTool, Qpdf = Qpdf, Run = Run };
        await Task.Run(() => local.CleanOne(work), ct).ConfigureAwait(false);
        if (local.NotCleaned.Count > 0)
        {
            NotCleaned.Add((path, local.NotCleaned[0].Reason));
            return;
        }
        if (local.Cleaned.Count == 0)
        {
            Unchanged.Add(path);
            return;
        }
        await WriteBackAsync(provider, path, work, entry?.LastWriteTime, ct).ConfigureAwait(false);
        Cleaned.Add((path, original));
    }

    private static async Task WriteBackAsync(IFileSystemProvider provider, VfsPath path, string file, DateTime? time, CancellationToken ct)
    {
        await using (var source = File.OpenRead(file))
        await using (var target = await provider.OpenWriteAsync(path, overwrite: true, ct).ConfigureAwait(false))
        {
            await source.CopyToAsync(target, ct).ConfigureAwait(false);
        }
        if (time is { } kept && provider.Capabilities.HasFlag(ProviderCapabilities.SetTimes))
        {
            try
            {
                await provider.SetTimesAsync(path, null, kept, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException)
            {
                // the place keeps the time of the writing
            }
        }
    }

    /// <summary>A job writing the originals back (Ctrl+Z).</summary>
    public FileJob UndoEdits() => new WriteBackJob(_registry, [.. Cleaned]);

    /// <summary>Writes local copies back over files of other places.</summary>
    private sealed class WriteBackJob(ProviderRegistry registry, List<(VfsPath Path, string Original)> files) : FileJob("Undo: remove personal data")
    {
        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            Progress.SetTotals(0, files.Count);
            foreach (var (path, original) in files)
            {
                await CheckpointAsync(ct).ConfigureAwait(false);
                Progress.BeginItem(path.Name, 0);
                await WithErrorHandlingAsync(path.ToDisplayString(),
                    () => WriteBackAsync(registry.Resolve(path), path, original, File.GetLastWriteTimeUtc(original), ct), ct).ConfigureAwait(false);
                Progress.CompleteFile();
            }
        }
    }
}
