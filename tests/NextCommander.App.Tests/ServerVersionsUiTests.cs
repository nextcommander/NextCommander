using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>Previous versions of a file on a server that keeps snapshots (SMB; user's request, 20 December 2026), with a made-up provider.</summary>
public sealed class ServerVersionsUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private sealed class SnapshotProvider : IFileSystemProvider, IPreviousVersionsSupport
    {
        public MemoryProvider Inner { get; } = new();

        public List<RemoteVersion> Versions { get; } = [];

        public string Scheme => Inner.Scheme;

        public ProviderCapabilities Capabilities => Inner.Capabilities;

        public Task<IReadOnlyList<RemoteVersion>> PreviousVersionsAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RemoteVersion>>(Versions);

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) => Inner.ListAsync(directory, cancellationToken);

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) => Inner.GetEntryAsync(path, cancellationToken);

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => Inner.OpenReadAsync(path, cancellationToken);

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) => Inner.OpenWriteAsync(path, overwrite, cancellationToken);

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => Inner.CreateDirectoryAsync(path, cancellationToken);

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => Inner.DeleteAsync(path, recursive, cancellationToken);

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) =>
            Inner.MoveAsync(source, destination, overwrite, cancellationToken);

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) =>
            Inner.SetTimesAsync(path, creationTime, lastWriteTime, cancellationToken);
    }

    [AvaloniaFact]
    public async Task The_snapshots_of_a_server_file_are_listed_in_the_panel()
    {
        var provider = new SnapshotProvider();
        provider.Inner.Add("/", "share", isDirectory: true);
        provider.Inner.Add("/share", "a.txt", size: 3);
        provider.Inner.Add("/share", "@GMT-2026.12.01-10.00.00", isDirectory: true);
        var old = provider.Inner.Add("/share/@GMT-2026.12.01-10.00.00", "a.txt", size: 2);
        var (_, vm) = await _fx.OpenAsync(provider);
        await vm.Left.NavigateAsync(VfsPath.Create("mem", "host", "/share"), "a.txt");

        // none kept: said
        Assert.True(MainWindowViewModel.PreviousVersionsAvailable(vm.Left));
        await vm.ExecuteAsync("nc_PreviousVersions");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("The server keeps no earlier versions of a.txt", StringComparison.Ordinal));

        provider.Versions.Add(new RemoteVersion(old, new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc).ToLocalTime()));
        await vm.ExecuteAsync("nc_PreviousVersions");
        Assert.Equal("Versions: a.txt", vm.Left.VirtualTitle);
        var row = Assert.Single(vm.Left.Items, i => i.Entry is not null);
        Assert.Equal(old.Path, row.Entry!.Path.Path);
        Assert.False(MainWindowViewModel.PreviousVersionsAvailable(vm.Left));
    }
}
