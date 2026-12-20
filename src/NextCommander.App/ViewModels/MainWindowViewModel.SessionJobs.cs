using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.App.Services.Pictures;
using NextCommander.Core.Config;
using NextCommander.Core.Documents;
using NextCommander.Core.Imaging;
using NextCommander.Core.Operations;
using NextCommander.Core.Rename;
using NextCommander.Core.Tools;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Platform.Encryption;
using NextCommander.Vfs.Archive;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The session restore of every job kind, not only copies and moves (user's request, 20 December 2026): each kind's
/// inputs are written into the session file by <see cref="DescribeJob"/> and the job is made again from them by
/// <see cref="RebuildJobAsync"/> (items that are gone left out; passwords never kept, asked again). Music tags, tool
/// installs and backups (run again through their job's definition) are kept since 20 December 2026; Synchronize runs
/// outside the queue, from its own window.
/// </summary>
public partial class MainWindowViewModel
{
    private static readonly JsonSerializerOptions s_sessionJson = new() { Converters = { new JsonStringEnumConverter() } };

    private sealed record ItemsData(List<string> Items);

    private sealed record DeleteData(List<string> Items, bool Trash);

    private sealed record SecureDeleteData(List<string> Items, int Passes);

    private sealed record PackData(List<string> Items, string Target, PackOptions Options, bool HadPassword);

    private sealed record PermissionsData(List<string> Items, PermissionChange Change);

    private sealed record AttributesData(List<string> Items, AttributeChange Change);

    private sealed record DownloadData(List<string> Urls, string Target);

    private sealed record RenameData(List<string> From, List<string> To);

    private sealed record ChecksumsData(List<string> Items, ChecksumKind Hash, string? SingleFile, bool Bsd);

    private sealed record EncodeData(List<string> Items, string Target, TransferEncoding? Encoding);

    private sealed record SplitData(string File, long PartSize, string Target);

    private sealed record CombineData(string FirstPart, string Target);

    private sealed record PdfData(PdfOperation Operation, List<string> Files, string Pages, int QuarterTurns, string? Output, List<string> Protected);

    private sealed record PersonalDataData(PersonalDataScope Scope, List<string> Files);

    private sealed record ToPdfData(List<string> Items, string? Folder, PdfExisting Existing, string Program);

    private sealed record CryptoData(bool Encrypting, List<string> Files, EncryptionMethod Method, List<string> Recipients, bool UsesPassword);

    private sealed record PictureData(List<string> Items, PictureOptions Options, string? Target, string? Description = null, int DateShift = 0);

    private sealed record MusicTagEditData(string Path, Dictionary<NextCommander.Columns.MusicTagField, string> Fields, List<NextCommander.Columns.MusicPicture>? Pictures);

    private sealed record MusicTagsData(List<MusicTagEditData> Edits);

    private sealed record NameData(string Name);

    private static List<string> Texts(IEnumerable<VfsEntry> entries) => [.. entries.Select(e => e.Path.ToString())];

    private static SessionJob Kept<T>(string kind, FileJob job, T data) =>
        new() { Kind = kind, Title = job.Title, Priority = job.Priority, Data = JsonSerializer.SerializeToElement(data, s_sessionJson) };

    /// <summary>A job's inputs for the session file; null for the kinds not kept (and copies / moves, written as before).</summary>
    internal static SessionJob? DescribeJob(FileJob job) => job switch
    {
        PackJob p when p.Options.Plugin is null =>
            Kept("pack", job, new PackData(Texts(p.Sources), p.Target.ToString(), p.Options with { Password = null }, p.Options.Password is not null)),
        DeleteJob d => Kept("delete", job, new DeleteData(Texts(d.Sources), d.UsesTrash)),
        SecureDeleteJob s => Kept("securedelete", job, new SecureDeleteData(Texts(s.Sources), s.Passes)),
        PermissionsJob p => Kept("permissions", job, new PermissionsData(Texts(p.Entries), p.Change)),
        ChangeAttributesJob a => Kept("attributes", job, new AttributesData(Texts(a.Entries), a.Change)),
        HttpDownloadJob h => Kept("download", job, new DownloadData([.. h.Urls.Select(u => u.ToString())], h.TargetDirectory.ToString())),
        MultiRenameJob r => Kept("rename", job, RenameLeft(r)),
        CreateChecksumsJob c => Kept("checksums", job, new ChecksumsData(Texts(c.Sources), c.HashKind, c.SingleFile?.ToString(), c.Bsd)),
        VerifyChecksumsJob v => Kept("verify", job, new ItemsData(Texts(v.ChecksumFiles))),
        EncodeJob e => Kept("encode", job, new EncodeData(Texts(e.Files), e.TargetDirectory.ToString(), e.EncodingChoice)),
        SplitJob s => Kept("split", job, new SplitData(s.File.Path.ToString(), s.PartSize, s.TargetDirectory.ToString())),
        CombineJob c => Kept("combine", job, new CombineData(c.FirstPart.Path.ToString(), c.TargetDirectory.ToString())),
        TestArchivesJob t => Kept("testarchives", job, new ItemsData([.. t.Roots.Select(r => r.ToString())])),
        PdfJob p => Kept("pdf", job, new PdfData(p.Operation, [.. p.Sources], p.Pages, p.QuarterTurns, p.Output, [.. p.Passwords.Keys])),
        ConvertToPdfJob c => Kept("topdf", job, new ToPdfData(Texts(c.Sources), c.Folder?.ToString(), c.Existing, c.Program)),
        CryptoJob c => Kept("crypto", job, new CryptoData(c.Encrypting, [.. c.Sources], c.Method, [.. c.Recipients], c.UsesPassword)),
        PersonalDataJob d => Kept("personaldata", job, new PersonalDataData(d.Scope, [.. d.Sources])),
        PictureJob p => Kept("picture", job, new PictureData(Texts(p.Sources), p.Options, p.TargetDirectory?.ToString(), p.Options.Description, p.Options.DateShiftMinutes)),
        NextCommander.Columns.MusicTagJob m => Kept("musictags", job, new MusicTagsData([.. m.Edits.Select(e =>
            new MusicTagEditData(e.Path.ToString(), new(e.Change.Fields), e.Change.Pictures is null ? null : [.. e.Change.Pictures]))])),
        InstallToolJob t => Kept("installtool", job, new NameData(t.Tool.Id)),
        NextCommander.Core.Backup.BackupJob b => Kept("backup", job, new NameData(b.DefinitionName)),
        _ => null,
    };

    /// <summary>The renames not done yet.</summary>
    private static RenameData RenameLeft(MultiRenameJob job)
    {
        var done = job.Done.ToHashSet();
        var left = job.Moves.Where(m => !done.Contains(m)).ToList();
        return new RenameData([.. left.Select(m => m.From.ToString())], [.. left.Select(m => m.To.ToString())]);
    }

    /// <summary>Whether a kept job deletes for good (asked once before such jobs are queued again).</summary>
    internal static bool DeletesForGood(SessionJob saved) =>
        saved.Kind == "securedelete" || (saved.Kind == "delete" && saved.Data is { } data && !data.Deserialize<DeleteData>(s_sessionJson)!.Trash);

    /// <summary>The items of the texts that are still there.</summary>
    private async Task<List<VfsEntry>> EntriesOfAsync(IEnumerable<string> texts)
    {
        var entries = new List<VfsEntry>();
        foreach (var text in texts)
        {
            if (!VfsPath.TryParse(text, out var path) || path is null)
            {
                continue;
            }
            try
            {
                if (await _registry.Resolve(path).GetEntryAsync(path, CancellationToken.None) is { } entry)
                {
                    entries.Add(entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                // gone or out of reach
            }
        }
        return entries;
    }

    private static VfsPath? PathOf(string? text) => text is not null && VfsPath.TryParse(text, out var path) ? path : null;

    /// <summary>
    /// A kept job made again (null: nothing of it is left, or a password it needs was not given); the items it works
    /// on are looked up again.
    /// </summary>
    internal async Task<(FileJob Job, IReadOnlyList<VfsEntry> Sources)?> RebuildJobAsync(SessionJob saved)
    {
        if (saved.Data is not { } data)
        {
            return null;
        }
        T Read<T>() => data.Deserialize<T>(s_sessionJson)!;
        FileJob? job = null;
        IReadOnlyList<VfsEntry> sources = [];
        switch (saved.Kind)
        {
            case "pack":
            {
                var pack = Read<PackData>();
                sources = await EntriesOfAsync(pack.Items);
                if (sources.Count == 0 || PathOf(pack.Target) is not { } target)
                {
                    return null;
                }
                var options = pack.Options;
                if (pack.HadPassword)
                {
                    var password = await _dialogs.PromptPasswordAsync("Restore the session", Format("The password of {0}:", target.Name));
                    if (string.IsNullOrEmpty(password))
                    {
                        return null;
                    }
                    options = options with { Password = password };
                }
                job = new PackJob(_registry, sources, target, options);
                break;
            }
            case "delete":
            {
                var delete = Read<DeleteData>();
                sources = await EntriesOfAsync(delete.Items);
                // to the trash only: without one it is left out rather than deleted for good
                job = sources.Count == 0 || (delete.Trash && TrashService is null) ? null : new DeleteJob(_registry, sources, delete.Trash ? TrashService : null);
                break;
            }
            case "securedelete":
            {
                var secure = Read<SecureDeleteData>();
                sources = await EntriesOfAsync(secure.Items);
                job = sources.Count == 0 ? null : new SecureDeleteJob(sources, secure.Passes);
                break;
            }
            case "permissions":
            {
                var permissions = Read<PermissionsData>();
                sources = await EntriesOfAsync(permissions.Items);
                job = sources.Count == 0 ? null : new PermissionsJob(_registry, sources, permissions.Change);
                break;
            }
            case "attributes":
            {
                var attributes = Read<AttributesData>();
                sources = await EntriesOfAsync(attributes.Items);
                job = sources.Count == 0 ? null : new ChangeAttributesJob(_registry, sources, attributes.Change);
                break;
            }
            case "download":
            {
                var download = Read<DownloadData>();
                var urls = download.Urls.Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri : null).OfType<Uri>().ToList();
                job = urls.Count == 0 || PathOf(download.Target) is not { } target ? null : new HttpDownloadJob(_registry, urls, target);
                break;
            }
            case "rename":
            {
                var rename = Read<RenameData>();
                var moves = new List<(VfsPath From, VfsPath To)>();
                for (var i = 0; i < Math.Min(rename.From.Count, rename.To.Count); i++)
                {
                    if (PathOf(rename.From[i]) is { } from && PathOf(rename.To[i]) is { } to && (await EntriesOfAsync([rename.From[i]])).Count > 0)
                    {
                        moves.Add((from, to));
                    }
                }
                job = moves.Count == 0 ? null : MultiRenameJob.Restored(_registry, moves);
                break;
            }
            case "checksums":
            {
                var checksums = Read<ChecksumsData>();
                sources = await EntriesOfAsync(checksums.Items);
                job = sources.Count == 0 ? null : new CreateChecksumsJob(_registry, sources, checksums.Hash, PathOf(checksums.SingleFile)) { Bsd = checksums.Bsd };
                break;
            }
            case "verify":
                sources = await EntriesOfAsync(Read<ItemsData>().Items);
                job = sources.Count == 0 ? null : new VerifyChecksumsJob(_registry, sources);
                break;
            case "encode":
            {
                var encode = Read<EncodeData>();
                sources = await EntriesOfAsync(encode.Items);
                job = sources.Count == 0 || PathOf(encode.Target) is not { } target ? null : new EncodeJob(_registry, sources, target, encode.Encoding);
                break;
            }
            case "split":
            {
                var split = Read<SplitData>();
                sources = await EntriesOfAsync([split.File]);
                job = sources.Count == 0 || PathOf(split.Target) is not { } target ? null : new SplitJob(_registry, sources[0], split.PartSize, target);
                break;
            }
            case "combine":
            {
                var combine = Read<CombineData>();
                sources = await EntriesOfAsync([combine.FirstPart]);
                job = sources.Count == 0 || PathOf(combine.Target) is not { } target ? null : new CombineJob(_registry, sources[0], target);
                break;
            }
            case "testarchives":
            {
                var roots = Read<ItemsData>().Items.Select(PathOf).OfType<VfsPath>().ToList();
                job = roots.Count == 0 ? null : new TestArchivesJob(_registry, roots);
                break;
            }
            case "pdf":
                (job, sources) = await RebuildPdfJobAsync(Read<PdfData>());
                break;
            case "topdf":
            {
                var toPdf = Read<ToPdfData>();
                sources = await EntriesOfAsync(toPdf.Items);
                job = sources.Count == 0 || !File.Exists(toPdf.Program) ? null
                    : new ConvertToPdfJob(sources, PathOf(toPdf.Folder), toPdf.Existing, _registry.Resolve, toPdf.Program, TrashService);
                break;
            }
            case "crypto":
                job = await RebuildCryptoJobAsync(Read<CryptoData>());
                break;
            case "personaldata":
            {
                var personal = Read<PersonalDataData>();
                var files = personal.Files.Where(File.Exists).ToList();
                job = files.Count == 0 ? null : NewPersonalDataJob(files, personal.Scope);
                break;
            }
            case "picture":
            {
                var picture = Read<PictureData>();
                sources = await EntriesOfAsync(picture.Items);
                var options = picture.Options;
                options.Description = picture.Description ?? string.Empty;
                options.DateShiftMinutes = picture.DateShift;
                job = sources.Count == 0 ? null : new PictureJob(_registry, sources, options, PathOf(picture.Target), TrashService);
                break;
            }
            case "musictags":
            {
                var edits = new List<NextCommander.Columns.MusicTagEdit>();
                foreach (var edit in Read<MusicTagsData>().Edits)
                {
                    if (PathOf(edit.Path) is not { } path || await EntriesOfAsync([edit.Path]) is not [var song])
                    {
                        continue;
                    }
                    var change = new NextCommander.Columns.MusicTagChange().WithPictures(edit.Pictures);
                    foreach (var (field, text) in edit.Fields)
                    {
                        change = change.With(field, text);
                    }
                    edits.Add(new NextCommander.Columns.MusicTagEdit(path, change));
                    sources = [.. sources, song];
                }
                job = edits.Count == 0 ? null : new NextCommander.Columns.MusicTagJob(_registry, edits);
                break;
            }
            case "installtool":
            {
                var id = Read<NameData>().Name;
                job = ExternalTools.All.FirstOrDefault(t => t.Id == id) is { } tool && ExternalTools.Find(tool) is null ? new InstallToolJob(tool) : null;
                break;
            }
        }
        if (job is null)
        {
            return null;
        }
        job.Interaction = new UiJobInteraction(_dialogs);
        job.Priority = saved.Priority;
        return (job, sources);
    }

    private async Task<(FileJob? Job, IReadOnlyList<VfsEntry> Sources)> RebuildPdfJobAsync(PdfData pdf)
    {
        var files = pdf.Files.Where(File.Exists).ToList();
        if (files.Count == 0 || (pdf.Operation == PdfOperation.Merge && files.Count < 2))
        {
            return (null, []);
        }
        var entries = await EntriesOfAsync(files.Select(f => VfsPath.Local(f).ToString()));
        var passwords = new Dictionary<string, string>(StringComparer.Ordinal);
        var protectedOnes = entries.Where(e => pdf.Protected.Contains(e.Path.Path, StringComparer.Ordinal)).ToList();
        if (protectedOnes.Count > 0)
        {
            if (await UnlockPdfsAsync("Restore the session", protectedOnes) is not { } unlocked)
            {
                return (null, []);
            }
            foreach (var (path, password) in unlocked.Passwords)
            {
                passwords[path] = password;
            }
            entries = [.. entries.Where(e => !protectedOnes.Contains(e) || unlocked.Pdfs.Contains(e))];
        }
        var job = new PdfJob(pdf.Operation, [.. entries.Select(e => e.Path.Path)], TrashService)
        {
            Pages = pdf.Pages,
            QuarterTurns = pdf.QuarterTurns,
            Output = pdf.Output is { } output ? PdfJob.FreeName(output) : null,
            Passwords = passwords,
        };
        return (job, entries);
    }

    private async Task<FileJob?> RebuildCryptoJobAsync(CryptoData crypto)
    {
        const string title = "Restore the session";
        var files = crypto.Files.Where(File.Exists).ToList();
        if (files.Count == 0)
        {
            return null;
        }
        if (crypto.Encrypting)
        {
            string? password = null;
            if (crypto.UsesPassword)
            {
                password = await _dialogs.PromptPasswordAsync(title, "The password for the encrypted files:");
                if (string.IsNullOrEmpty(password))
                {
                    return null;
                }
            }
            return CryptoJob.Encrypt(files, crypto.Method, crypto.Recipients, password);
        }
        var identity = files.Any(f => !FileEncryption.IsGpgFile(f)) ? await LoadSecretAsync(FileEncryption.IdentitySecretId) : null;
        return CryptoJob.Decrypt(files, identity,
            (name, _) => Dispatcher.UIThread.InvokeAsync(() => _dialogs.PromptPasswordAsync("Decrypt", $"The password of “{name}”:")));
    }
}
