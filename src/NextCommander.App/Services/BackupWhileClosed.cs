using NextCommander.Core.Backup;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Vfs.Remote;
using Serilog;

namespace NextCommander.App.Services;

/// <summary>
/// The backup jobs while the program is closed (user's request, 20 December 2026): <see cref="Run"/> is the process the
/// system task starts (<see cref="ProgramTask.Backup"/>'s <c>--backup</c>, no window); <see cref="Register"/> puts the
/// task in place or takes it away. The run builds its own file system providers (local, archives and the servers of the
/// saved connections, without plugins) whose logins use only the saved passwords and known server keys: nothing is asked,
/// a place that cannot be reached is a failed run (not tried again before the job's next time).
/// </summary>
public static class BackupWhileClosed
{
    /// <summary>
    /// The task's run: nothing while the program is open (it runs the jobs itself) or when no job wants it; else the due
    /// jobs run one after the other and their runs are written into the settings read again (other changes kept).
    /// The process's exit code.
    /// </summary>
    public static int Run(SettingsStore? store = null, ProviderRegistry? registry = null, bool? programOpen = null, Func<DateTime>? clock = null)
    {
        store ??= new SettingsStore();
        using var mark = programOpen is null ? SystemTasks.MarkTaskProcess(store) : null;
        if (programOpen ?? SystemTasks.IsProgramOpen(store))
        {
            return 0;
        }
        var settings = store.TryRead();
        if (settings is null || !BackupClosedRuns.Wanted(settings.BackupJobs))
        {
            return 0;
        }
        clock ??= () => DateTime.Now;
        // the task's end moved on while the program is there (a deleted program's task ends by itself)
        DateTime? renewed = null;
        if (settings.BackupTask.TaskCommand is not null && ProgramTask.NeedsRenewal(settings.BackupTask.TaskEnds, DateTime.Now))
        {
            var ends = SystemTasks.EndOfNewTask(DateTime.Now);
            if (Register(true))
            {
                renewed = ends;
            }
        }
        IReadOnlyList<(string Name, BackupRunRecord Record)> runs = [];
        if (BackupClosedRuns.Due(settings.BackupJobs, clock()).Count > 0)
        {
            using var log = OpenLog(store, settings);
            runs = RunDue(settings, store, registry, clock, log);
        }
        if (runs.Count == 0 && renewed is null)
        {
            return 0;
        }
        // read again: the file may have changed meanwhile (the program started and closed); a damaged one is never
        // overwritten; the read and the save together, so the cleanup's task saving at the same moment loses nothing
        return store.WithFileLock(() =>
        {
            var fresh = store.TryRead();
            if (fresh is null)
            {
                return 1;
            }
            BackupClosedRuns.Merge(fresh, runs);
            if (renewed is not null)
            {
                fresh.BackupTask.TaskEnds = renewed;
            }
            try
            {
                store.Save(fresh);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 1;
            }
            return 0;
        });
    }

    private static IReadOnlyList<(string Name, BackupRunRecord Record)> RunDue(AppSettings settings, SettingsStore store, ProviderRegistry? registry,
        Func<DateTime> clock, Serilog.ILogger log)
    {
        var own = registry is null ? Providers(settings, store.Directory) : null;
        try
        {
            var runner = new BackupRunner(registry ?? own!, job => job.RunAsync());
            var runs = BackupClosedRuns.RunDueAsync(settings.BackupJobs, clock, (job, now) => runner.RunAsync(job, now, scheduled: true))
                .GetAwaiter().GetResult();
            foreach (var (name, record) in runs)
            {
                log.Information("Backup {Name} while the program was closed: {Outcome}, {Copied} copied, {Deleted} deleted, {Bytes} bytes {Message}",
                    name, record.Outcome, record.Copied, record.Deleted, record.Bytes, record.Message ?? string.Empty);
            }
            return runs;
        }
        finally
        {
            if (own is not null)
            {
                Close(own);
            }
        }
    }

    /// <summary>The program log when it is on (the task has no window: its log is the only trace).</summary>
    private static Serilog.Core.Logger OpenLog(SettingsStore store, AppSettings settings)
    {
        var config = new Serilog.LoggerConfiguration().MinimumLevel.Information();
        if (settings.ProgramLog)
        {
            config = config.WriteTo.File(Path.Combine(store.Directory, "logs", "nextcommander-.log"), rollingInterval: Serilog.RollingInterval.Day,
                retainedFileCountLimit: 7, shared: true, formatProvider: System.Globalization.CultureInfo.InvariantCulture);
        }
        return config.CreateLogger();
    }

    /// <summary>
    /// The providers of a run without a window: local folders, archives and the servers of the saved connections, the
    /// passwords from the password store only (a master password cannot be asked), only servers whose key is known.
    /// </summary>
    internal static ProviderRegistry Providers(AppSettings settings, string settingsFolder)
    {
        var secrets = new SecretStore(settingsFolder) { MasterPasswordPrompt = _ => Task.FromResult<string?>(null) };
        var hooks = new RemoteHooks
        {
            ResolveConnection = (scheme, authority) =>
                settings.Connections.FirstOrDefault(c => c.Scheme == scheme && c.Authority == authority)?.Clone()
                ?? RemoteConnection.FromAuthority(scheme, authority),
            GetPassword = async (c, retry) => !retry && Unlocked(secrets).Contains(c.PasswordSecretId) ? await secrets.GetAsync(c.PasswordSecretId) : null,
            KnownFingerprint = c => settings.KnownHosts.GetValueOrDefault(RemoteSession.HostKey(c)),
            ConfirmFingerprint = (_, _, _, _) => Task.FromResult(false), // a new or changed key: refused, nobody to ask
            ConfirmPairing = (_, _, _, _, _) => Task.FromResult(false),
            LoadToken = async c => c.SavePassword && Unlocked(secrets).Contains(c.SecretId) ? await secrets.GetAsync(c.SecretId) : null,
            SaveToken = async (c, token) =>
            {
                if (token is not null && c.SavePassword)
                {
                    await secrets.SetAsync(c.SecretId, token); // a refreshed cloud token
                }
            },
            LoadClientSecret = async c => secrets.Contains(c.ClientSecretId) ? await secrets.GetAsync(c.ClientSecretId) : null,
            OpenBrowser = _ => throw new IOException("The cloud drive needs a new sign-in: open NextCommander and connect once."),
        };
        Core.Net.WebProxyConfig.LoadPassword = async id => secrets.Contains(id) ? await secrets.GetAsync(id) : null;
        SshProxy.Hooks = hooks;
        var archives = new Vfs.Archive.ArchiveFileSystemProvider();
        IFileSystemProvider[] providers =
        [
            new Vfs.Local.LocalFileSystemProvider(),
            new SftpFileSystemProvider(hooks), new ScpFileSystemProvider(hooks), new FtpFileSystemProvider(hooks),
            new WebDavFileSystemProvider(hooks), new S3FileSystemProvider(hooks), new AzureBlobFileSystemProvider(hooks),
            new AzureFilesFileSystemProvider(hooks), new SmbFileSystemProvider(hooks), new NfsFileSystemProvider(hooks),
            new SwiftFileSystemProvider(hooks),
            new Vfs.Remote.Cloud.GoogleDriveFileSystemProvider(hooks), new Vfs.Remote.Cloud.OneDriveFileSystemProvider(hooks),
            new Vfs.Remote.Cloud.DropboxFileSystemProvider(hooks), new Vfs.Remote.Cloud.BoxFileSystemProvider(hooks),
            archives,
        ];
        var registry = new ProviderRegistry(providers);
        archives.Registry = registry;
        AddPlugins(registry, settings, settingsFolder, secrets);
        return registry;
    }

    /// <summary>The password store, or why it cannot be read here: a master password nobody can type while the program is closed.</summary>
    private static SecretStore Unlocked(SecretStore secrets) => secrets.UsesMasterPassword && secrets.IsLocked
        ? throw new IOException("The saved passwords are locked by the master password, which cannot be asked while NextCommander is closed: this job runs only while the program is open.")
        : secrets;

    /// <summary>
    /// The plugins' file systems (rclone, Docker ...), loaded only when a job run while closed uses a place none of the
    /// program's own providers knows; their settings applied as the program applies them.
    /// </summary>
    private static void AddPlugins(ProviderRegistry registry, AppSettings settings, string settingsFolder, SecretStore secrets)
    {
        var places = settings.BackupJobs.Where(j => j.RunWhileClosed).SelectMany(j => new[] { j.Source, j.Target })
            .Select(t => VfsPath.TryParse(t, out var path) ? path : null).OfType<VfsPath>().ToList();
        if (!places.Any(p => !registry.Providers.Any(r => r.CanHandle(p))))
        {
            return;
        }
        var roots = new[] { Path.Combine(settingsFolder, "plugins"), Path.Combine(AppContext.BaseDirectory, "plugins") };
        foreach (var plugin in Core.Plugins.PluginLoader.LoadAll(roots, settings.DisabledPlugins.ToHashSet(StringComparer.OrdinalIgnoreCase)))
        {
            if (plugin.Error is not null)
            {
                Log.Warning("Backup task: plugin {Name} not loaded: {Error}", plugin.Name, plugin.Error);
                continue;
            }
            var name = plugin.Name;
            foreach (var config in plugin.Configurables)
            {
                try
                {
                    config.Apply(settings.PluginValues(name, config.Settings,
                        key => secrets.Contains(Core.Plugins.PluginSettingValues.SecretId(name, key))
                            ? secrets.GetAsync(Core.Plugins.PluginSettingValues.SecretId(name, key))
                            : Task.FromResult<string?>(null)));
                }
                catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException or ArgumentException or UnauthorizedAccessException)
                {
                    Log.Warning(ex, "Backup task: the settings of plugin {Name} could not be applied", name);
                }
            }
            foreach (var fileSystem in plugin.FileSystems)
            {
                registry.Register(fileSystem);
            }
        }
    }

    /// <summary>Closes the providers' connections side by side, a few seconds at most (a server that does not answer).</summary>
    private static void Close(ProviderRegistry registry)
    {
        try
        {
            registry.FlushAsync().GetAwaiter().GetResult(); // an archive's buffered writes
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Serilog.Log.Warning(ex, "Writing archives after the backups");
        }
        var closing = registry.Providers.OfType<IAsyncDisposable>().Select(p => Task.Run(async () =>
        {
            try
            {
                await p.DisposeAsync();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Serilog.Log.Debug(ex, "Closing a provider");
            }
        })).ToArray();
        Task.WaitAll(closing, TimeSpan.FromSeconds(5));
    }

    /// <summary>The command the task runs: this program with the switch.</summary>
    internal static IReadOnlyList<string>? Command() => SystemTasks.Command(ProgramTask.Backup);

    /// <summary>Puts the system task in place (<paramref name="on"/>) or takes it away; false when that failed.</summary>
    public static bool Register(bool on) => SystemTasks.Register(ProgramTask.Backup, on);
}
