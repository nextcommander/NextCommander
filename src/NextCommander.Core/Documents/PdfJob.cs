using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Documents;

public enum PdfOperation
{
    /// <summary>The PDFs one after the other into <see cref="PdfJob.Output"/>.</summary>
    Merge,

    /// <summary>Each part of <see cref="PdfJob.Pages"/> (every page when empty) as a file of its own beside the PDF.</summary>
    Split,

    /// <summary>The pages turned by <see cref="PdfJob.QuarterTurns"/>, in place.</summary>
    Rotate,

    /// <summary>The pages taken out, in place.</summary>
    DeletePages,
}

/// <summary>
/// The PDF tools (user's request, 19 December 2026) on local files: merge, split, rotate pages, delete pages. A file
/// changed in place is written under a temporary name first, then the original goes to the Recycle Bin (or is deleted
/// when there is none) and the new one takes its name; what was made and sent to the Recycle Bin is kept for Ctrl+Z.
/// </summary>
public sealed class PdfJob : FileJob, IFileMakingJob
{
    private readonly IReadOnlyList<string> _sources;
    private readonly ITrashService? _trash;

    public PdfJob(PdfOperation operation, IReadOnlyList<string> sources, ITrashService? trash) : base(TitleOf(operation, sources))
    {
        Operation = operation;
        _sources = sources;
        _trash = trash;
    }

    public PdfOperation Operation { get; }

    /// <summary>The PDFs (the session restore keeps them; their passwords are asked again).</summary>
    public IReadOnlyList<string> Sources => _sources;

    /// <summary>The folders it reads and writes (the queue runs it beside jobs of other devices).</summary>
    public override IReadOnlyList<NextCommander.Core.Vfs.VfsPath> Places =>
        [.. _sources.Select(s => NextCommander.Core.Vfs.VfsPath.Local(System.IO.Path.GetDirectoryName(s) is { Length: > 0 } d ? d : s)).Distinct()];

    /// <summary>The pages (<see cref="PdfPages"/>) to split, turn or delete; empty: every page (split: one file a page).</summary>
    public string Pages { get; init; } = string.Empty;

    /// <summary>Quarter turns clockwise (negative: counterclockwise) for <see cref="PdfOperation.Rotate"/>.</summary>
    public int QuarterTurns { get; init; } = 1;

    /// <summary>
    /// The passwords of protected PDFs by their path (asked before the job). A file changed in place or split keeps its
    /// protection: PDFium saves a copy with the original's security; a merged file has none.
    /// </summary>
    public IReadOnlyDictionary<string, string> Passwords { get; init; } = new Dictionary<string, string>();

    /// <summary>The merged file (<see cref="PdfOperation.Merge"/>).</summary>
    public string? Output { get; init; }

    /// <summary>Files made (merge, split, the new files in place).</summary>
    public List<string> Created { get; } = [];

    /// <summary>Originals replaced in place that went to the Recycle Bin.</summary>
    public List<string> Trashed { get; } = [];

    /// <summary>Originals replaced in place that were deleted for good.</summary>
    public List<string> Deleted { get; } = [];

    /// <summary>When the originals started going to the Recycle Bin.</summary>
    public DateTime? TrashedSince { get; private set; }

    IReadOnlyList<string> IFileMakingJob.Made => Created;

    IReadOnlyList<string> IFileMakingJob.TrashedOriginals => Trashed;

    IReadOnlyList<string> IFileMakingJob.DeletedOriginals => Deleted;

    private static string TitleOf(PdfOperation operation, IReadOnlyList<string> sources) => operation switch
    {
        PdfOperation.Merge => $"Merge {sources.Count} PDF files",
        PdfOperation.Split => "Split PDF",
        PdfOperation.Rotate => "Rotate PDF pages",
        _ => "Delete PDF pages",
    };

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.SetTotals(_sources.Sum(s => File.Exists(s) ? new FileInfo(s).Length : 0), _sources.Count);
        if (Operation == PdfOperation.Merge)
        {
            await MergeAsync(ct).ConfigureAwait(false);
            return;
        }
        foreach (var source in _sources)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            var size = new FileInfo(source).Length;
            Progress.BeginItem(Path.GetFileName(source), size);
            await WithErrorHandlingAsync(source, () => Task.Run(() => Run(source, ct), ct), ct).ConfigureAwait(false);
            Progress.AddBytes(size);
            Progress.CompleteFile();
        }
    }

    private async Task MergeAsync(CancellationToken ct)
    {
        var output = Output ?? throw new InvalidOperationException("No file to merge into.");
        await WithErrorHandlingAsync(output, () => Task.Run(() =>
        {
            using var merged = PdfDocument.CreateNew();
            foreach (var source in _sources)
            {
                ct.ThrowIfCancellationRequested();
                var size = new FileInfo(source).Length;
                Progress.BeginItem(Path.GetFileName(source), size);
                using (var document = Open(source))
                {
                    merged.ImportPages(document);
                }
                Progress.AddBytes(size);
                Progress.CompleteFile();
            }
            WriteNew(merged, output);
        }, ct), ct).ConfigureAwait(false);
    }

    private void Run(string source, CancellationToken ct)
    {
        using var document = Open(source);
        if (Operation == PdfOperation.Split)
        {
            var groups = PdfPages.ParseGroups(Pages, document.PageCount, out var error);
            if (error is not null)
            {
                throw new IOException(error);
            }
            if (Pages.Trim().Length == 0)
            {
                groups = [.. Enumerable.Range(0, document.PageCount).Select(i => (IReadOnlyList<int>)[i])];
            }
            var folder = Path.GetDirectoryName(source)!;
            var stem = Path.GetFileNameWithoutExtension(source);
            var protectedSource = Passwords.ContainsKey(source);
            foreach (var group in groups)
            {
                ct.ThrowIfCancellationRequested();
                using var part = protectedSource ? Open(source) : PdfDocument.CreateNew();
                if (protectedSource)
                {
                    // the original with the other pages taken out: PDFium saves it with the original's security, a
                    // new document would have none
                    var keep = group.ToHashSet();
                    for (var page = part.PageCount - 1; page >= 0; page--)
                    {
                        if (!keep.Contains(page))
                        {
                            part.DeletePage(page);
                        }
                    }
                }
                else
                {
                    part.ImportPages(document, group);
                }
                WriteNew(part, FreeName(Path.Combine(folder, $"{stem} - {PdfPages.Describe(group)}.pdf")));
            }
            return;
        }
        var pages = PdfPages.Parse(Pages, document.PageCount, out var problem);
        if (problem is not null)
        {
            throw new IOException(problem);
        }
        if (Operation == PdfOperation.Rotate)
        {
            foreach (var page in pages)
            {
                document.Rotate(page, QuarterTurns);
            }
        }
        else
        {
            if (pages.Count >= document.PageCount)
            {
                throw new IOException("A PDF cannot be left without pages.");
            }
            foreach (var page in pages.OrderDescending())
            {
                document.DeletePage(page);
            }
        }
        Replace(document, source);
    }

    private PdfDocument Open(string path)
    {
        try
        {
            return PdfDocument.Open(File.ReadAllBytes(path), Passwords.TryGetValue(path, out var password) ? password : null);
        }
        catch (PdfPasswordException)
        {
            throw new IOException($"{Path.GetFileName(path)} is protected by a password.");
        }
    }

    /// <summary>Saves into a new file (no file is written over).</summary>
    private void WriteNew(PdfDocument document, string path)
    {
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        {
            document.Save(stream);
        }
        lock (Created)
        {
            Created.Add(path);
        }
    }

    /// <summary>In place: the new file under a temporary name, the original away, then the new one under its name.</summary>
    private void Replace(PdfDocument document, string source)
    {
        var temp = Path.Combine(Path.GetDirectoryName(source)!, "." + Path.GetFileName(source) + ".nc~" + Guid.NewGuid().ToString("N")[..6]);
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
        {
            document.Save(stream);
        }
        try
        {
            if (_trash is { IsAvailable: true })
            {
                TrashedSince ??= DateTime.Now;
                _trash.MoveToTrashAsync(source, CancellationToken.None).GetAwaiter().GetResult();
                lock (Created)
                {
                    Trashed.Add(source);
                }
            }
            else
            {
                File.Delete(source);
                lock (Created)
                {
                    Deleted.Add(source);
                }
            }
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
        File.Move(temp, source);
        lock (Created)
        {
            Created.Add(source);
        }
    }

    /// <summary>The path, or "name (2).pdf" ... when it is taken.</summary>
    public static string FreeName(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return path;
        }
        var folder = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(folder, $"{stem} ({i}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }
    }
}
