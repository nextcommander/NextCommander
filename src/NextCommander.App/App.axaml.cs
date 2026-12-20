using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Commands;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Vfs.Local;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace NextCommander.App;

public partial class App : Application
{
    public IServiceProvider? Services { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // the macOS application menu before the first window: Avalonia adds the system's items only then
        NextCommander.App.Services.MacAppMenu.Prepare(this);
        // every window (and its subclasses): a style, since Window.Icon's default cannot be overridden once more
        Styles.Add(new Style(x => x.Is<Window>()) { Setters = { new Setter(Window.IconProperty, LoadAppIcon()) } });
        // a button with only an icon is read out by its tool tip (accessibility, 7 December 2026)
        Control.LoadedEvent.AddClassHandler<Avalonia.Controls.Button>((button, _) => NextCommander.App.Controls.AccessibleNames.Apply(button));
        // the class icon too: the taskbar's fallback when its WM_GETICON finds the UI thread busy
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            NextCommander.App.Services.ColorThemes.Track(window); // the class "highcontrast" of a high-contrast theme
            NextCommander.App.Services.LinuxBackend.Observe(window); // X11 or Wayland: logged, RDP tabs need X11
            NextCommander.App.Services.LinuxBackend.GuardKeyRepeat(window); // Wayland: a held key repeated into dialogs
            if (OperatingSystem.IsWindows())
            {
                NextCommander.Platform.Windows.WindowClassIcon.Apply(window.TryGetPlatformHandle()?.Handle ?? 0);
            }
        });
    }

    /// <summary>
    /// The program's icon for every window (user's report, 28 November 2026). On Windows the .ico with every size
    /// (16 ... 256): from the one 256 px PNG Avalonia made a single icon at the screen's scale (171 × 170 at 150 %),
    /// which the taskbar did not take and showed its default icon instead. Elsewhere the PNG. On Windows every window's
    /// class gets the program's icon too (<see cref="NextCommander.Platform.Windows.WindowClassIcon"/>).
    /// </summary>
    internal static WindowIcon LoadAppIcon() =>
        new(Avalonia.Platform.AssetLoader.Open(new Uri(OperatingSystem.IsWindows()
            ? "avares://NextCommander/Assets/NextCommander.ico"
            : "avares://NextCommander/Assets/NextCommander.png")));

    public override void OnFrameworkInitializationCompleted()
    {
        // Headless tests have no desktop lifetime: they build their own view models and never touch user settings.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            StartupTiming.Mark("Avalonia started");
            var store = new SettingsStore();
            var settings = store.Load();
            StartupTiming.Mark("settings loaded");
            s_logDirectory = Path.Combine(store.Directory, "logs");
            ApplyProgramLog(settings.ProgramLog);
            NextCommander.App.Services.OperationLog.DefaultFile = Path.Combine(s_logDirectory, "operations.log");
            // each connection's own log; its errors go to the program log too
            NextCommander.Core.Net.ConnectionLog.Folder = Path.Combine(s_logDirectory, "connections");
            NextCommander.Core.Text.TerminalLog.DefaultFolder = Path.Combine(s_logDirectory, "terminal");
            NextCommander.Core.Net.ConnectionLog.Written += (_, entry) =>
            {
                if (entry.Level == NextCommander.Core.Net.ConnectionLogLevel.Error)
                {
                    Log.Warning("Connection {Connection} ({Address}): {Message} {Details}", entry.Connection, entry.Address, entry.Message, entry.Details);
                }
            };
            NextCommander.App.Services.ColorThemes.UserDirectory = Path.Combine(store.Directory, "themes");
            NextCommander.App.Services.Icons.IconPacks.UserDirectory = Path.Combine(store.Directory, "iconpacks");
            ThumbnailCachePath = ThumbnailCacheDirectory(store);
            NextCommander.App.Services.UiLocalization.UserDirectory = Path.Combine(store.Directory, "languages");

            Services = ConfigureServices(store, settings);
            StartupTiming.Mark("services");
            ApplyAppearance(settings);
            NextCommander.App.Services.TitleBarTheme.Install(this);
            ApplyPanelFont(settings);
            NextCommander.App.Services.MacLook.Apply(settings);
            ApplyIconSettings(settings);
            NextCommander.App.Services.UiFonts.Apply(this, settings);
            StartupTiming.Mark("appearance");
            NextCommander.App.Services.UiLocalization.Load(settings.Language);
            StartupTiming.Mark("language");
            NextCommander.Vfs.Archive.SevenZipCli.ExecutableOverride = string.IsNullOrWhiteSpace(settings.SevenZipPath) ? null : settings.SevenZipPath;

            if (TryStartStandalone(desktop, Services))
            {
                base.OnFrameworkInitializationCompleted();
                return;
            }

            var vm = Services.GetRequiredService<MainWindowViewModel>();
            StartupTiming.Mark("main view model");
            vm.Remote = Services.GetRequiredService<RemoteSession>();
            var link = Services.GetRequiredService<NextCommander.App.Services.LinkService>();
            vm.Link = link;
            link.SaveSettings = vm.SaveSettings;
            _ = link.ApplyAsync(); // sharing again when it was on at the last exit
            LoadPlugins(vm, Services.GetRequiredService<ProviderRegistry>(), store, settings);
            StartupTiming.Mark("plugins");
            if (NextCommander.App.Services.UiLocalization.PluginDirectories.Count > 0)
            {
                NextCommander.App.Services.UiLocalization.Load(settings.Language); // again, with the plugins' translations
            }
            StartupTiming.Mark("language with the plugins");
            NextCommander.App.Services.FileIndexService.Apply(settings, store.Directory); // the own file index, in the background
            NextCommander.App.Services.MediaSupport.Positions = new NextCommander.App.Services.MediaPositions(Path.Combine(store.Directory, "media-positions.json"));
            StartupTiming.Mark("file index");
            var window = new MainWindow { DataContext = vm };
            StartupTiming.Mark("main window made");
            window.Opened += (_, _) => StartupTiming.Mark("window opened");
            Services.GetRequiredService<DialogService>().Owner = window;
            desktop.MainWindow = window;
            NextCommander.App.Services.MacAppMenu.Connect(vm.Commands); // About and Settings in the macOS application menu
            _ = vm.Tunnels.StartAutomaticAsync(); // the tunnels that start with the program (dialogs need the owner)
            desktop.ShutdownRequested += (_, _) => vm.SaveSettings();
            vm.StartSession(store.Directory); // session.json: a crash leaves it behind, offered at the next start
            desktop.Exit += (_, _) =>
            {
                vm.EndSession(); // a clean exit
                vm.Tunnels.StopAll();
                // Write buffered archive changes and remove temp copies (local work: waited for, on the pool).
                Task.Run(() => Services.GetRequiredService<NextCommander.Vfs.Archive.ArchiveFileSystemProvider>().DisposeAsync().AsTask()).GetAwaiter().GetResult();
                // the connections and the plugins (the rclone plugin stops its API server) closed side by side, waited
                // for a short while at most: a server that no longer answered held the quit (user's report, 13 December 2026)
                List<(string, Func<Task>)> closes =
                [
                    ("SftpFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.SftpFileSystemProvider>().DisposeAsync().AsTask()),
                    ("LinkFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.Link.LinkFileSystemProvider>().DisposeAsync().AsTask()),
                    ("FtpFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.FtpFileSystemProvider>().DisposeAsync().AsTask()),
                    ("WebDavFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.WebDavFileSystemProvider>().DisposeAsync().AsTask()),
                    ("S3FileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.S3FileSystemProvider>().DisposeAsync().AsTask()),
                    ("AzureBlobFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.AzureBlobFileSystemProvider>().DisposeAsync().AsTask()),
                    ("AzureFilesFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.AzureFilesFileSystemProvider>().DisposeAsync().AsTask()),
                    ("GoogleDriveFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.Cloud.GoogleDriveFileSystemProvider>().DisposeAsync().AsTask()),
                    ("OneDriveFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.Cloud.OneDriveFileSystemProvider>().DisposeAsync().AsTask()),
                    ("DropboxFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.Cloud.DropboxFileSystemProvider>().DisposeAsync().AsTask()),
                    ("BoxFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.Cloud.BoxFileSystemProvider>().DisposeAsync().AsTask()),
                    ("SmbFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.SmbFileSystemProvider>().DisposeAsync().AsTask()),
                    ("NfsFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.NfsFileSystemProvider>().DisposeAsync().AsTask()),
                    ("SwiftFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.SwiftFileSystemProvider>().DisposeAsync().AsTask()),
                    ("ScpFileSystemProvider", () => Services.GetRequiredService<NextCommander.Vfs.Remote.ScpFileSystemProvider>().DisposeAsync().AsTask()),
                    ("LinkService", () => { Services.GetRequiredService<NextCommander.App.Services.LinkService>().Dispose(); return Task.CompletedTask; }), // stops sharing
                ];
                foreach (var disposable in vm.Plugins.SelectMany(p => p.FileSystems).OfType<IDisposable>())
                {
                    closes.Add((disposable.GetType().Name, () => { disposable.Dispose(); return Task.CompletedTask; }));
                }
                ShutdownWork.CloseAll(closes, ShutdownWork.Limit);
                s_listen.Cancel();
                Program.ReleasePrimary(); // a new start need not wait for the index to be saved
                NextCommander.App.Services.FileIndexService.Stop();
                vm.StopSemanticIndexing();
                vm.StopCleanupSchedule();
                vm.StopBackupSchedule();
                vm.StopSettingsSync();
                Log.CloseAndFlush();
            };
            _ = StartAsync(vm, window, desktop.Args ?? [], store, settings);
        }

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error(e.Exception, "Unhandled UI exception");
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// <c>NextCommander --lister file</c> / <c>--edit file</c>: only the Lister or the editor, without the main window.
    /// Settings are not written back (a running main window owns them).
    /// </summary>
    private static bool TryStartStandalone(IClassicDesktopStyleApplicationLifetime desktop, IServiceProvider services)
    {
        var args = desktop.Args ?? [];
        if (args.Length >= 1 && args[0] == "--find")
        {
            StartStandaloneFind(desktop, services, args.Length > 1 ? args[1] : Environment.CurrentDirectory);
            return true;
        }
        if (args.Length < 2 || args[0] is not ("--lister" or "--edit"))
        {
            return false;
        }
        var path = Path.GetFullPath(args[1]);
        if (!File.Exists(path))
        {
            Log.Warning("Standalone file not found: {Path}", path);
            return false;
        }
        var registry = services.GetRequiredService<ProviderRegistry>();
        var dialogs = services.GetRequiredService<DialogService>();
        var entryPath = VfsPath.Local(path);
        var entry = registry.Resolve(entryPath).GetEntryAsync(entryPath, CancellationToken.None).GetAwaiter().GetResult();
        if (entry is null)
        {
            return false;
        }
        ToolContext? context = null;
        context = new ToolContext(registry, services.GetRequiredService<AppSettings>(), services.GetRequiredService<IPlatformService>(), dialogs,
            e =>
            {
                dialogs.ShowEditor(e, context!);
                return Task.CompletedTask;
            });
        Window window = args[0] == "--lister"
            ? new Views.Lister.ListerWindow(new ListerRequest([entry], 0, context))
            : new Views.Editor.EditorWindow(entry, context);
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        desktop.MainWindow = window;
        desktop.Exit += (_, _) => Log.CloseAndFlush();
        return true;
    }

    private static readonly CancellationTokenSource s_listen = new();

    /// <summary>
    /// Listens for later starts at once (they may come while this window is still starting: they wait for it), then
    /// restores the panels and opens the folders / files given on the command line.
    /// </summary>
    private static async Task StartAsync(MainWindowViewModel vm, MainWindow window, string[] args, SettingsStore store, AppSettings settings)
    {
        var ready = new TaskCompletionSource();
        if (Program.PrimaryPipe is { } pipe)
        {
            _ = Task.Run(() => SingleInstance.ListenAsync(pipe, async received =>
            {
                await ready.Task;
                Log.Information("Arguments from another start: {Args}", received);
                await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    // the window first (hidden or minimized ones too), then what was asked
                    if (!window.IsVisible)
                    {
                        window.Show();
                    }
                    if (window.WindowState == Avalonia.Controls.WindowState.Minimized)
                    {
                        window.WindowState = Avalonia.Controls.WindowState.Normal;
                    }
                    window.Activate();
                    await vm.HandleArgumentsAsync(received);
                });
            }, s_listen.Token));
        }
        await vm.InitializeAsync();
        StartupTiming.Mark("panels listed");
        vm.StartDriveWatch();
        StartupTiming.Mark("drive watch");
        vm.StartRules();
        vm.ApplySemanticIndexing(); // the search by meaning's background index, when it is on
        vm.ApplyCleanupSchedule(); // the disk cleanup by itself and the full-disk strip, when they are on
        vm.ApplyBackupSchedule(); // the backup jobs with a schedule
        vm.ApplySettingsSync(); // the settings kept in sync through a folder, when one is set
        vm.ApplyFileManagerSettings(); // Linux: the desktop's file manager, Dolphin / Files menus
        StartupTiming.Finish("rules");
        if (StartupTiming.CloseWhenMeasured)
        {
            // measuring the start again and again: the window closes as the user would close it
            Avalonia.Threading.DispatcherTimer.RunOnce(window.Close, TimeSpan.FromSeconds(1));
        }
        if (store.RestoredBackup is { } backup)
        {
            // the settings file was damaged: say which backup the settings came from
            Log.Warning("The settings file was damaged; restored from {Backup}", backup);
            await vm.ShowSettingsRestoredAsync(store.FilePath, backup);
        }
        if (args.Length > 0)
        {
            await vm.HandleArgumentsAsync(args);
        }
        ready.TrySetResult();
        vm.OfferSessionRestore(); // the program ended without closing last time: its tabs and copies offered again
        await vm.ShowWelcomeTourAtFirstStartAsync(); // the first start only (user's request, 6 December 2026)
    }

    /// <summary>Plugins from &lt;settings&gt;/plugins and &lt;program&gt;/plugins: file systems join the registry, columns the column list.</summary>
    private static void LoadPlugins(MainWindowViewModel vm, ProviderRegistry registry, SettingsStore store, AppSettings settings)
    {
        var roots = new[] { Path.Combine(store.Directory, "plugins"), Path.Combine(AppContext.BaseDirectory, "plugins") };
        foreach (var plugin in NextCommander.Core.Plugins.PluginLoader.LoadAll(roots, settings.DisabledPlugins.ToHashSet(StringComparer.OrdinalIgnoreCase)))
        {
            vm.Plugins.Add(plugin);
            if (plugin.Error is not null)
            {
                Log.Warning("Plugin {Name} not loaded: {Error}", plugin.Name, plugin.Error);
            }
            foreach (var fileSystem in plugin.FileSystems)
            {
                registry.Register(fileSystem);
                NextCommander.App.Services.OperationLog.PluginSchemes.Add(fileSystem.Scheme);
            }
            foreach (var columns in plugin.Columns)
            {
                vm.ColumnValues.Columns.Register(columns);
            }
            NextCommander.Core.Plugins.PluginCatalog.Add(plugin);
            if (plugin.Error is null)
            {
                NextCommander.App.Services.UiLocalization.PluginDirectories.Add(plugin.Folder); // its own translations
            }
            Log.Information("Plugin {Name}: {FileSystems} file systems, {Columns} column providers, {Packers} packers, {Viewers} viewers",
                plugin.Name, plugin.FileSystems.Count, plugin.Columns.Count, plugin.Packers.Count, plugin.Viewers.Count);
        }
        // file systems written in JavaScript (scripts/filesystems): one more plugin of the list
        var scripts = Path.Combine(store.Directory, "scripts", "filesystems");
        var scripted = NextCommander.Core.Scripting.ScriptFileSystemProvider.LoadAll(scripts,
            (file, error) => Log.Warning("File system script {File} not loaded: {Error}", file, error));
        if (scripted.Count > 0)
        {
            var plugin = new NextCommander.Core.Plugins.LoadedPlugin
            {
                Folder = scripts,
                Manifest = new NextCommander.Core.Plugins.PluginManifest { Name = "JavaScript file systems", Description = "scripts/filesystems of the settings folder" },
            };
            plugin.FileSystems.AddRange(scripted);
            vm.Plugins.Add(plugin);
            foreach (var fileSystem in scripted)
            {
                registry.Register(fileSystem);
                NextCommander.App.Services.OperationLog.PluginSchemes.Add(fileSystem.Scheme);
            }
        }
        vm.ApplyPluginSettings(); // their own settings, before anything uses them
    }

    /// <summary>Icon settings: loaders, file list icon size and row height, menu icon size (Configuration > Icons).</summary>
    /// <summary>The thumbnail cache folder of this run (null in tests).</summary>
    public static string? ThumbnailCachePath { get; private set; }

    /// <summary>Where thumbnails are kept on disk (Configuration > Thumbnails).</summary>
    public static string ThumbnailCacheDirectory(SettingsStore store) => Path.Combine(store.Directory, "thumbs");

    public static void ApplyIconSettings(AppSettings settings)
    {
        NextCommander.App.Services.Icons.IconSettings.Apply(settings);
        NextCommander.App.Services.Icons.IconPacks.Apply(settings.IconPack);
        var size = settings.IconSize is 16 or 24 or 32 or 48 ? settings.IconSize : 16;
        var h = Math.Clamp(settings.IconSpacingH, 0, 12);
        var v = Math.Clamp(settings.IconSpacingV, 0, 12);
        if (Current is { } app)
        {
            app.Resources["FmIconSize"] = (double)size;
            app.Resources["FmIconMargin"] = new Thickness(4 + h, 0, h, 0);
            // the macOS look: Finder's 24 px rows at least
            app.Resources["FmRowHeight"] = Math.Max(NextCommander.App.Services.MacLook.On ? NextCommander.App.Services.MacLook.RowHeight : 20d, size + (2 * v) + 2);
            app.Resources["FmMenuIconSize"] = (double)(settings.MenuIconSize is 16 or 20 or 24 ? settings.MenuIconSize : 16);
        }
        Controls.BriefListControl.IconSize = size;
        NextCommander.App.Services.MenuIcons.Frame = settings.MenuIconFrame;
        NextCommander.App.Services.MenuIcons.PressedChecks = settings.MenuChecksAsPressed;
    }

    /// <summary>File list font (settings window): the drawn lists read it from the resources and the static typeface.</summary>
    public static void ApplyPanelFont(AppSettings settings)
    {
        var family = string.IsNullOrWhiteSpace(settings.PanelFontFamily) ? Avalonia.Media.FontFamily.Default : new Avalonia.Media.FontFamily(settings.PanelFontFamily);
        var size = Math.Clamp(settings.PanelFontSize, 8, 32);
        if (Current is { } app)
        {
            app.Resources["FmPanelFontFamily"] = family;
            app.Resources["FmPanelFontSize"] = size;
        }
        Controls.BriefListControl.Font = new Avalonia.Media.Typeface(family);
        Controls.BriefListControl.PanelFontSize = size;
    }

    /// <summary>
    /// "Search in separate process": only the find window. "Feed to listbox" and "go to file" are handed to the main
    /// window over the single-instance pipe.
    /// </summary>
    private static void StartStandaloneFind(IClassicDesktopStyleApplicationLifetime desktop, IServiceProvider services, string searchIn)
    {
        var registry = services.GetRequiredService<ProviderRegistry>();
        var dialogs = services.GetRequiredService<DialogService>();
        var store = services.GetRequiredService<SettingsStore>();
        var pipe = SingleInstance.PipeName(store.Directory);
        ToolContext? context = null;
        context = new ToolContext(registry, services.GetRequiredService<AppSettings>(), services.GetRequiredService<IPlatformService>(), dialogs,
            e =>
            {
                dialogs.ShowEditor(e, context!);
                return Task.CompletedTask;
            });
        Task Send(string[] message) =>
            Task.Run(() =>
            {
                if (!SingleInstance.TrySend(pipe, message, timeoutMs: 3000))
                {
                    Log.Warning("Main window not running: results not sent");
                }
            });
        var window = new Views.Search.FindFilesWindow(new FindFilesRequest(context, searchIn, null, false,
            async (_, entries) =>
            {
                var list = NextCommander.Core.Config.PrivateTemp.FilePath("NextCommander-results", ".lst");
                await File.WriteAllLinesAsync(list, entries.Select(e => e.Path.ToString()));
                await Send(["--loadlist", list]);
            },
            entry => Send([entry.Path.ToString()])))
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Title = "Find files (separate process)",
        };
        desktop.MainWindow = window;
        desktop.Exit += (_, _) => Log.CloseAndFlush();
    }

    /// <summary>The color theme file of the settings (empty: system colors), see <see cref="Services.ColorThemes"/>.</summary>
    public static void ApplyAppearance(AppSettings settings) => ApplyColorTheme(settings.ColorThemeFile);

    /// <summary>Applies a color theme file by id ("dark"); null or empty: the system colors.</summary>
    public static void ApplyColorTheme(string? themeId)
    {
        if (Current is not null)
        {
            NextCommander.App.Services.ColorThemes.Apply(Current, themeId);
        }
    }

    private static ServiceProvider ConfigureServices(SettingsStore store, AppSettings settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton(store);
        services.AddSingleton(settings);
        services.AddSingleton<IPlatformService>(_ => PlatformServiceFactory.Create());
        services.AddSingleton<IFileSystemProvider, LocalFileSystemProvider>();
        services.AddSingleton<IFileSystemProvider>(sp => new ComputerFileSystemProvider(sp.GetRequiredService<IPlatformService>()));
        services.AddSingleton<IFileSystemProvider>(sp => new NetworkFileSystemProvider(sp.GetRequiredService<IPlatformService>(), () => settings.ShowAdminShares));
        services.AddSingleton(sp => new NextCommander.Platform.Mtp.MtpFileSystemProvider(sp.GetRequiredService<IPlatformService>().PortableDevices));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Platform.Mtp.MtpFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Platform.Ios.IosFileSystemProvider(sp.GetRequiredService<IPlatformService>().IosDevices));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Platform.Ios.IosFileSystemProvider>());
        services.AddSingleton<IFileSystemProvider>(_ => new NextCommander.Platform.Adb.AdbFileSystemProvider(NextCommander.Platform.Adb.AdbBridge.Shared));
        services.AddSingleton<IFileSystemProvider>(sp => new NextCommander.Platform.Trash.TrashFileSystemProvider(sp.GetRequiredService<IPlatformService>().TrashStore));
        services.AddSingleton(_ => new SecretStore(store.Directory));
        services.AddSingleton<RemoteSession>();
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.SftpFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.FtpFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.SftpFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.ScpFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.ScpFileSystemProvider>());
        services.AddSingleton<IFileSystemProvider>(_ => new NextCommander.Vfs.Remote.HttpListingFileSystemProvider()); // http(s):// folder listings
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.FtpFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.WebDavFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.S3FileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.WebDavFileSystemProvider>());
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.S3FileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.AzureBlobFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.AzureBlobFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.AzureFilesFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.AzureFilesFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.SmbFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.SmbFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.NfsFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.NfsFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.SwiftFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.SwiftFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.Cloud.GoogleDriveFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.Cloud.GoogleDriveFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.Cloud.OneDriveFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.Cloud.OneDriveFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.Cloud.DropboxFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.Cloud.DropboxFileSystemProvider>());
        services.AddSingleton(sp => new NextCommander.Vfs.Remote.Cloud.BoxFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks));
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.Cloud.BoxFileSystemProvider>());
        // PC link: the sharing side (LinkService) and the connecting side (link://)
        services.AddSingleton(sp => new NextCommander.App.Services.LinkService(settings, sp.GetRequiredService<SecretStore>(), sp.GetRequiredService<IDialogService>(),
            new LocalFileSystemProvider()));
        services.AddSingleton(sp =>
        {
            var link = sp.GetRequiredService<NextCommander.App.Services.LinkService>();
            return new NextCommander.Vfs.Remote.Link.LinkFileSystemProvider(sp.GetRequiredService<RemoteSession>().Hooks, link.Discovery, link.IdentityAsync, () => link.ComputerName);
        });
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Remote.Link.LinkFileSystemProvider>());
        services.AddSingleton<NextCommander.Vfs.Archive.ArchiveFileSystemProvider>();
        services.AddSingleton<IFileSystemProvider>(sp => sp.GetRequiredService<NextCommander.Vfs.Archive.ArchiveFileSystemProvider>());
        services.AddSingleton(sp =>
        {
            var registry = new ProviderRegistry(sp.GetServices<IFileSystemProvider>());
            VfsPath.Origin = registry.OriginOf; // ".." from a plugin's root (a Git history) back to where it came from
            var archives = sp.GetRequiredService<NextCommander.Vfs.Archive.ArchiveFileSystemProvider>();
            archives.Registry = registry;
            var dialogs = sp.GetRequiredService<IDialogService>();
            // Archive reads run on worker threads: ask on the UI thread.
            archives.PasswordPrompt = (name, retry) => Dispatcher.UIThread.InvokeAsync(() => dialogs.PromptPasswordAsync("Password",
                retry ? $"{name}: wrong password. Enter it again:" : $"{name} is encrypted. Password:"));
            return registry;
        });
        services.AddSingleton<CommandRegistry>();
        services.AddSingleton<JobQueue>();
        services.AddSingleton<DialogService>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<DialogService>());
        services.AddSingleton(_ => NextCommander.App.Services.Icons.FileIconServiceFactory.Create());
        services.AddSingleton<FileClipboard>();
        services.AddSingleton(sp => new ThumbnailService(sp.GetRequiredService<ProviderRegistry>(),
            sp.GetRequiredService<AppSettings>().ThumbnailDiskCache ? ThumbnailCacheDirectory(store) : null));
        services.AddSingleton<MainWindowViewModel>();
        return services.BuildServiceProvider();
    }

    private static string? s_logDirectory;

    /// <summary>The folder of the program's own logs (an operation on today's log finds it in use by the program).</summary>
    public static string? LogDirectory => s_logDirectory;
    private static bool s_programLogOn;

    /// <summary>The program's own log on or off (Configuration > Log file > Program log); nothing is written while off.</summary>
    public static void ApplyProgramLog(bool on)
    {
        if (s_logDirectory is null || on == s_programLogOn)
        {
            return;
        }
        s_programLogOn = on;
        if (!on)
        {
            Log.Information("Program log switched off");
            Log.CloseAndFlush();
            Log.Logger = Serilog.Core.Logger.None;
            return;
        }
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(Path.Combine(s_logDirectory, "nextcommander-.log"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7, shared: true, formatProvider: System.Globalization.CultureInfo.InvariantCulture)
            .CreateLogger();
        Log.Information("NextCommander starting on {OS}", System.Runtime.InteropServices.RuntimeInformation.OSDescription);
    }
}
