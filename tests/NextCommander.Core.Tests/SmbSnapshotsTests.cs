using System.Text;
using NextCommander.Vfs.Remote;

namespace NextCommander.Core.Tests;

/// <summary>The snapshot list of an SMB share (FSCTL_SRV_ENUMERATE_SNAPSHOTS) and the paths into a snapshot.</summary>
public sealed class SmbSnapshotsTests
{
    private static byte[] Answer(int count, params string[] tokens)
    {
        var array = Encoding.Unicode.GetBytes(string.Concat(tokens.Select(t => t + "\0")) + "\0");
        return [.. BitConverter.GetBytes(count), .. BitConverter.GetBytes(tokens.Length), .. BitConverter.GetBytes(array.Length), .. array];
    }

    [Fact]
    public void The_tokens_are_read_newest_first()
    {
        var times = SmbSnapshots.Parse(Answer(3, "@GMT-2026.11.30-08.00.00", "@GMT-2026.12.01-10.15.30", "not a token"));
        Assert.Equal([new DateTime(2026, 12, 1, 10, 15, 30, DateTimeKind.Utc), new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc)], times);
        Assert.All(times, t => Assert.Equal(DateTimeKind.Utc, t.Kind));
    }

    [Fact]
    public void The_size_answer_holds_only_the_header()
    {
        // the first call (16 bytes at most): the count and the size the list needs, no tokens
        byte[] answer = [.. BitConverter.GetBytes(2), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(100), 0, 0, 0, 0];
        Assert.Equal((2, 0, 100), SmbSnapshots.Header(answer));
        Assert.Empty(SmbSnapshots.Parse(answer));
        Assert.Null(SmbSnapshots.Header([1, 2, 3]));
    }

    [Fact]
    public void A_path_in_a_snapshot_puts_the_token_after_the_share()
    {
        var time = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal("@GMT-2026.12.01-10.00.00", SmbSnapshots.Token(time));
        Assert.Equal("/docs/@GMT-2026.12.01-10.00.00/a/b.txt", SmbSnapshots.PathAt("/docs/a/b.txt", time));
        Assert.Null(SmbSnapshots.PathAt("/docs", time));
        Assert.True(SmbSnapshots.IsSnapshotPath("/docs/@GMT-2026.12.01-10.00.00/a/b.txt"));
        Assert.False(SmbSnapshots.IsSnapshotPath("/docs/a/b.txt"));
    }

    [Fact]
    public void A_name_in_a_snapshot_gives_the_time_for_a_twrp_context()
    {
        var (time, name) = SmbSnapshots.SplitToken(@"@GMT-2026.12.01-10.00.00\a\b.txt")!.Value;
        Assert.Equal(new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc), time);
        Assert.Equal(@"a\b.txt", name);
        Assert.Equal(string.Empty, SmbSnapshots.SplitToken("@GMT-2026.12.01-10.00.00")!.Value.Name); // the share's root then
        Assert.Null(SmbSnapshots.SplitToken(@"a\b.txt"));
        Assert.Equal(time.ToFileTimeUtc(), BitConverter.ToInt64(SmbSnapshots.TimeWarpData(time)));
    }

    [Fact]
    public void SMBLibrary_still_has_what_the_twrp_request_goes_through()
    {
        // a private send of the file store and an internal wait of the client: an SMBLibrary update may rename them
        Assert.True(SmbTimeWarp.Usable);
    }
}
