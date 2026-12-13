using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.App.Services;
using NextCommander.App.Services.Terminal;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.App.Views.Dialogs;
using NextCommander.App.Views.Editor;
using NextCommander.App.Views.Lister;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Ai;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>
/// The documentation screens made on a Mac (13 December 2026): the macOS look (sidebar, toolbar) in light and dark, the
/// terminal under the panels, the AI assistant, grouping by kind, disk cleanup and the picture tool over the other panel,
/// the hex editor, Add to pool, the welcome tour and the install window of a disk image.
/// </summary>
public sealed partial class DocScreenshots
{
    /// <summary>The sample home folder on a Mac (removed afterwards; the run stops when it is there already).</summary>
    private const string MacHome = "/Users/Shared/alex";

    private async Task MacScreensAsync()
    {
        MakeMacSamples();
        var diskName = typeof(MacSidebar).GetField("s_systemDiskName", BindingFlags.NonPublic | BindingFlags.Static)!;
        var savedDiskName = diskName.GetValue(null);
        diskName.SetValue(null, "Macintosh HD");
        MacLook.Set(true);
        try
        {
            await MacMainAsync();
            await MacTerminalAsync();
            await MacAssistantAsync();
            await MacPanelToolsAsync();
            await MacWindowsAsync();
        }
        finally
        {
            MacLook.Set(null);
            diskName.SetValue(null, savedDiskName);
            App.ApplyColorTheme(null);
        }
    }

    /// <summary>The folders Finder's sidebar names, and a Downloads folder to put in order.</summary>
    private void MakeMacSamples()
    {
        foreach (var folder in new[] { "Desktop", "Documents", "Downloads", "Pictures", "Music", "Movies" })
        {
            Directory.CreateDirectory(D(folder));
        }
        foreach (var (name, size) in new[]
        {
            ("Budget 2027.xlsx", 48_000), ("Contract - Example Ltd.pdf", 220_000), ("Meeting notes.txt", 2_400), ("Offer.docx", 36_000),
            ("Presentation.pptx", 1_800_000), ("Scan 2026-11-28.pdf", 640_000), ("Team photo.jpg", 2_300_000), ("Travel plan.md", 3_100),
        })
        {
            File.WriteAllBytes(D("Documents", name), new byte[size]);
        }
        foreach (var (name, size) in new[]
        {
            ("Invoice 2026-11.pdf", 84_000), ("Invoice 2026-12.pdf", 91_000), ("IMG_2041.jpg", 3_400_000), ("IMG_2042.jpg", 3_100_000),
            ("IMG_2057.heic", 2_200_000), ("NextCommander-26.12.dmg", 48_000_000), ("node-v24.pkg", 72_000_000), ("report-q3.xlsx", 52_000),
            ("Boarding pass.pdf", 120_000), ("wallpaper.png", 5_800_000),
        })
        {
            File.WriteAllBytes(D("Downloads", name), new byte[size]);
        }
        // the app of the disk image: the program's own bundle, with its icon (an app without one shows the "not allowed" sign)
        var app = Path.Combine(_settingsDir, "volume", "NextCommander.app");
        Directory.CreateDirectory(Path.Combine(app, "Contents", "MacOS"));
        Directory.CreateDirectory(Path.Combine(app, "Contents", "Resources"));
        File.Copy(Path.Combine(RepositoryRoot(), "src", "NextCommander.App", "Assets", "NextCommander.icns"), Path.Combine(app, "Contents", "Resources", "NextCommander.icns"));
        File.WriteAllText(Path.Combine(app, "Contents", "MacOS", "NextCommander"), "#!/bin/sh\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(Path.Combine(app, "Contents", "MacOS", "NextCommander"), (UnixFileMode)0b111_101_101);
        }
        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict><key>CFBundleName</key><string>NextCommander</string><key>CFBundleExecutable</key><string>NextCommander</string>
            <key>CFBundleIdentifier</key><string>com.example.nextcommander-docs</string><key>CFBundleIconFile</key><string>NextCommander</string>
            <key>CFBundlePackageType</key><string>APPL</string></dict></plist>
            """);
        var n = 0;
        foreach (var file in Directory.GetFiles(D("Documents")).Concat(Directory.GetFiles(D("Downloads"))).Order(StringComparer.Ordinal))
        {
            File.SetLastWriteTime(file, s_time.AddHours(-(n++ * 29 % 400)));
        }
    }

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json")))
        {
            dir = dir.Parent;
        }
        return dir!.FullName;
    }

    private static void MacSettings(AppSettings settings)
    {
        settings.Connections.AddRange(
        [
            new RemoteConnection { Name = "Web server", Protocol = RemoteProtocol.Sftp, Host = "server.example.com", User = "user" },
            new RemoteConnection { Name = "NAS", Protocol = RemoteProtocol.Smb, Host = "nas.local", User = "user" },
            new RemoteConnection { Name = "Google Drive", Protocol = RemoteProtocol.GoogleDrive, Host = "drive.google.com", User = "user", ClientId = "id" },
        ]);
        settings.MacSidebarCollapsed = [];
    }

    private async Task<(MainWindow Window, MainWindowViewModel Vm)> OpenMacAsync(string left, string right, Action<AppSettings>? more = null)
    {
        var (w, vm) = await OpenAsync(left, right, s =>
        {
            MacSettings(s);
            more?.Invoke(s);
        });
        // the real program has the main menu in the system's menu bar (the headless window keeps it)
        w.FindControl<Menu>("MainMenu")!.IsVisible = false;
        await SettleAsync(6);
        return (w, vm);
    }

    /// <summary>The window as it is on the desk: the see-through parts (sidebar, toolbar) over a plain desktop color.</summary>
    private void SaveMac(Window window, string name, bool dark) => Save(Flat(window, dark), name);

    // ------------------------------------------------------------------ the main window

    private async Task MacMainAsync()
    {
        var site = D("Projects", "Website");
        var (w, vm) = await OpenMacAsync(site, D("Backup", "Website 2026-10"));
        await vm.LeftSide.OpenTabAsync(VfsPath.Local(D("Photos", "Holiday 2026")), activate: false);
        vm.Activate(vm.Left);
        Cursor(vm.Left, "README.md");
        Mark(vm.Left, "index.html", "styles.css", "app.js");
        App.ApplyColorTheme("macos");
        await SettleAsync(10);
        SaveMac(w, "main-macos.png", false);

        // dark: a window opened in the dark theme (the sidebar's tint is chosen when it is made)
        App.ApplyColorTheme("macos-dark");
        var (dw, dvm) = await OpenMacAsync(site, D("Backup", "Website 2026-10"));
        await dvm.LeftSide.OpenTabAsync(VfsPath.Local(D("Photos", "Holiday 2026")), activate: false);
        dvm.Activate(dvm.Left);
        Cursor(dvm.Left, "README.md");
        Mark(dvm.Left, "index.html", "styles.css", "app.js");
        await SettleAsync(10);
        SaveMac(dw, "main-macos-dark.png", true);
        dw.Close();

        // grouped by kind (any column groups the list; Show > Group by)
        App.ApplyColorTheme("macos");
        await vm.Left.NavigateAsync(VfsPath.Local(D("Documents")));
        await vm.ExecuteAsync("nc_GroupByType");
        await SettleAsync(10);
        Cursor(vm.Left, vm.Left.Items.First(i => i.Entry is { IsDirectory: false }).FullName);
        await SettleAsync(6);
        SaveMac(w, "group-by.png", false);
        w.Close();
    }

    // ------------------------------------------------------------------ the terminal under the panels

    private async Task MacTerminalAsync()
    {
        App.ApplyColorTheme("macos");
        var site = D("Projects", "Website");
        var (w, vm) = await OpenMacAsync(site, D("Projects", "Website", "src"), s => s.TerminalTabs = []);
        Cursor(vm.Left, "package.json");
        w.ToggleTerminal();
        await SettleAsync(6);
        var view = w.Terminal!;
        var started = view.Consoles.ToList(); // the real shell: closed, its prompt would name the machine
        var script = new ScriptedTerminal();
        var shell = (EmulatedTerminal)view.NewTab(new TerminalSession.ShellInfo("zsh", "zsh", string.Empty, true, string.Empty), (_, _) => script);
        view.NewTab(new TerminalSession.ShellInfo("Web server", "ssh", string.Empty, true, string.Empty), (_, _) => new ScriptedTerminal());
        foreach (var tab in started)
        {
            view.CloseTab(tab);
        }
        view.Select(shell);
        await SettleAsync(4);
        script.Say(TerminalScript);
        await SettleAsync(10);
        SaveMac(w, "terminal.png", false);
        view.Stop();
        w.Close();
    }

    private const string Esc = "\u001b";

    private static readonly string TerminalScript = string.Concat(
        Prompt(), "ls\r\n",
        $"CHANGELOG.md  LICENSE       README.md     app.js        {Esc}[1;34massets{Esc}[0m        deploy.ps1    {Esc}[1;34mdocs{Esc}[0m\r\n",
        $"index.html    notes.txt     package.json  robots.txt    sitemap.xml   {Esc}[1;34msrc{Esc}[0m           styles.css    {Esc}[1;34mtests{Esc}[0m\r\n",
        Prompt(), "git status --short\r\n",
        $" {Esc}[31mM{Esc}[0m src/Gallery.cs\r\n",
        $" {Esc}[31mM{Esc}[0m styles.css\r\n",
        $"{Esc}[31m??{Esc}[0m assets/hero.png\r\n",
        Prompt(), "npm run build\r\n\r\n",
        "> website@1.4.0 build\r\n> vite build\r\n\r\n",
        $"{Esc}[36mvite v7.2.1 {Esc}[32mbuilding for production...{Esc}[0m\r\n",
        $"{Esc}[32m✓{Esc}[0m 42 modules transformed.\r\n",
        $"{Esc}[2mdist/{Esc}[0m{Esc}[32mindex.html{Esc}[0m                 {Esc}[1;2m 0.46 kB{Esc}[0m{Esc}[2m │ gzip: 0.30 kB{Esc}[0m\r\n",
        $"{Esc}[2mdist/{Esc}[0m{Esc}[35massets/index-Dq3k1.css{Esc}[0m     {Esc}[1;2m 1.20 kB{Esc}[0m{Esc}[2m │ gzip: 0.61 kB{Esc}[0m\r\n",
        $"{Esc}[2mdist/{Esc}[0m{Esc}[36massets/index-B7xq2.js{Esc}[0m      {Esc}[1;2m14.85 kB{Esc}[0m{Esc}[2m │ gzip: 5.32 kB{Esc}[0m\r\n",
        $"{Esc}[32m✓ built in 512ms{Esc}[0m\r\n",
        Prompt());

    private static string Prompt() => $"{Esc}[1;32malex@studio{Esc}[0m {Esc}[1;34mWebsite{Esc}[0m % ";

    /// <summary>A terminal whose output is fed by the test (nothing runs).</summary>
    private sealed class ScriptedTerminal : PseudoTerminal
    {
        /// <summary>Output as a shell would write it.</summary>
        public void Say(string text)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(text);
            RaiseOutput(bytes, bytes.Length);
        }

        public override void Write(byte[] data)
        {
        }

        public override void Resize(int columns, int rows)
        {
        }

        public override void Dispose()
        {
        }
    }

    // ------------------------------------------------------------------ the assistant

    private async Task MacAssistantAsync()
    {
        App.ApplyColorTheme("macos");
        var downloads = D("Downloads");
        var (w, vm) = await OpenMacAsync(downloads, D("Documents"), s =>
        {
            s.AiEnabled = true;
            s.AiShowsWhatIsSent = false;
        });
        vm.ApplyOperationSettings();
        vm.AssistantNow = () => s_time;
        var files = Directory.GetFiles(downloads).Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).ToList();
        string Numbers(Func<string, bool> which) => string.Join(", ", files.Select((f, i) => (f, i)).Where(p => which(p.f!)).Select(p => p.i + 1));
        var ai = new QueuedAi(
            "{ \"intent\": \"organize\", \"reply\": \"ok\", \"source\": " + System.Text.Json.JsonSerializer.Serialize(downloads) + " }",
            "{ \"folders\": [ "
            + "{ \"name\": \"Invoices\", \"files\": [" + Numbers(f => f.StartsWith("Invoice", StringComparison.Ordinal)) + "] }, "
            + "{ \"name\": \"Photos\", \"files\": [" + Numbers(f => f.StartsWith("IMG_", StringComparison.Ordinal) || f == "wallpaper.png") + "] }, "
            + "{ \"name\": \"Installers\", \"files\": [" + Numbers(f => f.EndsWith(".dmg", StringComparison.Ordinal) || f.EndsWith(".pkg", StringComparison.Ordinal)) + "] }, "
            + "{ \"name\": \"Travel\", \"files\": [" + Numbers(f => f == "Boarding pass.pdf") + "] } ], "
            + "\"reply\": \"By what they are: invoices, photos, installers and the travel papers. The spreadsheet stays where it is.\" }");
        vm.Ai.ClientOverride = () => ai;
        await vm.ExecuteAsync("nc_ToggleAssistant");
        await SettleAsync(6);
        await vm.AskAssistantAsync("Put my downloads in order");
        await SettleAsync(12);
        SaveMac(w, "assistant.png", false);
        w.Close();
    }

    private sealed class QueuedAi(params string[] replies) : IAiClient
    {
        private int _asked;

        public string Description => "Claude";

        public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
        {
            _asked++;
            return Task.FromResult(new AiAnswer(replies[Math.Min(_asked, replies.Length) - 1], "claude-sonnet-5-5", 1850, 140, 0.0077m));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    // ------------------------------------------------------------------ tools over the other panel

    private async Task MacPanelToolsAsync()
    {
        App.ApplyColorTheme("macos");
        var cleanupRoot = Path.Combine(_settingsDir, "cleanup");
        var home = Path.Combine(cleanupRoot, "home");
        void Put(string relative, int bytes, int days = 40)
        {
            var path = Path.Combine(cleanupRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[bytes]);
            File.SetLastWriteTime(path, DateTime.Now.AddDays(-days));
        }
        Put("home/Library/Caches/com.example.editor/blob", 12_000_000);
        Put("home/Library/Caches/Google/Chrome/Default/Cache/data", 380_000_000);
        Put("home/Library/Logs/DiagnosticReports/app.ips", 900_000);
        Put("settings/thumbs/a.png", 4_000_000);
        Put("temp/nc-preview-1/x.pdf", 7_000_000);
        Put("home/Projects/site/package.json", 10);
        Put("home/Projects/site/node_modules/lib/index.js", 245_000_000);
        Put("home/.npm/_cacache/content-v2/a", 160_000_000);
        Put("home/Downloads/Setup.dmg", 130_000_000, 200);
        Put("system/Library/Caches/com.apple.iconservices/store", 30_000_000);
        Put("home/Library/Developer/Xcode/iOS DeviceSupport/16.0 (20A362)/Symbols/x", 900_000_000);
        Put("home/Library/Developer/Xcode/iOS DeviceSupport/18.0 (22A3354)/Symbols/x", 10);
        Directory.SetLastWriteTime(Path.Combine(home, "Library", "Developer", "Xcode", "iOS DeviceSupport", "16.0 (20A362)"), DateTime.Now.AddYears(-2));
        var environment = new CleanupEnvironment
        {
            Os = CleanupOs.MacOS,
            Home = home,
            Temp = Path.Combine(cleanupRoot, "temp"),
            SettingsFolder = Path.Combine(cleanupRoot, "settings"),
            Protected = [home],
            IsRunning = _ => false,
            TrashContents = () => (1_250_000_000, 312),
            SystemRoot = Path.Combine(cleanupRoot, "system"),
            FindProgram = name => name is "tmutil" or "docker" ? "/usr/bin/" + name : null,
            Run = (program, _, _) => Task.FromResult(program.EndsWith("docker", StringComparison.Ordinal)
                ? (0, """{"Reclaimable":"3.4GB (60%)","Type":"Images"}""" + "\n" + """{"Reclaimable":"820MB","Type":"Build Cache"}""")
                : (0, "Snapshot dates for all disks:\n")),
        };

        var (w, vm) = await OpenMacAsync(D("Projects", "Website"), D("Downloads"));
        vm.CleanupEnvironmentOverride = () => environment;
        DiskCleanupView.FreeSpaceOverride = (382L * 1024 * 1024 * 1024, 994L * 1024 * 1024 * 1024);
        vm.CleanupElevationOverride = _ => Task.FromResult<IReadOnlyList<string>?>([]);
        await vm.ExecuteAsync("nc_DiskCleanup");
        var cleanup = await WaitForAsync<DiskCleanupView>(w);
        await WaitUntilAsync(() => cleanup.Findings.Count > 0 && !cleanup.Busy);
        await SettleAsync(10);
        SaveMac(w, "disk-cleanup.png", false);
        DiskCleanupView.FreeSpaceOverride = null;
        vm.ClosePanelTool();
        await SettleAsync(4);

        // the picture tool: the selected photos
        await vm.Left.NavigateAsync(VfsPath.Local(D("Photos", "Holiday 2026")));
        vm.Left.ViewMode = PanelViewMode.Thumbnails;
        Mark(vm.Left, "IMG_0412.png", "IMG_0418.png", "IMG_0421.png", "IMG_0430.png");
        Cursor(vm.Left, "IMG_0421.png");
        await vm.ExecuteAsync("nc_PictureTool");
        var pictures = await WaitForAsync<PictureToolView>(w);
        await pictures.PicturesRead;
        await SettleAsync(12);
        SaveMac(w, "picture-tool.png", false);
        vm.ClosePanelTool();
        w.Close();
    }

    private static async Task<T> WaitForAsync<T>(Window w) where T : Control
    {
        T? found = null;
        await WaitUntilAsync(() => (found = w.GetVisualDescendants().OfType<T>().FirstOrDefault()) is not null);
        return found!;
    }

    // ------------------------------------------------------------------ windows over the main window

    private async Task MacWindowsAsync()
    {
        App.ApplyColorTheme("macos");
        var site = D("Projects", "Website");
        var (w, vm) = await OpenMacAsync(site, D("Backup", "Website 2026-10"));
        Cursor(vm.Left, "README.md");
        await SettleAsync(6);
        var background = Flat(w);

        // the hex editor (the Lister's Ctrl+E): a byte typed over, the change marked
        var lister = new ListerWindow(new ListerRequest([new LocalEntryReader().Read(Path.Combine(site, "assets", "logo.png"))], 0, vm.Tools));
        lister.View.AskSaveBytes = _ => Task.FromResult(SaveChoice.Discard);
        await ShotAsync(background, lister, "hex-editor.png", 1200, 760, async () =>
        {
            await WaitUntilAsync(() => lister.View.Entry is not null && lister.View.Loading is { IsCompleted: true });
            Assert.True(await lister.View.StartEditingAsync());
            await SettleAsync(4);
            lister.KeyTextInput("4e43");
            await SettleAsync(6);
        });

        // Add to pool
        var pool = new AddToPoolDialog(new AddToPoolRequest(
            [("README.md", false), ("index.html", false), ("styles.css", false), ("assets", true)],
            [new PoolChoice("Website release", 14, 1, true), new PoolChoice("Default Pool", 3, 0, false), new PoolChoice("To review", 6, 0, false)],
            _ => null, "Pool 4"));
        await ShotAsync(background, pool, "add-to-pool.png", 560, 600);

        // the welcome tour
        var tour = new WelcomeTourWindow(WelcomeTour.Steps(vm.Hotkeys.GestureFor));
        await ShotAsync(background, tour, "welcome-tour.png", 720, 560);

        // the install window of a disk image
        var install = new InstallAppWindow(new InstallAppRequest
        {
            Title = "NextCommander",
            ImagePath = D("Downloads", "NextCommander-26.12.dmg"),
            Items = [Path.Combine(_settingsDir, "volume", "NextCommander.app")],
            TargetFolder = "/Applications",
        });
        await ShotAsync(background, install, "install-app.png", 600, 560);
        w.Close();
    }

    /// <summary>The main window as a background (its see-through parts over the desktop color).</summary>
    private static Bitmap Flat(Window window, bool dark = false)
    {
        var frame = window.CaptureRenderedFrame()!;
        var result = new RenderTargetBitmap(new PixelSize(Width, Height));
        using (var ctx = result.CreateDrawingContext())
        {
            ctx.FillRectangle(new SolidColorBrush(Color.Parse(dark ? "#2a2c33" : "#dfe3ea")), new Rect(0, 0, Width, Height));
            ctx.DrawImage(frame, new Rect(0, 0, Width, Height));
            Lights(ctx, 0, 31);
        }
        return result;
    }

    /// <summary>The window's close / minimize / zoom buttons, which the system draws in the title bar.</summary>
    private static void Lights(DrawingContext ctx, double x, double centerY)
    {
        foreach (var (i, color) in new[] { (0, "#ff5f57"), (1, "#febc2e"), (2, "#28c840") })
        {
            ctx.DrawEllipse(new SolidColorBrush(Color.Parse(color)), new Pen(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), 0.5),
                new Point(x + 20 + i * 20, centerY), 6, 6);
        }
    }

    /// <summary>A window over the main window as macOS draws it: rounded, a title bar with the three lights, a soft shadow.</summary>
    private static Bitmap ComposeMac(Bitmap background, Bitmap window, string title, bool dark)
    {
        const double bar = 30;
        var size = window.Size;
        var x = Math.Round((Width - size.Width) / 2);
        var y = Math.Round((Height - size.Height - bar) / 2);
        var result = new RenderTargetBitmap(new PixelSize(Width, Height));
        using (var ctx = result.CreateDrawingContext())
        {
            ctx.DrawImage(background, new Rect(0, 0, Width, Height));
            ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), new Rect(0, 0, Width, Height));
            for (var i = 1; i <= 24; i++)
            {
                ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(20 - i * 0.8), 0, 0, 0)), null,
                    new Rect(x - i, y - i + 12, size.Width + 2 * i, size.Height + bar + 2 * i), 12 + i, 12 + i);
            }
            var frame = new Rect(x, y, size.Width, size.Height + bar);
            using (ctx.PushClip(new RoundedRect(frame, 12)))
            {
                ctx.FillRectangle(new SolidColorBrush(Color.Parse(dark ? "#2d2d2f" : "#ececec")), frame);
                var text = new FormattedText(title, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.SemiBold),
                    13, new SolidColorBrush(Color.Parse(dark ? "#e5e5e7" : "#3c3c43")));
                ctx.DrawText(text, new Point(x + (size.Width - text.Width) / 2, y + (bar - text.Height) / 2));
                Lights(ctx, x, y + bar / 2);
                ctx.DrawImage(window, new Rect(x, y + bar, size.Width, size.Height));
            }
            ctx.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(dark ? (byte)90 : (byte)50, 0, 0, 0)), 1), frame, 12, 12);
        }
        return result;
    }
}
