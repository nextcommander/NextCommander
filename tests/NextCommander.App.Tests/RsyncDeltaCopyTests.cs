using System.Diagnostics;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using NextCommander.Vfs.Remote;
using NextCommander.Vfs.Remote.Rsync;

namespace NextCommander.App.Tests;

/// <summary>
/// The delta copy over SSH (rsync) end to end: this computer's rsync, the program itself as its remote shell (the
/// NextCommander file in the tests' folder, started with --rsync-bridge), and the server's side run as a local process
/// (skipped without rsync). Also the copy job with it and without rsync.
/// </summary>
[Collection("RsyncDelta")]
public sealed class RsyncDeltaCopyTests : IDisposable
{
    private readonly RsyncTempDir _dir = new();
    private readonly Func<string?> _findLocal = RsyncDelta.FindLocal;
    private readonly Func<IReadOnlyList<string>?> _bridge = RsyncDelta.BridgeProgram;

    public RsyncDeltaCopyTests() => RsyncDelta.BridgeProgram = Bridge;

    public void Dispose()
    {
        RsyncDelta.FindLocal = _findLocal;
        RsyncDelta.BridgeProgram = _bridge;
        _dir.Dispose();
    }

    /// <summary>The program in the tests' folder (its apphost comes with the App's reference).</summary>
    internal static IReadOnlyList<string> Bridge() => [Path.Combine(AppContext.BaseDirectory, "NextCommander")];

    [Fact]
    public async Task An_upload_and_a_download_send_only_the_changed_blocks()
    {
        if (LocalRsync() is null)
        {
            Assert.Skip("rsync is not installed.");
        }
        var local = Path.Combine(_dir.Root, "local.bin");
        var server = Path.Combine(_dir.Root, "server.bin");
        WriteRandom(local, 20 * 1024 * 1024, seed: 1);
        File.Copy(local, server);
        Change(local, 7_000_000, 1024, seed: 2);

        var progress = new List<long>();
        var up = await RsyncDelta.RunAsync(new LocalExec(), new DeltaCopyRequest(local, VfsPath.Create("sftp", "me@host", server), DeltaDirection.Upload),
            done => { lock (progress) { progress.Add(done); } }, TestContext.Current.CancellationToken);
        Assert.True(up.Done, up.Problem);
        Assert.Equal(File.ReadAllBytes(local), File.ReadAllBytes(server));
        Assert.True(up.LiteralBytes is < 64 * 1024, $"literal data: {up.LiteralBytes}");
        Assert.True(up.BytesSent < 1024 * 1024, $"sent: {up.BytesSent}");
        Assert.Contains(20L * 1024 * 1024, progress);
        Assert.Equal(File.GetLastWriteTimeUtc(local), File.GetLastWriteTimeUtc(server), TimeSpan.FromSeconds(1));

        Change(server, 100, 1024, seed: 3);
        var down = await RsyncDelta.RunAsync(new LocalExec(), new DeltaCopyRequest(local, VfsPath.Create("sftp", "me@host", server), DeltaDirection.Download),
            null, TestContext.Current.CancellationToken);
        Assert.True(down.Done, down.Problem);
        Assert.Equal(File.ReadAllBytes(server), File.ReadAllBytes(local));
        Assert.True(down.LiteralBytes is < 64 * 1024, $"literal data: {down.LiteralBytes}");
        Assert.Empty(Directory.GetFiles(_dir.Root, ".*")); // no temporary file of rsync left
    }

    [Fact]
    public async Task A_cancelled_copy_leaves_the_old_version_whole()
    {
        if (LocalRsync() is null)
        {
            Assert.Skip("rsync is not installed.");
        }
        var local = Path.Combine(_dir.Root, "local.bin");
        var server = Path.Combine(_dir.Root, "server.bin");
        WriteRandom(local, 20 * 1024 * 1024, seed: 4);
        WriteRandom(server, 20 * 1024 * 1024, seed: 5); // nothing alike: everything goes, slowly
        var old = File.ReadAllBytes(server);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1.5));
        var exec = new LocalExec();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RsyncDelta.RunAsync(exec,
            new DeltaCopyRequest(local, VfsPath.Create("sftp", "me@host", server), DeltaDirection.Upload) { BytesPerSecond = 1024 * 1024 }, null, cts.Token));
        Assert.Equal(old, File.ReadAllBytes(server));
    }

    [Fact]
    public async Task The_copy_job_uses_the_delta_copy_for_a_big_file_in_the_way_and_copies_normally_without_rsync()
    {
        if (LocalRsync() is null)
        {
            Assert.Skip("rsync is not installed.");
        }
        var serverDir = Path.Combine(_dir.Root, "server");
        Directory.CreateDirectory(serverDir);
        var local = Path.Combine(_dir.Root, "big.bin");
        WriteRandom(local, 10 * 1024 * 1024, seed: 6);
        File.Copy(local, Path.Combine(serverDir, "big.bin"));
        Change(local, 3_000_000, 1024, seed: 7);
        var fake = new FakeSshProvider();
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), fake]);
        var target = VfsPath.Create(FakeSshProvider.SchemeName, "host", serverDir);
        var options = new CopyOptions { ConflictPolicy = ConflictPolicy.Overwrite, DeltaTransfer = true };

        var job = new CopyMoveJob(registry, [Entry(local)], target, move: false, options);
        await job.RunAsync();
        Assert.Empty(job.Errors);
        Assert.Equal(1, fake.DeltaDone);
        Assert.Equal(0, fake.Writes);
        Assert.Equal(File.ReadAllBytes(local), File.ReadAllBytes(Path.Combine(serverDir, "big.bin")));
        Assert.Equal(job.Progress.Snapshot().TotalBytes, job.Progress.Snapshot().DoneBytes);

        // rsync missing (on either side): the normal copy, nothing lost
        RsyncDelta.FindLocal = () => null;
        Change(local, 5_000_000, 1024, seed: 8);
        job = new CopyMoveJob(registry, [Entry(local)], target, move: false, options);
        await job.RunAsync();
        Assert.Empty(job.Errors);
        Assert.Equal(1, fake.DeltaDone);
        Assert.Equal(1, fake.Writes);
        Assert.Equal(File.ReadAllBytes(local), File.ReadAllBytes(Path.Combine(serverDir, "big.bin")));
        Assert.Equal(job.Progress.Snapshot().TotalBytes, job.Progress.Snapshot().DoneBytes);

        // with Verify: the normal copy (it hashes what it reads)
        RsyncDelta.FindLocal = _findLocal;
        job = new CopyMoveJob(registry, [Entry(local)], target, move: false, options with { Verify = true });
        await job.RunAsync();
        Assert.Empty(job.Errors);
        Assert.Equal(1, fake.DeltaDone);
        Assert.Equal(2, fake.Writes);
    }

    private static VfsEntry Entry(string path)
    {
        var info = new FileInfo(path);
        return new VfsEntry { Name = info.Name, Path = VfsPath.Local(path), Size = info.Length, LastWriteTime = info.LastWriteTime };
    }

    private static string? LocalRsync() => OperatingSystem.IsWindows() ? null : RsyncDelta.FindOnPath();

    private static void WriteRandom(string path, int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
    }

    private static void Change(string path, long offset, int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
        stream.Position = offset;
        stream.Write(bytes);
    }

    /// <summary>The "server": commands run by /bin/sh on this computer.</summary>
    internal sealed class LocalExec : IRemoteExec
    {
        public int Started { get; private set; }

        public async Task<(int? ExitCode, string Output)> RunAsync(string command, CancellationToken cancellationToken)
        {
            using var process = Process.Start(Shell(command))!;
            process.StandardInput.Close();
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return (process.ExitCode, output);
        }

        public IRemoteProcess Start(string command)
        {
            Started++;
            return new Running(Process.Start(Shell(command))!);
        }

        private static ProcessStartInfo Shell(string command)
        {
            var start = new ProcessStartInfo("/bin/sh") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(command);
            return start;
        }

        private sealed class Running : IRemoteProcess
        {
            private readonly Process _process;
            private readonly Task<string> _error;

            public Running(Process process)
            {
                _process = process;
                _error = process.StandardError.ReadToEndAsync();
                Completion = WaitAsync();
            }

            private async Task<int?> WaitAsync()
            {
                await _process.WaitForExitAsync();
                return _process.ExitCode;
            }

            public Stream Input => _process.StandardInput.BaseStream;

            public Stream Output => _process.StandardOutput.BaseStream;

            public Task<int?> Completion { get; }

            public string Error => _error.IsCompleted ? _error.Result : string.Empty;

            public void Cancel()
            {
                try
                {
                    _process.Kill();
                }
                catch (InvalidOperationException)
                {
                }
            }

            public async ValueTask DisposeAsync()
            {
                Cancel();
                await _process.WaitForExitAsync();
                _process.Dispose();
            }
        }
    }

    /// <summary>A "server" whose files are this computer's (fake://host/&lt;local path&gt;), with the delta copy through <see cref="LocalExec"/>.</summary>
    private sealed class FakeSshProvider : IFileSystemProvider, IDeltaTransfer
    {
        public const string SchemeName = "fakessh";

        private readonly LocalFileSystemProvider _local = new();

        public int DeltaDone;

        public int Writes;

        public string Scheme => SchemeName;

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read | ProviderCapabilities.Write | ProviderCapabilities.SetTimes;

        private static VfsPath L(VfsPath path) => VfsPath.Local(path.Path);

        private static VfsEntry? R(VfsEntry? entry, VfsPath path) => entry is null ? null : entry with { Path = path };

        public async Task<DeltaCopyResult> TryDeltaCopyAsync(DeltaCopyRequest request, Action<long>? progress, CancellationToken cancellationToken)
        {
            var result = await RsyncDelta.RunAsync(new LocalExec(), request, progress, cancellationToken);
            if (result.Done)
            {
                Interlocked.Increment(ref DeltaDone);
            }
            return result;
        }

        public async Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) =>
            [.. (await _local.ListAsync(L(directory), cancellationToken)).Select(e => e with { Path = directory.Combine(e.Name) })];

        public async Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) => R(await _local.GetEntryAsync(L(path), cancellationToken), path);

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => _local.OpenReadAsync(L(path), cancellationToken);

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Writes);
            return _local.OpenWriteAsync(L(path), overwrite, cancellationToken);
        }

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => _local.CreateDirectoryAsync(L(path), cancellationToken);

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => _local.DeleteAsync(L(path), recursive, cancellationToken);

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) =>
            _local.MoveAsync(L(source), L(destination), overwrite, cancellationToken);

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) =>
            _local.SetTimesAsync(L(path), creationTime, lastWriteTime, cancellationToken);
    }
}


/// <summary>
/// The delta copy against a real SSH server: FM_TEST_SFTP (sftp://user:password@host:port/writable/dir; the server needs
/// rsync and a shell, else the test is skipped). A 20 MB file goes up, 1 KB of it changes, and the second copy sends little.
/// </summary>
[Collection("RsyncDelta")]
public sealed class RsyncDeltaIntegrationTests : IDisposable
{
    private readonly RsyncTempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task A_changed_big_file_goes_to_the_server_as_its_changes()
    {
        var url = Environment.GetEnvironmentVariable("FM_TEST_SFTP") ?? string.Empty;
        if (url.Length == 0)
        {
            Assert.Skip("FM_TEST_SFTP is not set.");
        }
        if (OperatingSystem.IsWindows() || RsyncDelta.FindOnPath() is null)
        {
            Assert.Skip("rsync is not installed on this computer.");
        }
        var uri = new Uri(url);
        var userInfo = uri.UserInfo.Split(':', 2);
        RsyncDelta.BridgeProgram = RsyncDeltaCopyTests.Bridge;
        var hooks = new RemoteHooks
        {
            GetPassword = (_, retry) => Task.FromResult<string?>(retry ? null : Uri.UnescapeDataString(userInfo[1])),
            ConfirmFingerprint = (_, _, _, _) => Task.FromResult(true),
            ResolveConnection = (scheme, authority) => RemoteConnection.FromAuthority(scheme, authority),
        };
        await using var sftp = new SftpFileSystemProvider(hooks);
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), sftp]);
        var authority = Uri.EscapeDataString(Uri.UnescapeDataString(userInfo[0])) + "@" + uri.Host + (uri.IsDefaultPort ? "" : ":" + uri.Port);
        var root = VfsPath.Create("sftp", authority, uri.AbsolutePath.TrimEnd('/') + "/fm-delta-" + Guid.NewGuid().ToString("N")[..6]);
        var ct = TestContext.Current.CancellationToken;
        await sftp.CreateDirectoryAsync(root, ct);
        try
        {
            var local = Path.Combine(_dir.Root, "big.bin");
            var bytes = new byte[20 * 1024 * 1024];
            new Random(11).NextBytes(bytes);
            await File.WriteAllBytesAsync(local, bytes, ct);
            var first = new CopyMoveJob(registry, [new VfsEntry { Name = "big.bin", Path = VfsPath.Local(local), Size = bytes.Length, LastWriteTime = DateTime.Now }],
                root, move: false, new CopyOptions { ConflictPolicy = ConflictPolicy.Overwrite });
            await first.RunAsync();
            Assert.Empty(first.Errors);

            new Random(12).NextBytes(bytes.AsSpan(9_000_000, 1024));
            await File.WriteAllBytesAsync(local, bytes, ct);
            var result = await sftp.TryDeltaCopyAsync(new DeltaCopyRequest(local, root.Combine("big.bin"), DeltaDirection.Upload), null, ct);
            if (!result.Done && result.Problem?.Contains("no rsync", StringComparison.OrdinalIgnoreCase) == true)
            {
                Assert.Skip("The server has no rsync.");
            }
            Assert.True(result.Done, result.Problem);
            Assert.True(result.BytesSent < bytes.Length / 20, $"sent {result.BytesSent} of {bytes.Length} bytes");

            await using var back = await sftp.OpenReadAsync(root.Combine("big.bin"), ct);
            using var copy = new MemoryStream();
            await back.CopyToAsync(copy, ct);
            Assert.Equal(bytes, copy.ToArray());

            // back down through the copy job: an older local version is updated with rsync too
            var updated = new List<string>();
            void Note(object? sender, NextCommander.Core.Net.ConnectionLogEntry entry)
            {
                lock (updated)
                {
                    updated.Add(entry.Message);
                }
            }
            NextCommander.Core.Net.ConnectionLog.Written += Note;
            try
            {
                var downloads = Path.Combine(_dir.Root, "down");
                Directory.CreateDirectory(downloads);
                var older = (byte[])bytes.Clone();
                new Random(13).NextBytes(older.AsSpan(1_000_000, 1024));
                await File.WriteAllBytesAsync(Path.Combine(downloads, "big.bin"), older, ct);
                var remoteEntry = await sftp.GetEntryAsync(root.Combine("big.bin"), ct);
                var download = new CopyMoveJob(registry, [remoteEntry!], VfsPath.Local(downloads), move: false,
                    new CopyOptions { ConflictPolicy = ConflictPolicy.Overwrite, DeltaTransfer = true });
                await download.RunAsync();
                Assert.Empty(download.Errors);
                Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(downloads, "big.bin"), ct));
                lock (updated)
                {
                    Assert.Contains(updated, m => m.Contains("updated with rsync", StringComparison.Ordinal));
                }

                // SCP: rsync on the session's shell client
                await using var scp = new ScpFileSystemProvider(hooks);
                new Random(14).NextBytes(bytes.AsSpan(15_000_000, 1024));
                await File.WriteAllBytesAsync(local, bytes, ct);
                var scpResult = await scp.TryDeltaCopyAsync(
                    new DeltaCopyRequest(local, VfsPath.Create("scp", authority, root.Combine("big.bin").Path), DeltaDirection.Upload), null, ct);
                Assert.True(scpResult.Done, scpResult.Problem);
                Assert.True(scpResult.BytesSent < bytes.Length / 20, $"sent {scpResult.BytesSent} of {bytes.Length} bytes");
            }
            finally
            {
                NextCommander.Core.Net.ConnectionLog.Written -= Note;
            }
        }
        finally
        {
            await sftp.DeleteAsync(root, recursive: true, CancellationToken.None);
        }
    }
}

/// <summary>A folder of the system's temp for one test.</summary>
internal sealed class RsyncTempDir : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("nc-rsync-test-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort
        }
    }
}
