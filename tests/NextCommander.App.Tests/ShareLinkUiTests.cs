using Avalonia.Headless.XUnit;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Files > Copy share link... (user's request, 28 November 2026).</summary>
public sealed class ShareLinkUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A place whose files get expiring links (like S3) and folders none.</summary>
    private sealed class SharingProvider : IFileSystemProvider, IShareLinkSupport
    {
        public MemoryProvider Inner { get; } = new();

        public List<(VfsPath Path, TimeSpan Lifetime)> Made { get; } = [];

        public string Scheme => Inner.Scheme;

        public ProviderCapabilities Capabilities => Inner.Capabilities;

        public ShareLinkKind ShareLinkKindOf(VfsPath path) => path.Name.StartsWith("no-", StringComparison.Ordinal) ? ShareLinkKind.None : ShareLinkKind.Expiring;

        public Task<ShareLink> CreateShareLinkAsync(VfsPath path, TimeSpan lifetime, CancellationToken cancellationToken)
        {
            Made.Add((path, lifetime));
            return path.Name == "broken.txt"
                ? Task.FromException<ShareLink>(new IOException("the service said no"))
                : Task.FromResult(new ShareLink(path, "https://share.test/" + path.Name, DateTimeOffset.UtcNow + lifetime, false));
        }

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

    private static VfsEntry Entry(string name) => new() { Name = name, Path = VfsPath.Parse("s3://key@s3.test/bucket/" + name) };

    [AvaloniaFact]
    public async Task The_window_makes_shows_and_copies_the_links()
    {
        string? copied = null;
        TimeSpan? asked = null;
        var request = new ShareLinkRequest([Entry("a.txt"), Entry("b.txt")], Expiring: true, Public: true, Skipped: 1, Lifetime: TimeSpan.FromDays(1),
            Create: (lifetime, _) =>
            {
                asked = lifetime;
                var expires = DateTimeOffset.UtcNow + lifetime;
                return Task.FromResult(new ShareLinkOutcome(
                    [new ShareLink(Entry("a.txt").Path, "https://share.test/a", expires, false), new ShareLink(Entry("b.txt").Path, "https://share.test/b", null, true)],
                    []));
            },
            Copy: text =>
            {
                copied = text;
                return Task.CompletedTask;
            });
        var dialog = _fx.Track(new ShareLinkDialog(request));
        dialog.Show();
        await SettleAsync();
        Assert.Equal(TimeSpan.FromDays(1), dialog.Lifetime); // the last choice
        dialog.ChooseLifetime(2);
        await dialog.CreateAsync();
        Assert.Equal(TimeSpan.FromDays(7), asked);
        Assert.Equal("https://share.test/a\nhttps://share.test/b", dialog.LinksText);
        Assert.Equal(dialog.LinksText, copied);
        Assert.Equal(TimeSpan.FromDays(7), dialog.Result);
        Assert.Contains("b.txt", dialog.StatusText, StringComparison.Ordinal); // organization only
        Assert.Equal(string.Empty, dialog.ErrorText);
    }

    [AvaloniaFact]
    public async Task Failures_are_shown_and_nothing_is_copied_without_links()
    {
        var copies = 0;
        var request = new ShareLinkRequest([Entry("a.txt")], Expiring: false, Public: true, Skipped: 0, Lifetime: TimeSpan.FromDays(1),
            Create: (_, _) => Task.FromResult(new ShareLinkOutcome([], [(Entry("a.txt"), "403 publishOutNotPermitted")])),
            Copy: _ =>
            {
                copies++;
                return Task.CompletedTask;
            });
        var dialog = _fx.Track(new ShareLinkDialog(request));
        dialog.Show();
        await SettleAsync();
        await dialog.CreateAsync();
        Assert.Contains("publishOutNotPermitted", dialog.ErrorText, StringComparison.Ordinal);
        Assert.Equal(0, copies);
        Assert.Null(dialog.Result);
    }

    [AvaloniaFact]
    public async Task The_command_leaves_out_folders_and_remembers_the_lifetime()
    {
        var provider = new SharingProvider();
        provider.Inner.Add("/", "bucket", isDirectory: true);
        provider.Inner.Add("/bucket", "a.txt", size: 3);
        provider.Inner.Add("/bucket", "broken.txt", size: 3);
        provider.Inner.Add("/bucket", "sub", isDirectory: true);
        var (_, vm) = await _fx.OpenAsync(provider);
        await vm.Left.NavigateAsync(VfsPath.Create("mem", "host", "/bucket"));
        foreach (var item in vm.Left.Items.Where(i => i.FullName != ".."))
        {
            item.IsMarked = true;
        }
        ShareLinkOutcome? outcome = null;
        _fx.Dialogs.ShareLinkHandler = async request =>
        {
            outcome = await request.Create(TimeSpan.FromHours(1), CancellationToken.None);
            return TimeSpan.FromHours(1);
        };
        await vm.ExecuteAsync("nc_CopyShareLink");

        var request = _fx.Dialogs.LastShareLink!;
        Assert.Equal(["a.txt", "broken.txt"], request.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1, request.Skipped); // the folder
        Assert.True(request.Expiring);
        Assert.False(request.Public);
        Assert.Equal("https://share.test/a.txt", Assert.Single(outcome!.Links).Url);
        Assert.Contains("the service said no", Assert.Single(outcome.Failures).Error, StringComparison.Ordinal);
        Assert.Equal(1, vm.Settings.ShareLinkLifetimeHours);
    }

    [AvaloniaFact]
    public async Task On_a_local_disk_the_command_says_there_are_no_links()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName != "..");
        await vm.ExecuteAsync("nc_CopyShareLink");
        Assert.Null(_fx.Dialogs.LastShareLink);
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Google Drive", StringComparison.Ordinal));
    }
}
