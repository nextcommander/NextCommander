using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using NextCommander.App.Views;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Tools > Disk cleanup (user's request, 7 December 2026) over made-up folders, never the computer's own.</summary>
public sealed class DiskCleanupTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private string Home => Path.Combine(_fx.Root, "home");

    private CleanupEnvironment Environment() => new()
    {
        Os = CleanupOs.Linux,
        Home = Home,
        Temp = Path.Combine(_fx.Root, "temp"),
        CacheHome = Path.Combine(Home, ".cache"),
        Protected = [Home],
        IsRunning = _ => false,
        SystemRoot = Path.Combine(_fx.Root, "system"),
        FindProgram = _ => null,
    };

    private string Write(string relative, int bytes)
    {
        // the system's own separator: the cleanup reports full paths as the system spells them ("\" on Windows)
        var path = Path.Combine(Home, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTime(path, DateTime.Now.AddDays(-3));
        return path;
    }

    /// <summary>A trash that keeps what it gets in a folder of the test.</summary>
    private sealed class FolderTrash(string folder) : ITrashService
    {
        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, Path.GetFileName(nativePath));
            if (Directory.Exists(nativePath))
            {
                Directory.Move(nativePath, target);
            }
            else
            {
                File.Move(nativePath, target);
            }
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task Groups_fold_switch_together_and_the_cleaning_shows_its_progress()
    {
        Write(".cache/a/blob.bin", 3000);
        Write(".thumbs/b.bin", 2000);
        Write("Old/setup.dmg", 5000);
        var rules = new CleanupRule[]
        {
            new PathRule("cacheA", CleanupCategory.AppCache, "App caches", "x") { Roots = [Path.Combine(Home, ".cache")] },
            new PathRule("cacheB", CleanupCategory.AppCache, "Thumbnails", "x") { Roots = [Path.Combine(Home, ".thumbs")] },
            new PathRule("old", CleanupCategory.OldDownloads, "Old installers", "x") { Roots = [Path.Combine(Home, "Old")], Delete = CleanupDelete.Trash },
        };
        var progress = new List<(bool Shown, double Value)>();
        DiskCleanupView view = null!;
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        view = new DiskCleanupView(new DiskCleanupRequest(registry, Environment(), new CleanupOptions(), _ => Task.CompletedTask)
        {
            Rules = rules,
            Trash = new FolderTrash(Path.Combine(_fx.Root, "trash")),
            JobDone = _ => progress.Add((view.ProgressShown, view.ProgressValue)),
        });
        var host = _fx.Track(new Window { Content = view, Width = 900, Height = 700 });
        host.Closed += (_, _) => view.Release();
        host.Show();
        await WaitUntilAsync(() => view.Findings.Count == 3 && !view.Busy);
        await SettleAsync();

        // the groups: a switch for all their rules (on, off, in the middle), what they found, what will be deleted
        var caches = view.Groups[CleanupCategory.AppCache];
        Assert.True(caches.Switch.IsChecked);
        Assert.Equal(NextCommander.Core.Formatting.SizeFormatter.Human(5000), caches.Found.Text);
        Assert.Equal("To delete in this group: " + NextCommander.Core.Formatting.SizeFormatter.Human(5000), caches.Chosen.Text);
        view.Choose("cacheB", false);
        Assert.Null(caches.Switch.IsChecked);
        Assert.Equal("To delete in this group: " + NextCommander.Core.Formatting.SizeFormatter.Human(3000), caches.Chosen.Text);
        caches.Switch.IsChecked = true; // as a click does
        Assert.True(view.IsChosen("cacheA") && view.IsChosen("cacheB"));
        view.Groups[CleanupCategory.OldDownloads].Switch.IsChecked = true;
        Assert.True(view.IsChosen("old"));

        // the groups come folded, their header saying what is chosen; one opened stays open when the list is drawn again
        Assert.False(caches.Panel.IsOpen);
        Assert.False(view.Groups[CleanupCategory.OldDownloads].Panel.IsOpen);
        Assert.Equal(NextCommander.Core.Formatting.SizeFormatter.Human(5000) + " chosen", caches.Panel.Summary);
        view.Groups[CleanupCategory.OldDownloads].Panel.IsOpen = true;
        await view.ScanAsync();
        Assert.False(view.Groups[CleanupCategory.AppCache].Panel.IsOpen);
        Assert.True(view.Groups[CleanupCategory.OldDownloads].Panel.IsOpen);

        // Scan again is a button of its own
        var scan = view.GetLogicalDescendants().OfType<Button>().Single(b => Services.Design.Nc.TextOf(b) == "Scan again");
        Assert.DoesNotContain("ghost", scan.Classes);

        // the question wraps left of its buttons instead of running under them
        var cleaning = view.CleanAsync();
        await SettleAsync();
        var question = view.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text?.StartsWith("Clean ", StringComparison.Ordinal) == true && t.Text.Contains('?'));
        var keep = view.GetLogicalDescendants().OfType<Button>().Single(b => Services.Design.Nc.TextOf(b) == "Keep" && b.IsVisible);
        var right = question.TranslatePoint(new Avalonia.Point(question.Bounds.Width, 0), host)!.Value.X;
        var left = keep.TranslatePoint(new Avalonia.Point(0, 0), host)!.Value.X;
        Assert.True(right <= left, $"the question ends at {right}, the buttons start at {left}");
        if (System.Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            host.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "disk-cleanup-groups.png"));
        }

        // cleaning: the bar over everything chosen, the first part's share counted before the second
        view.GetLogicalDescendants().OfType<Button>().Single(b => Services.Design.Nc.TextOf(b) == "Clean" && b.Classes.Contains("stop")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await cleaning;
        Assert.Equal(2, progress.Count);
        Assert.All(progress, p => Assert.True(p.Shown));
        Assert.True(progress[1].Value > 0);
        Assert.False(view.ProgressShown); // gone afterwards
        Assert.EndsWith("freed.", view.StatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Chosen_findings_are_cleaned_the_rest_stays_and_the_freed_space_is_told()
    {
        var cache = Write(".cache/app/blob.bin", 3000);
        Write(".cache/other.dat", 1000);
        var download = Write("Old/setup.dmg", 5000);
        var rules = new CleanupRule[]
        {
            new PathRule("cache", CleanupCategory.AppCache, "App caches", "Files apps keep to start and work faster (~/.cache), thumbnails too; made again when needed.")
            {
                Roots = [Path.Combine(Home, ".cache")],
            },
            new PathRule("old", CleanupCategory.OldDownloads, "Old installers", "x")
            {
                Roots = [Path.Combine(Home, "Old")],
                Delete = CleanupDelete.Trash,
                Risk = CleanupRisk.Review,
            },
            new PathRule("empty", CleanupCategory.Logs, "Nothing here", "x") { Roots = [Path.Combine(Home, "missing")] },
        };
        var jobs = new List<FileJob>();
        var cleaned = new List<CleanupRun>();
        CleanupOptions? saved = null;
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var view = new DiskCleanupView(new DiskCleanupRequest(registry, Environment(), new CleanupOptions(), _ => Task.CompletedTask)
        {
            Rules = rules,
            Trash = new FolderTrash(Path.Combine(_fx.Root, "trash")),
            Save = options => saved = options,
            JobDone = jobs.Add,
            Cleaned = cleaned.Add,
        })
        { Confirm = false };
        Assert.Equal("Not cleaned yet.", view.LastRunText);
        var host = _fx.Track(new Window { Content = view, Width = 900, Height = 700 });
        host.Closed += (_, _) => view.Release();
        host.Show();
        await WaitUntilAsync(() => view.Findings.Count == 3 && !view.Busy);

        Assert.Equal(4000, view.Findings["cache"].Size);
        Assert.Equal(2, view.Findings["cache"].Items.Count);
        Assert.True(view.Findings["empty"].IsEmpty);
        Assert.True(view.IsChosen("cache")); // safe: on at first
        Assert.False(view.IsChosen("old")); // the user's own files: off at first
        if (System.Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            host.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "disk-cleanup.png"));
        }

        await view.CleanAsync();
        Assert.False(File.Exists(cache));
        Assert.True(Directory.Exists(Path.Combine(Home, ".cache"))); // the root stays
        Assert.True(File.Exists(download)); // not chosen
        Assert.Equal(4000, view.Freed);
        Assert.Equal(NextCommander.Core.Formatting.SizeFormatter.Human(4000) + " freed.", view.StatusText);
        var permanent = Assert.IsType<DeleteJob>(Assert.Single(jobs));
        Assert.False(permanent.UsesTrash);
        var run = Assert.Single(cleaned); // into the history of the settings
        Assert.Equal((4000L, CleanupRunKind.ByHand), (run.Freed, run.Kind));
        Assert.StartsWith("Last cleaned ", view.LastRunText, StringComparison.Ordinal);
        Assert.Contains("(by hand)", view.LastRunText, StringComparison.Ordinal);
        Assert.False(view.HistoryShown);
        view.ShowHistory(true);
        Assert.Single(view.HistoryLines);

        view.Choose("old", true);
        Assert.True(saved?.Choices["old"]); // kept for the next time
        await view.CleanAsync();
        Assert.False(File.Exists(download));
        Assert.True(File.Exists(Path.Combine(_fx.Root, "trash", "setup.dmg"))); // the user's own file: to the trash
        Assert.True(Assert.IsType<DeleteJob>(jobs[^1]).UsesTrash);
        Assert.Equal(2, view.HistoryLines.Count); // the newest first
        Assert.Contains(NextCommander.Core.Formatting.SizeFormatter.Human(5000), view.HistoryLines[0], StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Build_output_is_deleted_by_a_job_and_a_programs_rule_runs_its_program()
    {
        Write("code/app/package.json", 10);
        var modules = Path.GetDirectoryName(Write("code/app/node_modules/lib/index.js", 2000))!;
        var cleaned = 0;
        var environment = Environment() with { ProjectFolders = [Path.Combine(Home, "code")], ProjectAge = TimeSpan.FromDays(1) };
        var rules = new CleanupRule[]
        {
            new ProjectRule("dev.projects", "Build output of old projects", "x"),
            new CommandRule("dev.docker", CleanupCategory.Developer, "Docker's unused data", "x")
            {
                Measure = (env, _) => Task.FromResult(new CleanupFinding(null!, cleaned == 0 ? [new CleanupItem(string.Empty, false, 500, 0, env.Now, "Build cache")] : [])),
                Clean = (_, _, _) => { cleaned++; return Task.FromResult<IReadOnlyList<string>>([]); },
            },
        };
        var jobs = new List<FileJob>();
        var options = new CleanupOptions { Choices = { ["dev.projects"] = true, ["dev.docker"] = true } };
        var view = new DiskCleanupView(new DiskCleanupRequest(new ProviderRegistry([new LocalFileSystemProvider()]), environment, options, _ => Task.CompletedTask)
        {
            Rules = rules,
            Trash = new FolderTrash(Path.Combine(_fx.Root, "trash")),
            JobDone = jobs.Add,
        })
        { Confirm = false };
        var host = _fx.Track(new Window { Content = view, Width = 900, Height = 700 });
        host.Closed += (_, _) => view.Release();
        host.Show();
        await WaitUntilAsync(() => view.Findings.Count == 2 && !view.Busy);
        Assert.Equal(Path.GetDirectoryName(modules), Assert.Single(view.Findings["dev.projects"].Items).Path);

        await view.CleanAsync();
        Assert.False(Directory.Exists(Path.GetDirectoryName(modules))); // node_modules gone for good
        Assert.True(File.Exists(Path.Combine(Home, "code", "app", "package.json"))); // the project stays
        Assert.False(Assert.IsType<DeleteJob>(Assert.Single(jobs)).UsesTrash);
        Assert.Equal(1, cleaned);
        Assert.Equal(2500, view.Freed);
    }

    [AvaloniaFact]
    public async Task A_rule_that_could_not_measure_says_why()
    {
        var rules = new CleanupRule[]
        {
            new CommandRule("dev.docker", CleanupCategory.Developer, "Docker's unused data", "x")
            {
                Measure = (_, _) => Task.FromResult(new CleanupFinding(null!, []) { Problem = CleanupCatalog.DockerPermissionProblem }),
                Clean = (_, _, _) => throw new InvalidOperationException("Nothing is cleaned."),
            },
        };
        var options = new CleanupOptions { Choices = { ["dev.docker"] = true } };
        var view = new DiskCleanupView(new DiskCleanupRequest(new ProviderRegistry([new LocalFileSystemProvider()]), Environment(), options, _ => Task.CompletedTask)
        {
            Rules = rules,
        })
        { Confirm = false };
        var host = _fx.Track(new Window { Content = view, Width = 900, Height = 700 });
        host.Closed += (_, _) => view.Release();
        host.Show();
        await WaitUntilAsync(() => view.Findings.Count == 1 && !view.Busy);

        // the row is there with the reason, its switch cannot be turned on, and there is nothing to clean
        var texts = view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains(CleanupCatalog.DockerPermissionProblem, texts);
        Assert.DoesNotContain("Nothing to clean: no caches, temp files or logs were found.", texts);
        Assert.All(view.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsVisible), c => Assert.False(c.IsEnabled));
    }

    [AvaloniaFact]
    public async Task Items_switched_off_in_the_list_stay()
    {
        var keep = Write("Movies/keep.mov", 3000);
        var drop = Write("Movies/drop.mov", 2000);
        var rule = new PathRule("large", CleanupCategory.LargeFiles, "Large old files", "x")
        {
            Roots = [Path.Combine(Home, "Movies")],
            Delete = CleanupDelete.Trash,
            PicksItems = true,
        };
        var options = new CleanupOptions { Choices = { ["large"] = true } };
        CleanupOptions? saved = null;
        (IReadOnlyList<string> Folders, long Size)? copies = null;
        var environment = Environment() with { LargeFileSize = 1500 };
        var view = new DiskCleanupView(new DiskCleanupRequest(new ProviderRegistry([new LocalFileSystemProvider()]), environment, options, _ => Task.CompletedTask)
        {
            Rules = [rule],
            Trash = new FolderTrash(Path.Combine(_fx.Root, "trash")),
            Save = o => saved = o,
            FindCopies = (folders, size) => copies = (folders, size),
        })
        { Confirm = false };
        var host = _fx.Track(new Window { Content = view, Width = 900, Height = 700 });
        host.Closed += (_, _) => view.Release();
        host.Show();
        await WaitUntilAsync(() => view.Findings.Count == 1 && !view.Busy);

        view.Leave(keep, true);
        Assert.Equal([keep], saved?.LeftItems); // kept for the next time
        var again = new DiskCleanupView(new DiskCleanupRequest(new ProviderRegistry([new LocalFileSystemProvider()]), environment, saved!, _ => Task.CompletedTask) { Rules = [rule] });
        Assert.True(again.IsLeft(keep));

        // the large files' copies: Duplicate files over the home folder from their size
        view.Choose("large", true);
        var open = view.GetLogicalDescendants().OfType<Button>().First(b => b.Content is "Show the files");
        open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var look = view.GetLogicalDescendants().OfType<Button>().First(b => b.Content is "Look for copies");
        look.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.NotNull(copies);
        Assert.Equal([Home], copies.Value.Folders);
        Assert.Equal(1500, copies.Value.Size);

        await view.CleanAsync();
        Assert.True(File.Exists(keep));
        Assert.False(File.Exists(drop));
        Assert.True(File.Exists(Path.Combine(_fx.Root, "trash", "drop.mov")));
        Assert.Equal(2000, view.Freed); // what was left is not counted as freed
    }

    [AvaloniaFact]
    public async Task The_systems_rules_go_to_the_elevated_helper_by_their_ids()
    {
        var cache = Write(".cache/app/blob.bin", 3000);
        var log = Path.Combine(_fx.Root, "system", "var", "log", "syslog.1");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllBytes(log, new byte[700]);
        var asked = new List<IReadOnlyList<string>>();
        IReadOnlyList<string>? answer = null; // the user says no to the system's question
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var view = new DiskCleanupView(new DiskCleanupRequest(registry, Environment(), new CleanupOptions(), _ => Task.CompletedTask)
        {
            Elevate = ids =>
            {
                asked.Add(ids);
                return Task.FromResult(answer);
            },
        })
        { Confirm = false };
        var host = _fx.Track(new Window { Content = view, Width = 900, Height = 700 });
        host.Closed += (_, _) => view.Release();
        host.Show();
        await WaitUntilAsync(() => view.Findings.ContainsKey("linux.rotatedlogs") && !view.Busy);
        Assert.Equal(CleanupScope.System, view.Findings["linux.rotatedlogs"].Rule.Scope);
        Assert.Equal(700, view.Findings["linux.rotatedlogs"].Size);
        Assert.True(view.IsChosen("linux.rotatedlogs"));

        await view.CleanAsync();
        Assert.Equal(["linux.rotatedlogs"], Assert.Single(asked));
        Assert.False(File.Exists(cache)); // the user's own part is done anyway
        Assert.True(File.Exists(log));
        Assert.Contains("Administrator rights were not given", view.StatusText, StringComparison.Ordinal);
        Assert.Equal(3000, view.Freed);

        answer = ["/var/log/syslog.1: busy"];
        await view.CleanAsync();
        Assert.Equal(2, asked.Count);
        Assert.Contains("1 item could not be removed.", view.StatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task It_opens_in_the_other_panel_and_esc_closes_it()
    {
        var (w, vm) = await _fx.OpenAsync();
        Write(".cache/x/y.bin", 10);
        vm.CleanupEnvironmentOverride = Environment;
        await vm.ExecuteAsync("nc_DiskCleanup");
        Assert.IsType<DiskCleanupRequest>(vm.PanelTool);
        Assert.Same(vm.RightSide, vm.PanelToolSide);
        var view = Assert.IsType<DiskCleanupView>(w.PanelTool);
        Assert.True(w.PanelToolHost.IsVisible);
        await WaitUntilAsync(() => view.Findings.ContainsKey("linux.cache") && !view.Busy);
        Assert.Equal(10, view.Findings["linux.cache"].Size);

        w.MaximizeTool();
        Assert.Same(view, w.ToolPage);
        Assert.Equal(WorkspacePage.Tool, w.CurrentPage);
        w.RestoreTool();
        Assert.Same(view, w.PanelTool);

        view.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = view });
        Assert.Null(vm.PanelTool);
        Assert.False(w.PanelToolHost.IsVisible);
        Assert.True(File.Exists(Path.Combine(Home, ".cache", "x", "y.bin"))); // nothing cleaned without Clean
    }

    [AvaloniaFact]
    public async Task It_cleans_by_itself_and_says_when_the_disk_is_nearly_full()
    {
        var (w, vm) = await _fx.OpenAsync();
        var cache = Write(".cache/x/y.bin", 4000);
        vm.CleanupEnvironmentOverride = Environment;
        (long, long)? space = (1000, 500);
        vm.CleanupDriveSpaceOverride = () => space;
        var options = vm.Settings.DiskCleanup;
        options.Schedule = CleanupSchedule.Daily;
        options.LastAutoClean = null;
        options.WarnWhenFull = true;
        options.WarnPercent = 90;

        await vm.LookAtCleanupAsync(CancellationToken.None);
        Assert.False(File.Exists(cache)); // a cache: cleaned without a question
        Assert.NotNull(options.LastAutoClean);
        Assert.Equal(CleanupRunKind.ByItself, options.History[^1].Kind);
        Assert.Contains("Disk cleanup freed", vm.Notice?.Text, StringComparison.Ordinal);
        Assert.True(w.NoticeHost.IsVisible);
        var close = w.NoticeContent!.GetLogicalDescendants().OfType<Button>().First(b => b.Content is "×");
        close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Null(vm.Notice);
        Assert.False(w.NoticeHost.IsVisible);

        Write(".cache/x/z.bin", 10);
        space = (1000, 50);
        await vm.LookAtCleanupAsync(CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(Home, ".cache", "x", "z.bin"))); // not due again the same day
        Assert.Contains("95% full", vm.Notice?.Text, StringComparison.Ordinal);
        await vm.RunNoticeAsync();
        Assert.Null(vm.Notice);
        Assert.IsType<DiskCleanupRequest>(vm.PanelTool); // the strip's button opens the disk cleanup

        await vm.LookAtCleanupAsync(CancellationToken.None);
        Assert.Null(vm.Notice); // said once until it is under the limit again
        space = (1000, 500);
        await vm.LookAtCleanupAsync(CancellationToken.None);
        space = (1000, 50);
        await vm.LookAtCleanupAsync(CancellationToken.None);
        Assert.NotNull(vm.Notice);
    }
}
