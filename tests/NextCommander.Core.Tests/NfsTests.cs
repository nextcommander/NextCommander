using System.Net;
using System.Net.Sockets;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using NextCommander.Vfs.Remote;

namespace NextCommander.Core.Tests;

/// <summary>
/// NFS (user's request, 6 December 2026): the paths, the numbers sent, the connection type; a real server with
/// FM_TEST_NFS=nfs://host/export (e.g. nfs://192.168.1.10/srv/nfs; ?uid=1000&amp;gid=1000 for other numbers).
/// </summary>
public sealed class NfsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData("/", "", "")]
    [InlineData("/srv|nfs", "/srv/nfs", "")]
    [InlineData("/srv|nfs/", "/srv/nfs", "")]
    [InlineData("/data/a/b.txt", "/data", @"a\b.txt")]
    [InlineData("/volume1|share/docs", "/volume1/share", "docs")]
    public void An_export_is_one_folder_with_its_separators_as_bars(string path, string export, string name) =>
        Assert.Equal((export, name), NfsFileSystemProvider.Split(path));

    [Fact]
    public void Exports_and_their_folder_names_go_both_ways()
    {
        Assert.Equal("srv|nfs", NfsFileSystemProvider.SegmentOf("/srv/nfs"));
        Assert.Equal("data", NfsFileSystemProvider.SegmentOf("/data/"));
        Assert.Equal("/srv/nfs", NfsFileSystemProvider.ExportOf("srv|nfs"));
    }

    [Fact]
    public void The_numbers_are_the_connection_s_or_this_computer_s()
    {
        var own = NfsFileSystemProvider.IdsOf(new RemoteConnection { Protocol = RemoteProtocol.Nfs });
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal((NfsFileSystemProvider.Nobody, NfsFileSystemProvider.Nobody), own);
        }
        else
        {
            Assert.True(own.Uid >= 0 && own.Gid >= 0);
        }
        Assert.Equal((1000, 100), NfsFileSystemProvider.IdsOf(new RemoteConnection { Protocol = RemoteProtocol.Nfs, NfsUid = 1000, NfsGid = 100 }));
        Assert.Equal((0, own.Gid), NfsFileSystemProvider.IdsOf(new RemoteConnection { Protocol = RemoteProtocol.Nfs, NfsUid = 0 }));
    }

    [Fact]
    public void Nfs_is_a_server_type_with_its_scheme()
    {
        var info = RemoteProtocols.FromScheme("nfs");
        Assert.NotNull(info);
        Assert.Equal(RemoteProtocol.Nfs, info.Protocol);
        Assert.Equal(ProtocolKind.Server, info.Kind);
        Assert.Equal("nfs", new RemoteConnection { Protocol = RemoteProtocol.Nfs }.Scheme);
    }

    [Fact]
    public async Task A_server_that_does_not_answer_is_said_to_be_so_in_time()
    {
        // a port bound but not listening refuses at once: "could not connect", not a long wait
        using var closed = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        closed.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        var hooks = new RemoteHooks
        {
            ResolveConnection = (_, authority) => new RemoteConnection { Protocol = RemoteProtocol.Nfs, Host = "127.0.0.1", TimeoutSeconds = 3 },
        };
        await using var nfs = new NfsFileSystemProvider(hooks);
        var started = DateTime.UtcNow;
        var error = await Assert.ThrowsAnyAsync<IOException>(() => nfs.ListAsync(VfsPath.Create("nfs", "127.0.0.1", "/"), CancellationToken.None));
        Assert.Contains("NFS", error.Message, StringComparison.Ordinal);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Round_trip_on_a_real_server()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_NFS") is not { Length: > 0 } url)
        {
            return; // no test server configured
        }
        var uri = new Uri(url);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        var hooks = new RemoteHooks
        {
            ResolveConnection = (_, authority) => new RemoteConnection
            {
                Protocol = RemoteProtocol.Nfs,
                Host = uri.Host,
                NfsUid = int.TryParse(query["uid"], out var uid) ? uid : null,
                NfsGid = int.TryParse(query["gid"], out var gid) ? gid : null,
            },
        };
        await using var nfs = new NfsFileSystemProvider(hooks);
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), nfs]);
        var exports = await nfs.ListAsync(VfsPath.Create("nfs", uri.Host, "/"), CancellationToken.None);
        var segment = NfsFileSystemProvider.SegmentOf(uri.AbsolutePath);
        Assert.Contains(exports, e => e.IsDirectory && e.Name == segment);

        var root = VfsPath.Create("nfs", uri.Host, "/" + segment + "/fm-test-" + Guid.NewGuid().ToString("N")[..6]);
        await nfs.CreateDirectoryAsync(root.Combine("sub"), CancellationToken.None);
        try
        {
            _dir.Write(Path.Combine("src", "a.txt"), "hello nfs", new DateTime(2021, 6, 7, 8, 9, 10));
            _dir.Write(Path.Combine("src", "deep", "b.bin"), new string('x', 300_000));
            var src = await registry.Resolve(VfsPath.Local(_dir.Root)).ListAsync(VfsPath.Local(Path.Combine(_dir.Root, "src")), CancellationToken.None);
            var upload = new CopyMoveJob(registry, src, root.Combine("sub"), move: false);
            await upload.RunAsync();
            Assert.True(upload.State == JobState.Completed, upload.Failure?.ToString() ?? string.Join("; ", upload.Errors.Select(e => e.Message)));

            var listed = await nfs.ListAsync(root.Combine("sub"), CancellationToken.None);
            Assert.Equal(["a.txt", "deep"], listed.Select(e => e.Name).Order(StringComparer.Ordinal));
            Assert.Equal(9, listed.Single(e => e.Name == "a.txt").Size);
            Assert.InRange((listed.Single(e => e.Name == "a.txt").LastWriteTime - new DateTime(2021, 6, 7, 8, 9, 10)).Duration().TotalSeconds, 0, 2);

            await nfs.MoveAsync(root.Combine("sub").Combine("a.txt"), root.Combine("sub").Combine("renamed.txt"), false, CancellationToken.None);
            var back = Path.Combine(_dir.Root, "back");
            Directory.CreateDirectory(back);
            var download = new CopyMoveJob(registry, await nfs.ListAsync(root.Combine("sub"), CancellationToken.None), VfsPath.Local(back), move: false);
            await download.RunAsync();
            Assert.Equal(JobState.Completed, download.State);
            Assert.Equal("hello nfs", File.ReadAllText(Path.Combine(back, "renamed.txt")));
            Assert.Equal(300_000, new FileInfo(Path.Combine(back, "deep", "b.bin")).Length);
        }
        finally
        {
            await nfs.DeleteAsync(root, recursive: true, CancellationToken.None);
        }
        Assert.Null(await nfs.GetEntryAsync(root, CancellationToken.None));
    }
}
