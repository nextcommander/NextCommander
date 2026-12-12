using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Disconnecting a server from the tab's menu and the macOS sidebar (user's request, 13 December 2026).</summary>
public sealed class RemoteDisconnectTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A server in memory: its folders listed, its disconnects counted.</summary>
    private sealed class FakeServer : IFileSystemProvider, IRemoteProvider
    {
        public MemoryProvider Inner { get; } = new();

        public int Disconnects { get; private set; }

        public string Scheme => "fakeremote";

        public ProviderCapabilities Capabilities => Inner.Capabilities;

        public bool CanHandle(VfsPath path) => path.Scheme == Scheme;

        public Task DisconnectAsync(VfsPath path)
        {
            Disconnects++;
            return Task.CompletedTask;
        }

        public bool IsConnected(VfsPath path) => true;

        public RemoteConnection ConnectionOf(VfsPath path) => new() { Host = path.Authority ?? string.Empty };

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
    public async Task The_tab_menu_starts_with_Disconnect_while_the_tab_is_on_a_server()
    {
        var server = new FakeServer();
        server.Inner.Add("/", "files", isDirectory: true);
        server.Inner.Add("/files", "a.txt", size: 3);
        var (w, vm) = await _fx.OpenAsync(server);
        var menu = w.LeftSideView.TabMenu!;

        // a local folder: no Disconnect
        w.LeftSideView.PrepareTabMenu(menu);
        Assert.IsNotType<Separator>(menu.Items[1]);
        Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), i => i.Header as string == "Disconnect");

        await vm.Left.NavigateAsync(VfsPath.Create("fakeremote", "host", "/files"));
        Assert.True(vm.IsRemotePath(vm.Left.CurrentPath));
        w.LeftSideView.PrepareTabMenu(menu);
        Assert.Equal("Disconnect", ((MenuItem)menu.Items[0]!).Header);
        Assert.IsType<Separator>(menu.Items[1]);
        w.LeftSideView.PrepareTabMenu(menu); // opened again: still once
        Assert.Single(menu.Items.OfType<MenuItem>(), i => i.Header as string == "Disconnect");

        ((MenuItem)menu.Items[0]!).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await WaitUntilAsync(() => vm.Left.CurrentPath is { IsLocal: true });
        Assert.Equal(1, server.Disconnects);
        w.LeftSideView.PrepareTabMenu(menu);
        Assert.DoesNotContain(menu.Items.OfType<MenuItem>(), i => i.Header as string == "Disconnect");
    }
}
