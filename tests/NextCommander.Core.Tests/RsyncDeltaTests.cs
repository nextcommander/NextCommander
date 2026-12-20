using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;
using NextCommander.Vfs.Remote.Rsync;

namespace NextCommander.Core.Tests;

/// <summary>
/// The delta copy over SSH (rsync): the arguments, the command run on the server, rsync's progress and statistics. Whole
/// copies through the bridge (the program's own file) are in the App tests (RsyncDeltaCopyTests).
/// </summary>
public sealed class RsyncDeltaTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly Func<string?> _findLocal = RsyncDelta.FindLocal;

    public void Dispose()
    {
        RsyncDelta.FindLocal = _findLocal;
        _dir.Dispose();
    }

    private static readonly VfsPath Remote = VfsPath.Create("sftp", "me@host", "/srv/a b/it's.bin");

    [Fact]
    public void The_local_arguments_follow_the_direction_and_the_options()
    {
        var upload = RsyncDelta.LocalArguments(new DeltaCopyRequest("/home/me/x.bin", Remote, DeltaDirection.Upload) { BytesPerSecond = 512 * 1024 }, "/tmp/rsh");
        Assert.Equal(["--ignore-times", "--progress", "--stats", "-t", "--bwlimit=512", "-e", "/tmp/rsh", "/home/me/x.bin", "nc:/nc-delta-target"], upload);

        var download = RsyncDelta.LocalArguments(new DeltaCopyRequest("/home/me/x.bin", Remote, DeltaDirection.Download) { PreserveTimes = false }, "/tmp/rsh");
        Assert.Equal(["--ignore-times", "--progress", "--stats", "-e", "/tmp/rsh", "nc:/nc-delta-target", "/home/me/x.bin"], download);
    }

    [Fact]
    public void The_server_command_keeps_only_options_and_quotes_the_real_path()
    {
        // rsync 3 (compact options) and openrsync (separate ones, --sender for a download)
        Assert.Equal("rsync '--server' '-vlogDtpre.iLsfxC' . '/srv/a b/it'\\''s.bin'",
            RsyncDelta.RemoteCommand(["nc", "rsync", "--server", "-vlogDtpre.iLsfxC", ".", "/nc-delta-target"], Remote.Path));
        Assert.Equal("rsync '--server' '--sender' '-t' '--ignore-times' . '/srv/a b/it'\\''s.bin'",
            RsyncDelta.RemoteCommand(["nc", "rsync", "--server", "--sender", "-t", "--ignore-times", ".", "/nc-delta-target"], Remote.Path));

        Assert.Null(RsyncDelta.RemoteCommand(["nc", "sh", "--server", ".", "/nc-delta-target"], Remote.Path)); // not rsync
        Assert.Null(RsyncDelta.RemoteCommand(["nc", "rsync", "--server", "-t", ".", "/etc/passwd"], Remote.Path)); // not the placeholder
        Assert.Null(RsyncDelta.RemoteCommand(["nc", "rsync", "--server", "-t", "x; rm -rf ~", ".", "/nc-delta-target"], Remote.Path));
        Assert.Null(RsyncDelta.RemoteCommand(["nc", "rsync", "--server", "-s", "."], Remote.Path)); // protected arguments: no path
        Assert.Null(RsyncDelta.RemoteCommand(["nc", "rsync", "-t", ".", "/nc-delta-target"], Remote.Path));
    }

    [Fact]
    public void Progress_lines_of_both_rsyncs_are_read()
    {
        Assert.Equal(1_234_567, RsyncDelta.ParseProgress("      1,234,567  42%    1.20MB/s    0:00:10"));
        Assert.Equal(20_971_520, RsyncDelta.ParseProgress("     20,971,520 100%   19.53MB/s    0:00:01 (xfr#1, to-chk=0/1)"));
        Assert.Equal(20_000_000, RsyncDelta.ParseProgress("       20000000 100%  285.44MB/s   00:00:00 (xfer#1, to-check=0/1)"));
        Assert.Null(RsyncDelta.ParseProgress("big.bin"));
        Assert.Null(RsyncDelta.ParseProgress("Number of files: 1"));
    }

    [Fact]
    public void The_statistics_of_both_rsyncs_are_read()
    {
        const string Rsync3 = """
            Number of files: 1 (reg: 1)
            Literal data: 4,480 bytes
            Matched data: 19,995,520 bytes
            Total bytes sent: 22,427

            sent 22,427 bytes  received 26,832 bytes  99,518.00 bytes/sec
            total size is 20,000,000  speedup is 406.02
            """;
        Assert.Equal((22_427L, 26_832L, (long?)4_480), RsyncDelta.ParseStats(Rsync3));

        const string OpenRsync = """
            sent 26832 bytes  received 40327 bytes  671590000 bytes/sec
            total size is 20000000  speedup is 297.80
            Unmatched data: 4480 B
            Matched data: 19995520 B
            """;
        Assert.Equal((26_832L, 40_327L, (long?)4_480), RsyncDelta.ParseStats(OpenRsync));
        Assert.Equal((0L, 0L, (long?)null), RsyncDelta.ParseStats("rsync: connection unexpectedly closed"));
    }

    [Fact]
    public void A_probe_finds_rsync_only_by_a_path_and_exit_code_zero()
    {
        Assert.True(RsyncDelta.ProbeFound(0, "/usr/bin/rsync\n"));
        Assert.False(RsyncDelta.ProbeFound(1, string.Empty));
        Assert.False(RsyncDelta.ProbeFound(0, " "));
        Assert.False(RsyncDelta.ProbeFound(null, "/usr/bin/rsync"));
    }

    [Fact]
    public async Task Without_rsync_here_nothing_is_done_and_no_server_is_asked()
    {
        RsyncDelta.FindLocal = () => null;
        var exec = new LocalExec();
        var result = await RsyncDelta.RunAsync(exec, new DeltaCopyRequest("/x", Remote, DeltaDirection.Upload), null, CancellationToken.None);
        Assert.False(result.Done);
        Assert.Equal(0, exec.Started);

        // the SFTP provider does not even log in
        var hooks = new RemoteHooks { ResolveConnection = (scheme, authority) => throw new InvalidOperationException("no login expected") };
        await using var sftp = new SftpFileSystemProvider(hooks);
        Assert.False((await sftp.TryDeltaCopyAsync(new DeltaCopyRequest("/x", Remote, DeltaDirection.Upload), null, CancellationToken.None)).Done);
    }

    [Fact]
    public void The_remote_shell_starts_the_bridge_with_the_folder_and_rsyncs_arguments()
    {
        Assert.Equal("#!/bin/sh\nexec '/opt/Next Commander/NextCommander' --rsync-bridge '/tmp/nc-rsync-1' \"$@\"\n",
            RsyncDelta.Script("/tmp/nc-rsync-1", ["/opt/Next Commander/NextCommander"]));
    }

    /// <summary>A server that must not be asked.</summary>
    private sealed class LocalExec : IRemoteExec
    {
        public int Started { get; private set; }

        public Task<(int? ExitCode, string Output)> RunAsync(string command, CancellationToken cancellationToken) => throw new InvalidOperationException(command);

        public IRemoteProcess Start(string command)
        {
            Started++;
            throw new InvalidOperationException(command);
        }
    }
}
