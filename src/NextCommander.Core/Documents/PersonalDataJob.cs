using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Documents;

/// <summary>
/// Takes the personal data out of local files (user's request, 20 December 2026; <see cref="PersonalData"/>): each file
/// that changes is written under a temporary name first, then the original goes to the Recycle Bin (or is deleted when
/// there is none) and the cleaned one takes its name and its time; Ctrl+Z brings the originals back. Files with nothing
/// to take out stay as they are.
/// </summary>
public sealed class PersonalDataJob : FileJob, IFileMakingJob
{
    /// <summary>The largest PDF read (it is cleaned in memory).</summary>
    public const long MaxPdfBytes = 512L * 1024 * 1024;

    private readonly IReadOnlyList<string> _sources;
    private readonly ITrashService? _trash;

    public PersonalDataJob(IReadOnlyList<string> sources, PersonalDataScope scope, ITrashService? trash)
        : base(scope == PersonalDataScope.Location ? "Remove the location" : "Remove personal data")
    {
        _sources = sources;
        Scope = scope;
        _trash = trash;
    }

    public PersonalDataScope Scope { get; }

    /// <summary>The files (the session restore keeps them).</summary>
    public IReadOnlyList<string> Sources => _sources;

    /// <summary>The photo cleaner (JPEG, PNG, WebP: the App's code); null: photos are left out.</summary>
    public Func<byte[], PersonalDataScope, byte[]?>? CleanPhoto { get; init; }

    /// <summary>The largest photo read.</summary>
    public long MaxPhotoBytes { get; init; } = 512L * 1024 * 1024;

    /// <summary>Files cleaned.</summary>
    public List<string> Cleaned { get; } = [];

    /// <summary>Files with nothing to take out.</summary>
    public List<string> Unchanged { get; } = [];

    /// <summary>Files left as they were, with why.</summary>
    public List<(string Path, string Reason)> NotCleaned { get; } = [];

    /// <summary>Originals that went to the Recycle Bin.</summary>
    public List<string> Trashed { get; } = [];

    /// <summary>Originals deleted for good (no Recycle Bin).</summary>
    public List<string> Deleted { get; } = [];

    public DateTime? TrashedSince { get; private set; }

    IReadOnlyList<string> IFileMakingJob.Made => Cleaned;

    IReadOnlyList<string> IFileMakingJob.TrashedOriginals => Trashed;

    IReadOnlyList<string> IFileMakingJob.DeletedOriginals => Deleted;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.SetTotals(_sources.Sum(s => File.Exists(s) ? new FileInfo(s).Length : 0), _sources.Count);
        foreach (var source in _sources)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            var size = File.Exists(source) ? new FileInfo(source).Length : 0;
            Progress.BeginItem(Path.GetFileName(source), size);
            await WithErrorHandlingAsync(source, () => Task.Run(() => Clean(source), ct), ct).ConfigureAwait(false);
            Progress.AddBytes(size);
            Progress.CompleteFile();
        }
    }

    private void Clean(string source)
    {
        var kind = PersonalData.KindOf(Path.GetExtension(source).TrimStart('.'));
        if (!PersonalData.Handles(kind, Scope))
        {
            return;
        }
        switch (kind)
        {
            case PersonalDataKind.Photo:
                CleanPhotoFile(source);
                break;
            case PersonalDataKind.Pdf:
                CleanPdfFile(source);
                break;
            default:
                CleanPackageFile(source, kind);
                break;
        }
    }

    private void CleanPhotoFile(string source)
    {
        if (CleanPhoto is null)
        {
            return;
        }
        if (new FileInfo(source).Length > MaxPhotoBytes)
        {
            Refuse(source, "The file is too large.");
            return;
        }
        if (CleanPhoto(File.ReadAllBytes(source), Scope) is not { } cleaned)
        {
            Keep(source);
            return;
        }
        Replace(source, temp => File.WriteAllBytes(temp, cleaned));
    }

    private void CleanPdfFile(string source)
    {
        if (new FileInfo(source).Length > MaxPdfBytes)
        {
            Refuse(source, "The file is too large.");
            return;
        }
        var original = File.ReadAllBytes(source);
        if (original.AsSpan().IndexOf("/Encrypt"u8) >= 0)
        {
            Refuse(source, "The PDF is protected: its data cannot be changed.");
            return;
        }
        var cleaned = PersonalData.CleanPdf(original);
        // what PDFium still reads in the result (data kept in compressed parts is out of the cleaner's reach)
        var left = PdfDocument.IsAvailable ? DataLeft(cleaned ?? original) : null;
        if (left is null)
        {
            Refuse(source, "The PDF could not be read after the cleaning; it was left as it was.");
            return;
        }
        if (left.Count > 0)
        {
            Refuse(source, "The PDF keeps its data in a compressed part; it was left as it was.");
            return;
        }
        if (cleaned is null)
        {
            Keep(source);
            return;
        }
        Replace(source, temp => File.WriteAllBytes(temp, cleaned));
    }

    /// <summary>The Info values PDFium still finds (null: the PDF does not open).</summary>
    private static List<string>? DataLeft(byte[] pdf)
    {
        try
        {
            using var document = PdfDocument.Open(pdf);
            return [.. PersonalData.PdfKeys.Where(k => document.MetaText(k) is not null)];
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void CleanPackageFile(string source, PersonalDataKind kind)
    {
        var changed = false;
        Replace(source, temp =>
        {
            using var input = File.OpenRead(source);
            using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
            changed = PersonalData.CleanPackage(input, output, kind);
        }, keepWhen: () => !changed);
    }

    private void Keep(string source)
    {
        lock (Cleaned)
        {
            Unchanged.Add(source);
        }
    }

    private void Refuse(string source, string reason)
    {
        lock (Cleaned)
        {
            NotCleaned.Add((source, reason));
        }
    }

    /// <summary>
    /// The cleaned file written under a temporary name by <paramref name="write"/>, the original away, then the new one
    /// under its name with the original's time; nothing replaced when <paramref name="keepWhen"/> says so.
    /// </summary>
    private void Replace(string source, Action<string> write, Func<bool>? keepWhen = null)
    {
        var temp = Path.Combine(Path.GetDirectoryName(source)!, "." + Path.GetFileName(source) + ".nc~" + Guid.NewGuid().ToString("N")[..6]);
        var time = File.GetLastWriteTimeUtc(source);
        try
        {
            write(temp);
            if (keepWhen?.Invoke() == true)
            {
                File.Delete(temp);
                Keep(source);
                return;
            }
            if (_trash is { IsAvailable: true })
            {
                TrashedSince ??= DateTime.Now;
                _trash.MoveToTrashAsync(source, CancellationToken.None).GetAwaiter().GetResult();
                lock (Cleaned)
                {
                    Trashed.Add(source);
                }
            }
            else
            {
                File.Delete(source);
                lock (Cleaned)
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
        File.SetLastWriteTimeUtc(source, time);
        lock (Cleaned)
        {
            Cleaned.Add(source);
        }
    }
}
