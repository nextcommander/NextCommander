using NextCommander.App.Views.Tools;

namespace NextCommander.App.Views;

/// <summary>The backups window (nc_Backups): opened over the main window, shown again whenever a job changes or runs.</summary>
public partial class MainWindow
{
    private BackupsWindow? _backupsWindow;

    /// <summary>The backups window was opened (tests; it is shown without waiting when set).</summary>
    internal static Action<BackupsWindow>? BackupsOpened { get; set; }

    private void WireBackups()
    {
        _vm!.BackupsRequested += async (_, _) => await ShowBackupsAsync();
        _vm.BackupsChanged += (_, _) => _backupsWindow?.Refresh();
    }

    /// <summary>Opens the backups window (or brings the open one forward).</summary>
    internal async Task ShowBackupsAsync()
    {
        if (_vm is not { } vm)
        {
            return;
        }
        if (_backupsWindow is not null)
        {
            _backupsWindow.Activate();
            return;
        }
        var window = new BackupsWindow(new BackupsRequest(
            () => vm.BackupJobs,
            vm.NextBackupRun,
            vm.IsBackupRunning,
            job => vm.RunBackupAsync(job, scheduled: false),
            vm.SaveBackupJob,
            vm.DeleteBackupJob,
            vm.PickBackupFolderAsync));
        _backupsWindow = window;
        window.Closed += (_, _) => _backupsWindow = null;
        if (BackupsOpened is { } opened)
        {
            opened(window);
            return;
        }
        await window.ShowDialog(this);
    }
}
