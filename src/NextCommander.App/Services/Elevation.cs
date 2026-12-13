using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Vfs.Local;

namespace NextCommander.App.Services;

/// <summary>What the elevated helper does: one file operation on local paths.</summary>
public enum ElevatedOperation
{
    Copy,
    Move,
    Delete,
    Trash,
    CreateFolder,
    Rename,

    /// <summary>The disk cleanup's system rules: <see cref="ElevatedRequest.Sources"/> are rule ids, <see cref="ElevatedRequest.Target"/> the user's home.</summary>
    Cleanup,
}

/// <summary>A file operation for the elevated helper (written as JSON into a private folder, next to its result).</summary>
public sealed record ElevatedRequest(ElevatedOperation Operation, IReadOnlyList<string> Sources, string? Target = null, string? NewName = null);

/// <summary>
/// Operations the user's rights do not allow (a protected folder, a file of another user, a system file): with the user's
/// consent the application starts itself once more with administrator / root rights — through the system's own dialog
/// (UAC on Windows, polkit on Linux, the authorization dialog on macOS) — does only that operation without a window, and
/// reports back.
/// </summary>
public static class Elevation
{
    /// <summary>The command line switch of the helper: <c>--elevated request.json result.json sha256-of-the-request</c>.</summary>
    public const string Switch = "--elevated";

    private const long MaxRequestBytes = 16 * 1024 * 1024;

    private const UnixFileMode GroupAndOthers = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
        | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    private static readonly Regex s_ruleId = new("^[A-Za-z0-9._-]{1,80}$", RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Whether an error means missing rights.</summary>
    public static bool IsAccessDenied(Exception ex) =>
        ex is UnauthorizedAccessException
        || (ex is IOException io && ((io.HResult & 0xFFFF) == 5 || io.Message.Contains("ermission denied", StringComparison.Ordinal)));

    /// <summary>
    /// Runs <paramref name="request"/> with administrator rights; null when the user refused the system's dialog (or it is
    /// not available), otherwise the errors (empty: done).
    /// </summary>
    public static async Task<IReadOnlyList<string>?> RunAsync(IPlatformService platform, ElevatedRequest request)
    {
        var program = Environment.ProcessPath;
        if (string.IsNullOrEmpty(program))
        {
            return null;
        }
        var (requestFile, resultFile, hash) = WriteRequest(request);
        try
        {
            // a "dotnet NextCommander.dll" run has no own executable: the host runs the dll
            var arguments = new List<string>();
            if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                && AppRestart.ProgramDll() is { } dll)
            {
                arguments.Add(dll);
            }
            arguments.AddRange([Switch, requestFile, resultFile, hash]);
            if (!await platform.RunElevatedAsync(program, arguments))
            {
                return null;
            }
            return File.Exists(resultFile) && new FileInfo(resultFile) is { Length: <= MaxRequestBytes, LinkTarget: null }
                ? JsonSerializer.Deserialize<List<string>>(await File.ReadAllTextAsync(resultFile)) ?? []
                : ["The operation with administrator rights did not report back."];
        }
        finally
        {
            foreach (var file in new[] { requestFile, resultFile })
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // left in the private folder
                }
            }
        }
    }

    /// <summary>The request in a new file of the private folder, where its result will be, and the SHA-256 the helper is given.</summary>
    internal static (string Request, string Result, string Hash) WriteRequest(ElevatedRequest request)
    {
        var folder = PrivateFolder();
        var id = Guid.NewGuid().ToString("N");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request);
        var requestFile = Path.Combine(folder, id + ".json");
        WriteNew(requestFile, bytes, shared: false);
        return (requestFile, Path.Combine(folder, id + ".result.json"), Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    /// <summary>
    /// The helper itself (started with administrator rights): does the request the user approved and writes the errors; returns
    /// the exit code. It acts only on the bytes whose SHA-256 came on its own command line, and creates the result file itself.
    /// </summary>
    public static int Serve(string requestFile, string resultFile, string expectedHash)
    {
        var errors = new List<string>();
        try
        {
            if (!string.Equals(Path.GetDirectoryName(Path.GetFullPath(requestFile)), Path.GetDirectoryName(Path.GetFullPath(resultFile)), StringComparison.Ordinal))
            {
                throw new InvalidDataException("The request and its result must be in the same folder.");
            }
            var bytes = ReadRequest(requestFile);
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), Convert.FromHexString(expectedHash)))
            {
                throw new InvalidDataException("The request is not the one that was approved.");
            }
            var request = JsonSerializer.Deserialize<ElevatedRequest>(bytes) ?? throw new InvalidDataException("Empty request.");
            Validate(request);
            errors.AddRange(Task.Run(() => Execute(request)).GetAwaiter().GetResult()); // no synchronization context to wait on
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException or FormatException or ArgumentException)
        {
            errors.Add(ex.Message);
        }
        try
        {
            WriteNew(resultFile, JsonSerializer.SerializeToUtf8Bytes(errors), shared: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 2;
        }
        return errors.Count == 0 ? 0 : 1;
    }

    /// <summary>
    /// A folder only this user (on Windows also the administrators and the system) can enter, not the shared temp folder: other
    /// users can neither plant a request nor a link where the elevated helper reads and writes.
    /// </summary>
    private static string PrivateFolder()
    {
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        var folder = !OperatingSystem.IsWindows() && !string.IsNullOrEmpty(runtime) && Directory.Exists(runtime)
            ? Path.Combine(runtime, "nextcommander-elevated")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NextCommander", "elevated");
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(folder);
            RestrictToUser(folder);
        }
        else
        {
            const UnixFileMode owner = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(folder, owner);
            File.SetUnixFileMode(folder, owner);
        }
        return folder;
    }

    [SupportedOSPlatform("windows")]
    private static void RestrictToUser(string folder)
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        var user = WindowsIdentity.GetCurrent().User ?? throw new IOException("No user to give the folder to.");
        foreach (var sid in new[] { user, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        new DirectoryInfo(folder).SetAccessControl(security);
    }

    /// <summary>
    /// Creates the file and fails when anything is there, a link included. The result is made by the helper (root, an
    /// administrator): the user must be able to read it, which its private folder keeps everybody else from.
    /// </summary>
    private static void WriteNew(string path, byte[] bytes, bool shared)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = shared
                ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead
                : UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        using var stream = new FileStream(path, options);
        stream.Write(bytes);
    }

    private static byte[] ReadRequest(string path)
    {
        var plain = new FileInfo(path);
        if (!plain.Exists || plain.LinkTarget is not null || plain.Attributes.HasFlag(FileAttributes.ReparsePoint) || plain.Length > MaxRequestBytes)
        {
            throw new IOException("The request is not a plain file of the expected size.");
        }
        if (!OperatingSystem.IsWindows())
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
            if ((File.GetUnixFileMode(path) & GroupAndOthers) != 0 || (File.GetUnixFileMode(folder) & GroupAndOthers) != 0)
            {
                throw new IOException("The request or its folder is open to other users.");
            }
        }
        return File.ReadAllBytes(path);
    }

    private static void Validate(ElevatedRequest request)
    {
        if (!Enum.IsDefined(request.Operation) || request.Sources is null)
        {
            throw new InvalidDataException("Unknown operation.");
        }
        if (request.Operation != ElevatedOperation.Cleanup)
        {
            foreach (var path in request.Sources)
            {
                RequirePath(path);
                if (request.Operation != ElevatedOperation.Copy && IsRoot(path))
                {
                    throw new InvalidDataException("A drive's root cannot be changed this way.");
                }
            }
        }
        switch (request.Operation)
        {
            case ElevatedOperation.Cleanup:
                if (request.Sources.Count == 0 || request.Sources.Any(id => !s_ruleId.IsMatch(id)))
                {
                    throw new InvalidDataException("A cleanup request names rules.");
                }
                if (request.Target is not null)
                {
                    RequirePath(request.Target);
                }
                break;
            case ElevatedOperation.CreateFolder:
                if (request.Sources.Count != 0)
                {
                    throw new InvalidDataException("A new folder has no sources.");
                }
                RequirePath(request.Target);
                break;
            case ElevatedOperation.Rename:
                if (request.Sources.Count != 1 || string.IsNullOrEmpty(request.NewName) || request.NewName is "." or ".."
                    || request.NewName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    throw new InvalidDataException("A rename names one item and a plain new name.");
                }
                break;
            case ElevatedOperation.Copy or ElevatedOperation.Move:
                if (request.Sources.Count == 0)
                {
                    throw new InvalidDataException("Nothing to copy or move.");
                }
                RequirePath(request.Target);
                break;
            default:
                if (request.Sources.Count == 0)
                {
                    throw new InvalidDataException("Nothing to delete.");
                }
                break;
        }
    }

    private static bool IsRoot(string path) =>
        Path.GetPathRoot(path) is { } root
        && string.Equals(Path.TrimEndingDirectorySeparator(root), Path.TrimEndingDirectorySeparator(path), StringComparison.Ordinal);

    private static void RequirePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(path)
            || !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(path), StringComparison.Ordinal))
        {
            throw new InvalidDataException("A path in the request is not a full, plain path.");
        }
    }

    private static async Task<IReadOnlyList<string>> Execute(ElevatedRequest request)
    {
        var local = new LocalFileSystemProvider();
        var registry = new ProviderRegistry([local]);
        var sources = new List<VfsEntry>();
        foreach (var path in request.Sources)
        {
            if (await local.GetEntryAsync(VfsPath.Local(path), CancellationToken.None) is { } entry)
            {
                sources.Add(entry);
            }
        }
        switch (request.Operation)
        {
            case ElevatedOperation.Cleanup:
                // the rules are made here again: the request names rules, never paths or commands
                var home = request.Target ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var environment = Core.Cleanup.CleanupEnvironment.Current(null, null, null) with
                {
                    Home = home,
                    Protected = Core.Cleanup.CleanupEnvironment.ProtectedFolders(home),
                };
                return await Core.Cleanup.CleanupRunner.RunSystemAsync(environment, [.. request.Sources], CancellationToken.None);
            case ElevatedOperation.CreateFolder:
                await local.CreateDirectoryAsync(VfsPath.Local(request.Target!), CancellationToken.None);
                return [];
            case ElevatedOperation.Rename when sources.Count == 1 && request.NewName is { Length: > 0 } name:
                var parent = sources[0].Path.Parent!;
                await local.MoveAsync(sources[0].Path, parent.Combine(name), overwrite: false, CancellationToken.None);
                return [];
            case ElevatedOperation.Copy or ElevatedOperation.Move when request.Target is not null:
                var copy = new CopyMoveJob(registry, sources, VfsPath.Local(request.Target), request.Operation == ElevatedOperation.Move,
                    new CopyOptions { ConflictPolicy = ConflictPolicy.Overwrite });
                await copy.RunAsync();
                return [.. copy.Errors.Select(e => $"{e.Item}: {e.Message}")];
            case ElevatedOperation.Delete or ElevatedOperation.Trash:
                var delete = new DeleteJob(registry, sources, request.Operation == ElevatedOperation.Trash ? PlatformServiceFactory.Create() : null);
                await delete.RunAsync();
                return [.. delete.Errors.Select(e => $"{e.Item}: {e.Message}")];
            default:
                return ["Unknown operation."];
        }
    }
}
