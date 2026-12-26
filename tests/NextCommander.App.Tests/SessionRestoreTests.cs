using System.Text.Json;
using Avalonia.Headless.XUnit;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>The crash session restore (user's request, 19 December 2026).</summary>
public sealed class SessionRestoreTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private readonly string _settings = Path.Combine(Path.GetTempPath(), "nc-session-" + Guid.NewGuid().ToString("N")[..8]);

    public SessionRestoreTests() => Directory.CreateDirectory(_settings);

    public void Dispose()
    {
        _fx.Dispose();
        try
        {
            Directory.Delete(_settings, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string SessionFile => Path.Combine(_settings, SessionGuard.FileName);

    [AvaloniaFact]
    public async Task A_session_left_by_a_crash_is_offered_and_its_tabs_and_copies_come_back()
    {
        var (_, vm) = await _fx.OpenAsync();
        // the session of the program that crashed: two tabs on the left, a copy that ended and one whose file is gone
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await vm.ExecuteAsync("nc_OpenNewTab");
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        var crashed = new SessionSnapshot
        {
            ProcessId = 1,
            Tabs = vm.CaptureWorkspace("session"),
            Jobs =
            [
                new SessionJob { Sources = [VfsPath.Local(_fx.L("a.txt")).ToString()], Target = VfsPath.Local(_fx.R()).ToString() },
                new SessionJob { Sources = [VfsPath.Local(_fx.L("gone.txt")).ToString()], Target = VfsPath.Local(_fx.R()).ToString(), Move = true },
            ],
        };
        Assert.Equal(2, crashed.Tabs.Left.Count);
        File.WriteAllText(SessionFile, JsonSerializer.Serialize(crashed, SettingsStore.JsonOptions));
        await vm.ExecuteAsync("nc_CloseCurrentTab");
        Assert.Single(vm.LeftSide.Tabs);

        vm.StartSession(_settings, _ => false);
        Assert.NotNull(vm.CrashedSession);
        vm.OfferSessionRestore();
        Assert.Equal("nc_RestoreSession", vm.Notice?.Command);
        Assert.Equal("nc_DismissSession", vm.Notice?.SecondCommand);
        Assert.Contains("2 unfinished jobs", vm.Notice!.Text, StringComparison.Ordinal);
        // the file is this program's now
        Assert.Contains($"\"ProcessId\": {Environment.ProcessId}", File.ReadAllText(SessionFile), StringComparison.Ordinal);

        await vm.ExecuteAsync("nc_RestoreSession");
        Assert.Null(vm.Notice);
        Assert.Null(vm.CrashedSession);
        Assert.Equal(2, vm.LeftSide.Tabs.Count);
        await UiFixture.WaitUntilAsync(() => File.Exists(_fx.R("a.txt")));
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("1 of the 2 unfinished jobs were queued again", StringComparison.Ordinal));

        // a clean exit leaves nothing to offer
        vm.EndSession();
        Assert.False(File.Exists(SessionFile));
    }

    [AvaloniaFact]
    public async Task A_dismissed_session_is_forgotten_and_a_running_one_is_left_alone()
    {
        var (_, vm) = await _fx.OpenAsync();
        var crashed = new SessionSnapshot { ProcessId = 1, Tabs = vm.CaptureWorkspace("session") };
        File.WriteAllText(SessionFile, JsonSerializer.Serialize(crashed, SettingsStore.JsonOptions));

        // another copy of the program still running keeps its file
        vm.StartSession(_settings, pid => pid == 1);
        Assert.Null(vm.CrashedSession);
        Assert.Contains("\"ProcessId\": 1", File.ReadAllText(SessionFile), StringComparison.Ordinal);
        vm.EndSession();
        Assert.True(File.Exists(SessionFile));

        var second = vm; // the next start
        second.StartSession(_settings, _ => false);
        second.OfferSessionRestore();
        Assert.NotNull(second.Notice);
        await second.ExecuteAsync("nc_DismissSession");
        Assert.Null(second.Notice);
        Assert.Null(second.CrashedSession);
        second.EndSession();
        Assert.False(File.Exists(SessionFile));
    }

    [AvaloniaFact]
    public async Task Transfers_left_by_a_normal_exit_are_offered_and_continue()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.StartSession(_settings, _ => false);
        Assert.Null(vm.CrashedSession);

        // a copy still waiting in the queue when the program closes
        vm.Jobs.PauseQueue();
        var local = new NextCommander.Vfs.Local.LocalFileSystemProvider();
        var source = await local.GetEntryAsync(VfsPath.Local(_fx.L("a.txt")), CancellationToken.None);
        var waiting = new NextCommander.Core.Operations.CopyMoveJob(new ProviderRegistry([local]), [source!], VfsPath.Local(_fx.R()), move: false,
            new NextCommander.Core.Operations.CopyOptions()) { Priority = NextCommander.Core.Operations.JobPriority.High };
        vm.Jobs.Enqueue(waiting);
        vm.EndSession();
        Assert.True(File.Exists(SessionFile));
        vm.Jobs.Remove(waiting);
        vm.Jobs.ResumeQueue();
        var tabs = vm.LeftSide.Tabs.Count;

        // the next start: the strip offers to continue them
        vm.StartSession(_settings, _ => true);
        Assert.True(vm.CrashedSession?.CleanExit);
        vm.OfferSessionRestore();
        Assert.Equal("1 transfer was not finished when NextCommander closed. Continue it?", vm.Notice?.Text);
        Assert.Equal("Continue", vm.Notice?.ActionText);
        Assert.Equal("Discard", vm.Notice?.SecondText);
        Assert.Equal("nc_RestoreSession", vm.Notice?.Command);

        await vm.ExecuteAsync("nc_RestoreSession");
        Assert.Null(vm.Notice);
        Assert.Equal(tabs, vm.LeftSide.Tabs.Count); // the tabs came with the settings
        await UiFixture.WaitUntilAsync(() => File.Exists(_fx.R("a.txt")) && vm.Jobs.ActiveJobs.Count == 0);
        vm.EndSession();
        Assert.False(File.Exists(SessionFile));
    }
    /// <summary>A Recycle Bin in a folder of the test.</summary>
    private sealed class FolderTrash(string folder) : ITrashService
    {
        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Path.GetFileName(nativePath)));
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task Packing_and_deleting_come_back_too_and_passwords_are_asked_again()
    {
        // user's request, 20 December 2026: every job kind is kept, not only copies and moves
        var (_, vm) = await _fx.OpenAsync();
        var trash = Path.Combine(_fx.Root, "trash");
        vm.TrashOverride = new FolderTrash(trash);
        File.WriteAllText(_fx.L("pack-me.txt"), "packed");
        File.WriteAllText(_fx.L("to-trash.txt"), "x");
        File.WriteAllText(_fx.L("for-good.txt"), "x");
        vm.StartSession(_settings, _ => false);

        var local = new NextCommander.Vfs.Local.LocalFileSystemProvider();
        var registry = new ProviderRegistry([local]);
        async Task<VfsEntry> Entry(string name) => (await local.GetEntryAsync(VfsPath.Local(_fx.L(name)), CancellationToken.None))!;
        vm.Jobs.PauseQueue();
        var pack = new NextCommander.Vfs.Archive.PackJob(registry, [await Entry("pack-me.txt")], VfsPath.Local(_fx.R("secret.zip")),
            new NextCommander.Vfs.Archive.PackOptions { Password = "s3cret-pw" });
        var toTrash = new NextCommander.Core.Operations.DeleteJob(registry, [await Entry("to-trash.txt")], vm.TrashOverride);
        var forGood = new NextCommander.Core.Operations.DeleteJob(registry, [await Entry("for-good.txt")], null);
        foreach (var job in new NextCommander.Core.Operations.FileJob[] { pack, toTrash, forGood })
        {
            vm.Jobs.Enqueue(job);
        }
        vm.EndSession();
        var written = File.ReadAllText(SessionFile);
        Assert.Contains("\"pack\"", written, StringComparison.Ordinal);
        Assert.Contains("\"delete\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cret-pw", written, StringComparison.Ordinal); // never kept
        foreach (var job in new NextCommander.Core.Operations.FileJob[] { pack, toTrash, forGood })
        {
            vm.Jobs.Remove(job);
        }
        vm.Jobs.ResumeQueue();

        vm.StartSession(_settings, _ => true);
        Assert.Equal(3, vm.CrashedSession?.Jobs.Count);
        _fx.Dialogs.Passwords.Enqueue("s3cret-pw");
        _fx.Dialogs.ConfirmAnswer = true;
        await vm.ExecuteAsync("nc_RestoreSession");
        Assert.Contains(_fx.Dialogs.ConfirmMessages, m => m.Contains("Delete for good again?", StringComparison.Ordinal));
        await UiFixture.WaitUntilAsync(() => File.Exists(_fx.R("secret.zip")) && !File.Exists(_fx.L("to-trash.txt")) && !File.Exists(_fx.L("for-good.txt"))
            && vm.Jobs.ActiveJobs.Count == 0, 15000);
        Assert.True(File.Exists(_fx.R("secret.zip")));
        Assert.True(File.Exists(Path.Combine(trash, "to-trash.txt"))); // to the trash, as before
        Assert.False(File.Exists(_fx.L("for-good.txt")));
        Assert.Empty(_fx.Dialogs.Passwords);
        vm.EndSession();
    }
    [AvaloniaFact]
    public async Task Every_kept_kind_is_made_again_from_the_session_file()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        var local = new NextCommander.Vfs.Local.LocalFileSystemProvider();
        var registry = new ProviderRegistry([local]);
        var file = (await local.GetEntryAsync(VfsPath.Local(_fx.L("a.txt")), CancellationToken.None))!;
        File.WriteAllBytes(_fx.L("doc.pdf"), NextCommander.Tests.Shared.TestDocuments.Pdf(2));
        var target = VfsPath.Local(_fx.R());
        NextCommander.Core.Operations.FileJob[] jobs =
        [
            new NextCommander.Core.Operations.SecureDeleteJob([file], 3),
            new NextCommander.Core.Operations.PermissionsJob(registry, [file], new PermissionChange { Recursive = true, Set = UnixFileMode.UserRead }),
            new NextCommander.Core.Operations.ChangeAttributesJob(registry, [file], new NextCommander.Core.Operations.AttributeChange(EntryAttributes.ReadOnly, 0, null, false)),
            new NextCommander.Core.Operations.HttpDownloadJob(registry, [new Uri("https://example.com/a.zip")], target),
            new NextCommander.Core.Tools.CreateChecksumsJob(registry, [file], NextCommander.Core.Tools.ChecksumKind.Sha256, null),
            new NextCommander.Core.Tools.EncodeJob(registry, [file], target, null),
            new NextCommander.Core.Tools.SplitJob(registry, file, 1024, target),
            new NextCommander.Vfs.Archive.TestArchivesJob(registry, [VfsPath.Local(_fx.L("a.txt"))]),
            new NextCommander.Core.Documents.PdfJob(NextCommander.Core.Documents.PdfOperation.Rotate, [_fx.L("doc.pdf")], null) { Pages = "2", QuarterTurns = 2 },
            NextCommander.Core.Rename.MultiRenameJob.Restored(registry, [(VfsPath.Local(_fx.L("a.txt")), VfsPath.Local(_fx.L("renamed.txt")))]),
            new NextCommander.Core.Documents.PersonalDataJob([_fx.L("doc.pdf")], NextCommander.Core.Documents.PersonalDataScope.Everything, null),
        ];
        foreach (var job in jobs)
        {
            var kept = ViewModels.MainWindowViewModel.DescribeJob(job);
            Assert.NotNull(kept);
            var json = JsonSerializer.Serialize(kept, SettingsStore.JsonOptions);
            var read = JsonSerializer.Deserialize<SessionJob>(json, SettingsStore.JsonOptions)!;
            var rebuilt = await vm.RebuildJobAsync(read);
            Assert.True(rebuilt is not null, read.Kind);
            Assert.Equal(job.GetType(), rebuilt!.Value.Job.GetType());
        }
        var pdf = (NextCommander.Core.Documents.PdfJob)(await vm.RebuildJobAsync(ViewModels.MainWindowViewModel.DescribeJob(jobs[8])!))!.Value.Job;
        Assert.Equal(("2", 2), (pdf.Pages, pdf.QuarterTurns));
        var personal = (NextCommander.Core.Documents.PersonalDataJob)(await vm.RebuildJobAsync(ViewModels.MainWindowViewModel.DescribeJob(jobs[^1])!))!.Value.Job;
        Assert.Equal(NextCommander.Core.Documents.PersonalDataScope.Everything, personal.Scope);
        Assert.Equal([_fx.L("doc.pdf")], personal.Sources);
    }

    [AvaloniaFact]
    public async Task Pictures_keep_their_description_and_music_tags_are_kept()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        var local = new NextCommander.Vfs.Local.LocalFileSystemProvider();
        var registry = new ProviderRegistry([local]);
        var file = (await local.GetEntryAsync(VfsPath.Local(_fx.L("a.txt")), CancellationToken.None))!;
        async Task<T> RoundTrip<T>(NextCommander.Core.Operations.FileJob job) where T : NextCommander.Core.Operations.FileJob
        {
            var json = JsonSerializer.Serialize(ViewModels.MainWindowViewModel.DescribeJob(job)!, SettingsStore.JsonOptions);
            var rebuilt = await vm.RebuildJobAsync(JsonSerializer.Deserialize<SessionJob>(json, SettingsStore.JsonOptions)!);
            return Assert.IsType<T>(rebuilt!.Value.Job);
        }

        var options = new NextCommander.Core.Imaging.PictureOptions { Description = "Summer", DateShiftMinutes = 90 };
        var picture = await RoundTrip<NextCommander.App.Services.Pictures.PictureJob>(
            new NextCommander.App.Services.Pictures.PictureJob(registry, [file], options, VfsPath.Local(_fx.R()), null));
        Assert.Equal(("Summer", 90), (picture.Options.Description, picture.Options.DateShiftMinutes));

        var change = new NextCommander.Columns.MusicTagChange().With(NextCommander.Columns.MusicTagField.Artist, "Barış")
            .WithPictures([NextCommander.Columns.MusicPicture.Cover([1, 2, 3], "cover.png")]);
        var music = await RoundTrip<NextCommander.Columns.MusicTagJob>(
            new NextCommander.Columns.MusicTagJob(registry, [new NextCommander.Columns.MusicTagEdit(file.Path, change)]));
        var edit = Assert.Single(music.Edits);
        Assert.Equal("Barış", edit.Change.Fields[NextCommander.Columns.MusicTagField.Artist]);
        Assert.Equal([1, 2, 3], Assert.Single(edit.Change.Pictures!).Data);
    }
}
