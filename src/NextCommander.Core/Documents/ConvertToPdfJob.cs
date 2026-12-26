using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Documents;

/// <summary>
/// Convert to PDF (user's request, 20 December 2026): the documents turned into PDFs by LibreOffice, several in one
/// soffice call (<see cref="PdfConversion.Batches"/>) with a profile of the job's own and a time limit per document.
/// Documents of other places are copied to a temp folder first, PDFs for other places written through their provider.
/// A document that gave no PDF in a call of several is tried again alone (Retry tries it alone too). A local PDF
/// written over goes to the Recycle Bin first; the PDFs made are kept for Ctrl+Z.
/// </summary>
public sealed class ConvertToPdfJob : FileJob, IFileMakingJob
{
    /// <summary>One soffice profile at a time: a second call on the same profile is handed to the first one.</summary>
    private static readonly SemaphoreSlim s_profile = new(1, 1);

    private readonly IReadOnlyList<VfsEntry> _sources;
    private readonly VfsPath? _folder;
    private readonly PdfExisting _existing;
    private readonly Func<VfsPath, IFileSystemProvider> _resolve;
    private readonly string _program;
    private readonly ITrashService? _trash;
    private readonly List<VfsPath> _made = [];
    private readonly List<(VfsPath Path, string Copy)> _kept = [];

    /// <inheritdoc/>
    public IReadOnlyList<(VfsPath Path, string Copy)> KeptOriginals
    {
        get
        {
            lock (_made)
            {
                return [.. _kept];
            }
        }
    }

    /// <param name="sources">The documents (files of any place).</param>
    /// <param name="folder">The folder of the PDFs; null: beside each document.</param>
    public ConvertToPdfJob(IReadOnlyList<VfsEntry> sources, VfsPath? folder, PdfExisting existing, Func<VfsPath, IFileSystemProvider> resolve,
        string program, ITrashService? trash)
        : base(sources.Count == 1 ? $"Convert {sources[0].Name} to PDF" : $"Convert {sources.Count} files to PDF")
    {
        _sources = sources;
        _folder = folder;
        _existing = existing;
        _resolve = resolve;
        _program = program;
        _trash = trash;
    }

    /// <summary>Runs soffice (tests: a fake one).</summary>
    public IOfficeRunner Runner { get; init; } = PdfConversion.ProcessRunner;

    /// <summary>The time each document may take.</summary>
    public TimeSpan TimeoutPerFile { get; init; } = PdfConversion.TimeoutPerFile;

    /// <summary>The most documents of one call.</summary>
    public int BatchSize { get; init; } = PdfConversion.BatchSize;

    /// <summary>The LibreOffice profile (tests: a folder of their own).</summary>
    public string ProfileFolder { get; init; } = PdfConversion.ProfileFolder;

    /// <summary>The PDFs made, of any place.</summary>
    public IReadOnlyList<VfsPath> MadePaths
    {
        get
        {
            lock (_made)
            {
                return [.. _made];
            }
        }
    }

    /// <summary>Local PDFs written over that went to the Recycle Bin.</summary>
    public List<string> Trashed { get; } = [];

    /// <summary>The documents, the folder, the choice for taken names and the program (the session restore keeps them).</summary>
    public IReadOnlyList<VfsEntry> Sources => _sources;

    /// <summary>The folders it reads and writes (the queue runs it beside jobs of other devices).</summary>
    public override IReadOnlyList<VfsPath> Places => [.. _sources.Select(s => s.Path.Parent ?? s.Path).Concat(_folder is { } f ? [f] : []).Distinct()];

    public VfsPath? Folder => _folder;

    public PdfExisting Existing => _existing;

    public string Program => _program;

    /// <summary>PDFs written over for good (no Recycle Bin, or another place).</summary>
    public List<string> Overwritten { get; } = [];

    public DateTime? TrashedSince { get; private set; }

    IReadOnlyList<string> IFileMakingJob.Made => [.. MadePaths.Where(p => p.IsLocal).Select(p => p.Path)];

    IReadOnlyList<string> IFileMakingJob.TrashedOriginals => Trashed;

    IReadOnlyList<string> IFileMakingJob.DeletedOriginals => Overwritten;

    /// <summary>One document of the job: its PDF's place, and the file soffice reads.</summary>
    private sealed class Item(VfsEntry source, VfsPath target)
    {
        public VfsEntry Source { get; } = source;

        public VfsPath Target { get; } = target;

        public string Input { get; set; } = string.Empty;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.SetTotals(_sources.Sum(s => s.Size), _sources.Count);
        var items = await PlanAsync(ct).ConfigureAwait(false);
        if (items.Count == 0)
        {
            return;
        }
        var work = Config.PrivateTemp.Folder("topdf");
        await s_profile.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var number = 0;
            foreach (var batch in PdfConversion.Batches(items, i => i.Source.Name, BatchSize))
            {
                await CheckpointAsync(ct).ConfigureAwait(false);
                var folder = Path.Combine(work, (++number).ToString(System.Globalization.CultureInfo.InvariantCulture));
                var inputs = Path.Combine(folder, "in");
                var outputs = Path.Combine(folder, "out");
                Directory.CreateDirectory(outputs);
                var ready = new List<Item>();
                foreach (var item in batch)
                {
                    if (await PrepareAsync(item, inputs, ct).ConfigureAwait(false))
                    {
                        ready.Add(item);
                    }
                }
                if (ready.Count == 0)
                {
                    continue;
                }
                Progress.BeginItem(ready[0].Source.Name, ready[0].Source.Size);
                var run = await ConvertAsync(ready.Select(i => i.Input), ready.Count, outputs, ct).ConfigureAwait(false);
                foreach (var item in ready)
                {
                    await CheckpointAsync(ct).ConfigureAwait(false);
                    Progress.BeginItem(item.Source.Name, item.Source.Size);
                    var pdf = Path.Combine(outputs, PdfConversion.OutputName(item.Input));
                    var alone = ready.Count == 1 ? run : null;
                    var attempt = 0;
                    await WithErrorHandlingAsync(item.Source.Path.ToDisplayString(), async () =>
                    {
                        if (!File.Exists(pdf) && (attempt > 0 || alone is null))
                        {
                            alone = await ConvertAsync([item.Input], 1, outputs, ct).ConfigureAwait(false);
                        }
                        attempt++;
                        if (!File.Exists(pdf))
                        {
                            throw new IOException(PdfConversion.FailureText(alone ?? run));
                        }
                        await DeliverAsync(pdf, item.Target, ct).ConfigureAwait(false);
                    }, ct).ConfigureAwait(false);
                    Progress.AddBytes(item.Source.Size);
                    Progress.CompleteFile();
                }
            }
        }
        finally
        {
            s_profile.Release();
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The PDF of each document, by the choice for taken names (skipped ones counted as done).</summary>
    private async Task<List<Item>> PlanAsync(CancellationToken ct)
    {
        var items = new List<Item>();
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in _sources)
        {
            ct.ThrowIfCancellationRequested();
            var folder = _folder ?? source.Path.Parent ?? throw new IOException($"{source.Name} has no folder.");
            var provider = _resolve(folder);
            var name = PdfConversion.OutputName(source.Name);
            var key = folder.Combine(name).ToString();
            var exists = planned.Contains(key) || await provider.GetEntryAsync(folder.Combine(name), ct).ConfigureAwait(false) is not null;
            if (exists && (_existing == PdfExisting.NewName || planned.Contains(key)))
            {
                name = await FreeNameAsync(provider, folder, name, planned, ct).ConfigureAwait(false);
            }
            else if (exists && _existing == PdfExisting.Skip)
            {
                AddSkipped(source.Path.ToDisplayString());
                Progress.AddBytes(source.Size);
                Progress.CompleteFile();
                continue;
            }
            var target = folder.Combine(name);
            planned.Add(target.ToString());
            items.Add(new Item(source, target));
        }
        return items;
    }

    private static async Task<string> FreeNameAsync(IFileSystemProvider provider, VfsPath folder, string name, HashSet<string> planned, CancellationToken ct)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var i = 2; ; i++)
        {
            var candidate = folder.Combine($"{stem} ({i}){extension}");
            if (!planned.Contains(candidate.ToString()) && await provider.GetEntryAsync(candidate, ct).ConfigureAwait(false) is null)
            {
                return candidate.Name;
            }
        }
    }

    /// <summary>The file soffice reads: a local document itself, else a copy in <paramref name="inputs"/>.</summary>
    private async Task<bool> PrepareAsync(Item item, string inputs, CancellationToken ct)
    {
        if (item.Source.Path is { IsLocal: true, Container: null } local)
        {
            item.Input = local.Path;
            return true;
        }
        return await WithErrorHandlingAsync(item.Source.Path.ToDisplayString(), async () =>
        {
            var folder = Path.Combine(inputs, Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var copy = Path.Combine(folder, item.Source.Name);
            var source = await _resolve(item.Source.Path).OpenReadAsync(item.Source.Path, ct).ConfigureAwait(false);
            await using (source.ConfigureAwait(false))
            {
                var target = new FileStream(copy, FileMode.CreateNew, FileAccess.Write);
                await using (target.ConfigureAwait(false))
                {
                    await source.CopyToAsync(target, ct).ConfigureAwait(false);
                }
            }
            item.Input = copy;
        }, ct).ConfigureAwait(false);
    }

    private async Task<OfficeRun> ConvertAsync(IEnumerable<string> inputs, int count, string outputs, CancellationToken ct)
    {
        Directory.CreateDirectory(ProfileFolder);
        return await Runner.RunAsync(_program, PdfConversion.Arguments(ProfileFolder, outputs, inputs), TimeoutPerFile * count, ct).ConfigureAwait(false);
    }

    /// <summary>The PDF made to its place: moved on this computer (a PDF there first to the Recycle Bin), else written through the provider.</summary>
    private async Task DeliverAsync(string pdf, VfsPath target, CancellationToken ct)
    {
        if (target is { IsLocal: true, Container: null })
        {
            if (File.Exists(target.Path))
            {
                if (_trash is { IsAvailable: true })
                {
                    TrashedSince ??= DateTime.Now;
                    await _trash.MoveToTrashAsync(target.Path, ct).ConfigureAwait(false);
                    lock (_made)
                    {
                        Trashed.Add(target.Path);
                    }
                }
                else
                {
                    File.Delete(target.Path);
                    lock (_made)
                    {
                        Overwritten.Add(target.Path);
                    }
                }
            }
            File.Move(pdf, target.Path);
        }
        else
        {
            var provider = _resolve(target);
            var existed = await provider.GetEntryAsync(target, ct).ConfigureAwait(false) is not null;
            if (existed)
            {
                // a server has no Recycle Bin: the PDF there is kept on this computer, so Ctrl+Z can write it back
                var folder = Path.Combine(Config.PrivateTemp.Folder("NextCommander-topdf-kept"), Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                var copy = Path.Combine(folder, "original.pdf");
                var old = await provider.OpenReadAsync(target, ct).ConfigureAwait(false);
                await using (old.ConfigureAwait(false))
                {
                    var output = File.Create(copy);
                    await using (output.ConfigureAwait(false))
                    {
                        await old.CopyToAsync(output, ct).ConfigureAwait(false);
                    }
                }
                lock (_made)
                {
                    _kept.Add((target, copy));
                }
            }
            var source = new FileStream(pdf, FileMode.Open, FileAccess.Read);
            await using (source.ConfigureAwait(false))
            {
                var stream = await provider.OpenWriteAsync(target, overwrite: true, ct).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    await source.CopyToAsync(stream, ct).ConfigureAwait(false);
                }
            }
            if (existed)
            {
                lock (_made)
                {
                    Overwritten.Add(target.ToDisplayString());
                }
            }
        }
        lock (_made)
        {
            _made.Add(target);
        }
    }
}
