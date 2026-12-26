using Avalonia;

namespace NextCommander.App;

internal static class Program
{
    /// <summary>Held while this process is the primary instance (named per user and settings folder).</summary>
    private static Mutex? s_primary;

    /// <summary>Pipe this process listens on as the primary instance (null: single instance off or not primary).</summary>
    public static string? PrimaryPipe { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrashLog(e.ExceptionObject as Exception);
        if (args.Length >= 2 && args[0] == Vfs.Remote.Rsync.RsyncBridge.Switch)
        {
            // the remote shell of a delta copy (rsync over the program's SSH session): no window, no single-instance lock
            Environment.ExitCode = Vfs.Remote.Rsync.RsyncBridge.Run(args[1], args[2..]);
            return;
        }
        if (args.Length == 1 && args[0] == Core.Cleanup.CleanupTask.Switch)
        {
            // the system task of the disk cleanup while the program is closed: no window, no single-instance lock
            Environment.ExitCode = Services.CleanupWhileClosed.Run();
            return;
        }
        if (args.Length == 1 && args[0] == Core.Config.ProgramTask.Backup.Switch)
        {
            // the system task of the backup jobs while the program is closed: no window, no single-instance lock
            Environment.ExitCode = Services.BackupWhileClosed.Run();
            return;
        }
        if (args.Length == 4 && args[0] == Services.Elevation.Switch)
        {
            // started with administrator rights for one operation: no window, no single-instance lock
            Environment.ExitCode = Services.Elevation.Serve(args[1], args[2], args[3]);
            return;
        }
        args = Services.AppRestart.WaitForPrevious(args); // started again by the previous process (imported settings)
        // a drive's root from Explorer arrives as C:" (before it is made a full path for a running instance)
        args = [.. args.Select(ViewModels.MainWindowViewModel.CleanPathArgument)];
        if (ForwardToRunningInstance(args))
        {
            return;
        }
        try
        {
            var wayland = Services.LinuxBackend.Wanted(() => new Core.Config.SettingsStore().PeekUseWayland());
            Services.LinuxBackend.Apply(BuildAvaloniaApp(), wayland).StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            WriteCrashLog(ex);
            throw;
        }
        finally
        {
            ReleasePrimary();
        }
    }

    /// <summary>
    /// Gives up being the primary instance: a start from now on opens its own window instead of waiting for this one.
    /// Called when the main window has closed, before the slower clean-up of the exit (user's report, 30 November 2026:
    /// a process still saving its file index held the lock, and the next start waited up to 10 s for it to answer).
    /// On the thread that took the mutex (the UI thread is the main thread).
    /// </summary>
    internal static void ReleasePrimary()
    {
        if (s_primary is not { } primary)
        {
            return;
        }
        s_primary = null;
        try
        {
            if (PrimaryPipe is not null)
            {
                primary.ReleaseMutex();
            }
        }
        catch (ApplicationException)
        {
            // not owned by this thread: the mutex goes with the process
        }
        primary.Dispose();
    }

    /// <summary>
    /// Single instance (setting "SingleInstance"): the first start owns a named mutex and listens on a pipe right
    /// away; a later start hands its arguments over the pipe (waiting a little while the first one is still starting).
    /// </summary>
    private static bool ForwardToRunningInstance(string[] args)
    {
        try
        {
            var store = new Core.Config.SettingsStore();
            if (args.Length > 0 && args[0] == "--find")
            {
                return false; // the separate find process runs on its own (and sends results to the main window)
            }
            if (!store.PeekSingleInstance()) // only this setting: the whole file is read once, when the program starts
            {
                return false;
            }
            var name = Services.SingleInstance.PipeName(store.Directory);
            var mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
            s_primary = mutex;
            if (createdNew)
            {
                PrimaryPipe = name;
                return false;
            }
            // Another instance owns it: it may still be starting, so allow its listener some time to appear. It answers
            // once its window has shown itself; without an answer this start opens its own window. It may also be
            // closing (its window gone, the listener stopped): it gives the mutex up, and this start takes over at once
            // instead of waiting for a listener that never comes (user's report, 30 November 2026).
            var until = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < until)
            {
                if (Services.SingleInstance.IsRunning(name))
                {
                    var handed = Services.SingleInstance.TrySend(name, args, timeoutMs: 2_000, answerMs: 15_000);
                    Note(handed
                        ? "Handed over to the running instance."
                        : "A running instance did not answer (no window, or its window hangs): this start opens its own window.");
                    return handed;
                }
                if (TakeOver(mutex))
                {
                    PrimaryPipe = name;
                    Note("The previous instance was closing: this start took over.");
                    return false;
                }
                Thread.Sleep(50);
            }
            Note("A running instance did not start listening: this start opens its own window.");
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    /// <summary>The mutex given up by the instance that owned it (released, or left by a process that ended).</summary>
    private static bool TakeOver(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true; // its owner ended without releasing it: owned by this thread now
        }
    }

    /// <summary>
    /// A line in &lt;settings&gt;/logs/start.log about how a start went before the program log is up (a start handed
    /// over to the running instance leaves no other trace).
    /// </summary>
    private static void Note(string text)
    {
        try
        {
            var folder = Path.Combine(new Core.Config.SettingsStore().Directory, "logs");
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "start.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {Environment.ProcessId} {text}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
    }

    /// <summary>
    /// A start that fails before the window (and the log) is up leaves its error in &lt;settings&gt;/logs/crash.log
    /// (macOS: also ~/Library/Logs/NextCommander/crash.log, shown by Console).
    /// </summary>
    private static void WriteCrashLog(Exception? ex)
    {
        var text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {Environment.OSVersion} {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
        var folders = new List<string>();
        try
        {
            folders.Add(Path.Combine(new Core.Config.SettingsStore().Directory, "logs"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        if (OperatingSystem.IsMacOS())
        {
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Logs", "NextCommander"));
        }
        foreach (var folder in folders)
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, "crash.log"), text);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    // Also used by the visual designer and headless tests.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
