using System.Globalization;
using NextCommander.Core.Operations;
using NextCommander.Platform;

namespace NextCommander.App.ViewModels;

/// <summary>
/// A notification of the system when a long job ends while the window is in the background (user's request,
/// 19 December 2026): copies, moves, packing, deleting, searches run as jobs of <see cref="JobQueue"/>; one that ran at
/// least <see cref="NoticeAfter"/> and ended (not cancelled) while <see cref="WindowIsActive"/> says no is told through
/// <see cref="Notifications"/>, with its errors. <see cref="AppSettings.NotifyWhenJobsEnd"/> turns it off.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Jobs shorter than this are not told.</summary>
    internal static TimeSpan NoticeAfter { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Whether the main window is the active window (set by the window; null: it is).</summary>
    public Func<bool>? WindowIsActive { get; set; }

    private void NoticeJobEnded(FileJob job)
    {
        if (!_settings.NotifyWhenJobsEnd || job.State is JobState.Cancelled or JobState.Pending or JobState.Running or JobState.Paused)
        {
            return;
        }
        var elapsed = job.Progress.Snapshot().Elapsed;
        if (elapsed < NoticeAfter)
        {
            return;
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (WindowIsActive?.Invoke() ?? true)
            {
                return;
            }
            var time = elapsed.TotalMinutes >= 1
                ? string.Format(CultureInfo.CurrentCulture, "{0} min {1} s", (int)elapsed.TotalMinutes, elapsed.Seconds)
                : string.Format(CultureInfo.CurrentCulture, "{0} s", (int)elapsed.TotalSeconds);
            var text = job.State switch
            {
                JobState.CompletedWithErrors => string.Format(CultureInfo.CurrentCulture, "Finished in {0} with {1} errors.", time, job.Errors.Count),
                JobState.Failed => "It could not be finished.",
                _ => string.Format(CultureInfo.CurrentCulture, "Finished in {0}.", time),
            };
            Notifications.Show(Core.Localization.Localizer.T(job.Title), Core.Localization.Localizer.T(text), WindowHandle);
        });
    }
}
