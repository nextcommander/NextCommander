using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Files &gt; Change attributes on the local file system, on every system.</summary>
public sealed class ChangeAttributesJobTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly LocalFileSystemProvider _local = new();
    private readonly ProviderRegistry _registry;

    public ChangeAttributesJobTests()
    {
        _registry = new ProviderRegistry([_local]);
    }

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFileSystemEntries(_tmp.Root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        _tmp.Dispose();
    }

    private async Task<ChangeAttributesJob> Run(string name, EntryAttributes set, EntryAttributes clear)
    {
        var entry = (await _local.GetEntryAsync(_tmp.VPath(name), CancellationToken.None))!;
        var job = new ChangeAttributesJob(_registry, [entry], new AttributeChange(set, clear, null, false));
        await job.RunAsync();
        return job;
    }

    private EntryAttributes Read(string name) => _local.GetEntryAsync(_tmp.VPath(name), CancellationToken.None).Result!.Attributes;

    [Fact]
    public async Task Read_only_is_set_and_cleared()
    {
        File.WriteAllText(Path.Combine(_tmp.Root, "a.txt"), "x");

        Assert.Equal(1, (await Run("a.txt", EntryAttributes.ReadOnly, EntryAttributes.None)).Changed);
        Assert.True(Read("a.txt").HasFlag(EntryAttributes.ReadOnly));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal((UnixFileMode)0, File.GetUnixFileMode(Path.Combine(_tmp.Root, "a.txt")) & (UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite));
        }

        await Run("a.txt", EntryAttributes.None, EntryAttributes.ReadOnly);
        Assert.False(Read("a.txt").HasFlag(EntryAttributes.ReadOnly));
        File.AppendAllText(Path.Combine(_tmp.Root, "a.txt"), "y"); // writable again
    }

    [Fact]
    public async Task Hidden_is_set_and_cleared_where_the_system_has_the_flag()
    {
        if (!LocalFileSystemProvider.SupportedAttributes.HasFlag(EntryAttributes.Hidden))
        {
            return; // Linux: only a name starting with a dot hides a file
        }
        File.WriteAllText(Path.Combine(_tmp.Root, "b.txt"), "x");

        await Run("b.txt", EntryAttributes.Hidden, EntryAttributes.None);
        Assert.True(Read("b.txt").HasFlag(EntryAttributes.Hidden));

        await Run("b.txt", EntryAttributes.None, EntryAttributes.Hidden);
        Assert.False(Read("b.txt").HasFlag(EntryAttributes.Hidden));
    }

    [Fact]
    public async Task A_name_starting_with_a_dot_cannot_be_shown_by_the_flag()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        File.WriteAllText(Path.Combine(_tmp.Root, ".dot"), "x");
        var interaction = new RecordingInteraction();
        var entry = (await _local.GetEntryAsync(_tmp.VPath(".dot"), CancellationToken.None))!;
        var job = new ChangeAttributesJob(_registry, [entry], new AttributeChange(EntryAttributes.None, EntryAttributes.Hidden, null, false)) { Interaction = interaction };
        await job.RunAsync();
        Assert.Equal(0, job.Changed);
        Assert.Contains(interaction.Errors, e => e.Contains("dot", StringComparison.Ordinal));
    }

    private sealed class RecordingInteraction : IJobInteraction
    {
        public List<string> Errors { get; } = [];

        public Task<ConflictResponse> ResolveConflictAsync(ConflictRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new ConflictResponse(ConflictAction.Skip, ApplyToAll: true));

        public Task<ErrorAction> HandleErrorAsync(JobError error, CancellationToken cancellationToken)
        {
            Errors.Add(error.Message);
            return Task.FromResult(ErrorAction.Skip);
        }
    }
}
