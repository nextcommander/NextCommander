namespace NextCommander.App.ViewModels;

/// <summary>
/// The queue's parallel jobs (user's request, 20 December 2026): <c>AppSettings.ParallelJobs</c> jobs at a time, each on
/// devices no other running job uses (<see cref="NextCommander.Core.Operations.JobDevices"/>); the queue window's own
/// choice is kept in the setting.
/// </summary>
public partial class MainWindowViewModel
{
    private bool _queueWired;

    /// <summary>The setting into the queue (at start and after the Configuration window).</summary>
    private void ApplyQueueSettings()
    {
        if (!_queueWired)
        {
            _queueWired = true;
            _jobs.MaxParallelChanged += (_, _) => _settings.ParallelJobs = _jobs.MaxParallel;
        }
        _jobs.MaxParallel = Math.Clamp(_settings.ParallelJobs, 1, 3);
    }
}
