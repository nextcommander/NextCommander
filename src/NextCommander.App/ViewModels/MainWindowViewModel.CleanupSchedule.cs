using CommunityToolkit.Mvvm.ComponentModel;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Formatting;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>A strip in the main window: a text, maybe a button running a command, a × to close it.</summary>
public sealed record NoticeMessage(string Text, string? ActionText = null, string? Command = null)
{
    /// <summary>A second button (the settings sync's Keep mine).</summary>
    public string? SecondText { get; init; }

    public string? SecondCommand { get; init; }
}

/// <summary>
/// The disk cleanup by itself (user's request, 7 December 2026): while the program runs, the safe rules are cleaned on
/// the schedule of the settings (a missed time is caught up after the start), and a strip says when the home folder's
/// disk is nearly full; both through <see cref="Notice"/>.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private CancellationTokenSource? _cleanupCts;
    private string? _cleanupConfiguration;
    private bool _warnedFull;

    /// <summary>The strip shown above the command line; null: none.</summary>
    [ObservableProperty]
    private NoticeMessage? _notice;

    /// <summary>How long after the start (or a change of the settings) the first look begins (tests: zero).</summary>
    public TimeSpan CleanupStartDelay { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>The pause between two looks.</summary>
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>The running loop (tests wait for it).</summary>
    public Task? CleanupScheduling { get; private set; }

    /// <summary>Tests: the size and free space of the home folder's disk instead of the real one.</summary>
    internal Func<(long Total, long Free)?>? CleanupDriveSpaceOverride { get; set; }

    /// <summary>Starts, restarts or stops the loop as the settings say.</summary>
    public void ApplyCleanupSchedule()
    {
        var options = _settings.DiskCleanup;
        if (options.FreedWhileClosed > 0)
        {
            Notice = new NoticeMessage(Format("While the program was closed, disk cleanup freed {0}.", SizeFormatter.Human(options.FreedWhileClosed)),
                L.T("Disk cleanup..."), "nc_DiskCleanup");
            options.FreedWhileClosed = 0;
            SaveSettings();
        }
        ApplyCleanupTask(options);
        var configuration = options.Schedule != CleanupSchedule.Off || options.WarnWhenFull
            ? $"{options.Schedule}#{options.WarnWhenFull}#{options.WarnPercent}"
            : null;
        if (configuration == _cleanupConfiguration)
        {
            return;
        }
        _cleanupConfiguration = configuration;
        _cleanupCts?.Cancel();
        _cleanupCts = null;
        _warnedFull = false;
        if (configuration is null)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _cleanupCts = cts;
        CleanupScheduling = CleanupLoopAsync(cts.Token);
    }

    /// <summary>Tests: puts the system task in place or takes it away instead of <see cref="Services.CleanupWhileClosed.Register"/>.</summary>
    internal Func<bool, bool>? CleanupTaskOverride { get; set; }

    /// <summary>The running change of the system task (tests wait for it).</summary>
    public Task? CleanupTaskChange { get; private set; }

    /// <summary>The system task of the cleaning while the program is closed, as the settings say (in the background).</summary>
    private void ApplyCleanupTask(CleanupOptions options)
    {
        var on = options.WhileClosed && options.Schedule != CleanupSchedule.Off;
        var command = on ? Services.CleanupWhileClosed.Command() is { } parts ? $"{CleanupTask.Format}: {string.Join(' ', parts)}" : null : null;
        if ((command == options.TaskCommand && !(on && CleanupTask.NeedsRenewal(options.TaskEnds, DateTime.Now))) || (on && command is null))
        {
            return; // in place (and not near its end)
        }
        var register = CleanupTaskOverride ?? Services.CleanupWhileClosed.Register;
        var ends = on ? Services.CleanupWhileClosed.EndOfNewTask(DateTime.Now) : null;
        CleanupTaskChange = Task.Run(() => register(on)).ContinueWith(t =>
        {
            if (t.Result)
            {
                options.TaskCommand = command;
                options.TaskEnds = ends;
                SaveSettings();
            }
            else
            {
                Notice = new NoticeMessage(L.T("The system task of the disk cleanup could not be set up: it cleans only while the program runs."));
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Stops the loop (on exit).</summary>
    public void StopCleanupSchedule()
    {
        _cleanupCts?.Cancel();
        _cleanupCts = null;
        _cleanupConfiguration = null;
    }

    private async Task CleanupLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(CleanupStartDelay, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                await LookAtCleanupAsync(cancellationToken);
                await Task.Delay(CleanupInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>One look: the cleaning when it is due, then the disk's fullness.</summary>
    internal async Task LookAtCleanupAsync(CancellationToken cancellationToken)
    {
        var options = _settings.DiskCleanup;
        if (CleanupAuto.IsDue(options.Schedule, options.LastAutoClean, DateTime.Now))
        {
            var environment = CleanupEnvironmentNow();
            var rules = CleanupAuto.Rules(CleanupCatalog.For(environment), options);
            long freed = 0;
            try
            {
                freed = await Task.Run(() => CleanupAuto.RunAsync(rules, environment, cancellationToken), cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                Serilog.Log.Warning(ex, "Disk cleanup by itself");
            }
            options.LastAutoClean = DateTime.Now;
            options.AddRun(new CleanupRun(DateTime.Now, freed, CleanupRunKind.ByItself));
            SaveSettings();
            Serilog.Log.Information("Disk cleanup by itself: {Rules} rules, {Freed} bytes freed", rules.Count, freed);
            if (freed > 0)
            {
                Notice = new NoticeMessage(Format("Disk cleanup freed {0} (caches and temp files).", SizeFormatter.Human(freed)), L.T("Disk cleanup..."), "nc_DiskCleanup");
            }
        }
        if (options.WarnWhenFull && DriveSpace() is { } space && CleanupAuto.FullPercent(space.Total, space.Free) is { } full)
        {
            if (full >= options.WarnPercent && !_warnedFull)
            {
                _warnedFull = true; // once until it is under the limit again
                Notice = new NoticeMessage(Format("The disk is {0}% full: {1} free.", full, SizeFormatter.Human(space.Free)), L.T("Disk cleanup..."), "nc_DiskCleanup");
            }
            else if (full < options.WarnPercent)
            {
                _warnedFull = false;
            }
        }
    }

    /// <summary>The size and free space of the home folder's disk.</summary>
    private (long Total, long Free)? DriveSpace()
    {
        if (CleanupDriveSpaceOverride is { } fake)
        {
            return fake();
        }
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? "/");
            return drive.IsReady ? (drive.TotalSize, drive.AvailableFreeSpace) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The strip's button: its command, then the strip goes.</summary>
    public async Task RunNoticeAsync(bool second = false)
    {
        var command = second ? Notice?.SecondCommand : Notice?.Command;
        Notice = null;
        if (command is not null)
        {
            await ExecuteAsync(command);
        }
    }

#pragma warning disable CA1863 // one translated pattern per call
    private static string Format(string pattern, params object[] values) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, L.T(pattern), values);
#pragma warning restore CA1863
}
