using NextCommander.Core.Operations;

namespace NextCommander.Platform.Encryption;

/// <summary>
/// Encrypts or decrypts local files one by one (<see cref="FileEncryption"/>) into new files beside them ("name.pdf" ↔
/// "name.pdf.age"); the originals stay. A taken name gets " (2)" ... What it made is kept for Ctrl+Z.
/// </summary>
public sealed class CryptoJob : FileJob, IFileMakingJob
{
    private readonly IReadOnlyList<string> _sources;

    private CryptoJob(string title, IReadOnlyList<string> sources) : base(title) => _sources = sources;

    public static CryptoJob Encrypt(IReadOnlyList<string> sources, EncryptionMethod method, IReadOnlyList<string> recipients, string? password) =>
        new($"Encrypt {sources.Count} files", sources) { Encrypting = true, Method = method, Recipients = recipients, Password = password };

    public static CryptoJob Decrypt(IReadOnlyList<string> sources, string? identity, Func<string, CancellationToken, Task<string?>> askPassword) =>
        new($"Decrypt {sources.Count} files", sources) { Identity = identity, AskPassword = askPassword };

    public bool Encrypting { get; private init; }

    /// <summary>The files (the session restore keeps them).</summary>
    public IReadOnlyList<string> Sources => _sources;

    /// <summary>The folders it reads and writes (the queue runs it beside jobs of other devices).</summary>
    public override IReadOnlyList<NextCommander.Core.Vfs.VfsPath> Places =>
        [.. _sources.Select(s => NextCommander.Core.Vfs.VfsPath.Local(System.IO.Path.GetDirectoryName(s) is { Length: > 0 } d ? d : s)).Distinct()];

    /// <summary>Encrypted with a password (asked again by the session restore; never kept).</summary>
    public bool UsesPassword => Password is not null;

    public EncryptionMethod Method { get; private init; }

    public IReadOnlyList<string> Recipients { get; private init; } = [];

    private string? Password { get; init; }

    private string? Identity { get; init; }

    /// <summary>Asks for a GnuPG file's password (its name given); null: the file is left out.</summary>
    private Func<string, CancellationToken, Task<string?>>? AskPassword { get; init; }

    /// <summary>The password given last while decrypting: tried first on the next file.</summary>
    private string? _lastPassword;

    public List<string> Created { get; } = [];

    IReadOnlyList<string> IFileMakingJob.Made => Created;

    IReadOnlyList<string> IFileMakingJob.TrashedOriginals => [];

    IReadOnlyList<string> IFileMakingJob.DeletedOriginals => [];

    DateTime? IFileMakingJob.TrashedSince => null;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.SetTotals(_sources.Sum(s => File.Exists(s) ? new FileInfo(s).Length : 0), _sources.Count);
        foreach (var source in _sources)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            var size = File.Exists(source) ? new FileInfo(source).Length : 0;
            Progress.BeginItem(Path.GetFileName(source), size);
            await WithErrorHandlingAsync(source, () => Encrypting ? EncryptOneAsync(source, ct) : DecryptOneAsync(source, ct), ct).ConfigureAwait(false);
            Progress.AddBytes(size);
            Progress.CompleteFile();
        }
    }

    private async Task EncryptOneAsync(string source, CancellationToken ct)
    {
        var target = Core.Documents.PdfJob.FreeName(source + FileEncryption.ExtensionOf(Method));
        await FileEncryption.EncryptAsync(source, target, Method, Recipients, Password, ct).ConfigureAwait(false);
        Created.Add(target);
    }

    private async Task DecryptOneAsync(string source, CancellationToken ct)
    {
        var target = Core.Documents.PdfJob.FreeName(FileEncryption.DecryptedName(source));
        string? password = null;
        if (await FileEncryption.NeedsPasswordAsync(source, ct).ConfigureAwait(false))
        {
            if (_lastPassword is not null)
            {
                try
                {
                    await FileEncryption.DecryptAsync(source, target, Identity, _lastPassword, ct).ConfigureAwait(false);
                    Created.Add(target);
                    return;
                }
                catch (IOException)
                {
                    // another password: asked below
                }
            }
            password = AskPassword is null ? null : await AskPassword(Path.GetFileName(source), ct).ConfigureAwait(false);
            if (password is null)
            {
                AddSkipped(source);
                return;
            }
            _lastPassword = password;
        }
        await FileEncryption.DecryptAsync(source, target, Identity, password, ct).ConfigureAwait(false);
        Created.Add(target);
    }
}
