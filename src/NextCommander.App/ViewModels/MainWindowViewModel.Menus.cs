using System.Reflection;
using NextCommander.Core.Commands;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>Commands behind the Show, Net, Configuration, Start and Help menus.</summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Executables for Show > Programs.</summary>
    public const string ProgramsMask = "*.exe *.com *.bat *.cmd *.ps1 *.msi *.sh *.app *.AppImage *.py *.jar";

    /// <summary>Native handle of the main window (dialogs owned by it).</summary>
    public IntPtr WindowHandle { get; set; }

    /// <summary>The main window should store its size and the split now (Configuration > Save position).</summary>
    public event EventHandler? SavePositionRequested;

    public bool VerticalPanels
    {
        get => _settings.VerticalPanels;
        set
        {
            if (_settings.VerticalPanels != value)
            {
                _settings.VerticalPanels = value;
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Configuration > Dark&lt;-&gt;Normal check mark.</summary>
    public bool IsDarkTheme => Services.ColorThemes.IsDark;

    /// <summary>The command line can be used: hidden while the internal terminal is open (it takes the commands then).</summary>
    public bool CommandLineAvailable => _settings.ShowCommandLine && !IsTerminalOpen && IsFilesPage;

    /// <summary>
    /// The command line is shown: in the macOS look only while it is used (text in it, or the focus), like the template's
    /// "typing a command" state; typed letters still go to it through <see cref="CommandLineAvailable"/>.
    /// </summary>
    public bool ShowCommandLine => CommandLineAvailable && (!Services.MacLook.On || CommandLineText.Length > 0 || CommandLineFocused);

    /// <summary>The focus is in the command line (the window sets it).</summary>
    public bool CommandLineFocused
    {
        get => _commandLineFocused;
        set
        {
            if (SetProperty(ref _commandLineFocused, value))
            {
                OnPropertyChanged(nameof(ShowCommandLine));
            }
        }
    }

    private bool _commandLineFocused;

    partial void OnCommandLineTextChanged(string value) => OnPropertyChanged(nameof(ShowCommandLine));

    /// <summary>The internal terminal is shown (the window sets it).</summary>
    public bool IsTerminalOpen
    {
        get => _isTerminalOpen;
        set
        {
            if (SetProperty(ref _isTerminalOpen, value))
            {
                OnPropertyChanged(nameof(ShowCommandLine));
            }
        }
    }

    private bool _isTerminalOpen;

    /// <summary>
    /// The files page is shown (the window sets it): the function keys and the command line work on the panels and are
    /// hidden on the other pages (options, synchronize, the maximized terminal ...; the user's request, 22 November 2026).
    /// </summary>
    public bool IsFilesPage
    {
        get => _isFilesPage;
        set
        {
            if (SetProperty(ref _isFilesPage, value))
            {
                OnPropertyChanged(nameof(ShowCommandLine));
                OnPropertyChanged(nameof(ShowFunctionKeys));
            }
        }
    }

    private bool _isFilesPage = true;

    /// <summary>Main window font (family, size) — the window applies it to its own resources.</summary>
    public (string Family, double Size) MainFont => (_settings.MainFontFamily, _settings.MainFontSize);

    /// <summary>Layout: drive buttons on, but one bar for both panels.</summary>
    public bool FlatDriveButtons => _settings.FlatDriveButtons;

    /// <summary>Connection menu check marks (bound directly: AppSettings does not notify).</summary>
    public bool ShowAdminShares => _settings.ShowAdminShares;

    /// <summary>PC link: this computer shares its folders (Net > Share with PC link, check mark).</summary>
    public bool LinkSharing => _settings.LinkSharing;

    public bool ShowSharedDriveBar => _settings.ShowDriveButtons && !_settings.TwoDriveBars && !Services.MacLook.SidebarShown(_settings);

    /// <summary>The macOS look is on (Show > Sidebar is offered then).</summary>
    public bool IsMacLook => Services.MacLook.On;

    /// <summary>The macOS look's sidebar is shown (Show > Sidebar check mark).</summary>
    public bool ShowMacSidebar => Services.MacLook.SidebarShown(_settings);

    /// <summary>Raised when the sidebar is switched on or off (the window shows or hides it).</summary>
    public event EventHandler? MacSidebarToggled;

    /// <summary>nc_ToggleSidebar: the macOS look's sidebar shown or hidden; the drive buttons take its place while it is hidden.</summary>
    public void ToggleMacSidebar()
    {
        _settings.MacSidebar = !_settings.MacSidebar;
        SaveSettings();
        OnPropertyChanged(nameof(ShowMacSidebar));
        OnPropertyChanged(nameof(ShowSharedDriveBar));
        foreach (var tab in LeftSide.Tabs.Concat(RightSide.Tabs))
        {
            tab.NotifyLayoutSettings();
        }
        MacSidebarToggled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Display > Show help texts (tool tips).</summary>
    public bool ShowToolTips => _settings.ShowToolTips;

    /// <summary>The F-key row (never in the macOS look: the toolbar and the menu bar take its place).</summary>
    public bool ShowFunctionKeys => _settings.ShowFunctionKeys && IsFilesPage && !Services.MacLook.On;

    public bool ShowMenuIcons => _settings.ShowMenuIcons;

    /// <summary>macOS: the main menu in the system's menu bar (else in the window).</summary>
    public bool UseMacMenuBar => _settings.UseMacMenuBar || Services.MacLook.On; // always in the macOS look (user's request, 12 December 2026)

    /// <summary>The window's theme changed (Configuration > Dark&lt;-&gt;Normal check mark).</summary>
    public void NotifyThemeChanged() => OnPropertyChanged(nameof(IsDarkTheme));

    private void RegisterMenuCommands(CommandRegistry c)
    {
        // Show
        c.Register("nc_SrcComments", "Show with comments column (Ctrl+Shift+F2)", ToggleCommentsView);
        c.Register("nc_SrcUnsorted", "Unsorted (Ctrl+F7)", () => ActivePanel.SetSort(SortColumn.Unsorted));
        c.Register("nc_SrcNegOrder", "Reversed order", () => ActivePanel.ReverseSort());
        c.Register("nc_SrcAllFiles", "All files (Ctrl+F10)", () => ActivePanel.TypeFilter = null);
        c.Register("nc_SrcExecs", "Programs only (Ctrl+F11)", () => ActivePanel.TypeFilter = ProgramsMask);
        c.Register("nc_SrcAutoColumns", "Columns by folder (automatic view mode)", () => ActivePanel.ChooseColumnSet(null));
        c.Register("nc_SrcLastFilter", "Last custom filter", () => ActivePanel.TypeFilter = _settings.LastTypeFilter);
        c.Register("nc_SrcUserSpec", "Custom file filter (Ctrl+F12)", _ => CustomTypeFilterAsync());
        c.Register("nc_SrcOnlySelected", "Only selected files", () => ActivePanel.ShowOnlySelected());
        c.Register("nc_VerticalPanels", "Arrange panels vertically", () => VerticalPanels = !VerticalPanels);

        // Net
        c.Register("nc_NetConnect", "Map network drive", _ => NetworkDialogAsync(connect: true));
        c.Register("nc_NetDisconnect", "Disconnect network drive", _ => NetworkDialogAsync(connect: false));
        c.Register("nc_NetShareDir", "Share current folder", _ => ShareDialogAsync());
        c.Register("nc_NetUnshareDir", "Unshare directory", _ => ShareDialogAsync());
        c.Register("nc_SwitchAdminShares", "Show admin shares", () =>
        {
            _settings.ShowAdminShares = !_settings.ShowAdminShares;
            OnPropertyChanged(nameof(ShowAdminShares));
        });
        c.Register("nc_LinkConnect", "PC link: the computers connected by a cable or the network that share folders",
            _ => ActivePanel.NavigateAsync(NextCommander.Vfs.Remote.Link.LinkFileSystemProvider.Root));
        c.Register("nc_LinkShare", "PC link: share the folders of the settings with other computers (on / off)", _ => ToggleLinkSharingAsync());
        c.Register("nc_SshTunnels", "SSH tunnels: ports forwarded through a saved SSH connection", ShowSshTunnels);
        c.Register("nc_SshKeys", "SSH keys: the key pairs of this computer and the trusted servers", ShowSshKeys);
        c.Register("nc_NetworkTools", "Network tools: ping, port scan, Wake-on-LAN", ShowNetworkTools);
        c.Register("nc_FtpNewConnection", "Connect by address (Ctrl+N)", _ => QuickConnectAsync());
        c.Register("nc_FtpDownloadList", "Download the addresses in the list", _ => DownloadFromListAsync());

        // Configuration
        c.Register("nc_ButtonConfig", "Edit button bar", _ => EditButtonBarAsync(vertical: false));
        c.Register("nc_VertButtonConfig", "Edit vertical button bar", _ => EditButtonBarAsync(vertical: true));
        c.Register("nc_ResetButtonBar", "Reset button bar to the default buttons", _ => ResetButtonBarAsync(vertical: false));
        c.Register("nc_ResetVertButtonBar", "Reset vertical button bar to the default buttons", _ => ResetButtonBarAsync(vertical: true));
        // settings are never edited as JSON, so the command opens the Configuration window
        c.Register("nc_EditConfig", "Edit settings file directly", _ => ShowSettingsAsync());
        c.Register("nc_SwitchDarkNormal", "Dark <-> normal", ToggleDark);
        c.Register("nc_SetColorScheme", "Color theme (name of the theme file, e.g. dark; system: follow the operating system; no parameter: system colors)", p =>
        {
            SetColorScheme(p);
            return Task.CompletedTask;
        });
        c.Register("nc_SavePosition", "Save window position", () =>
        {
            SavePositionRequested?.Invoke(this, EventArgs.Empty);
            SaveSettings(complete: true);
        });
        c.Register("nc_SaveSettings", "Save settings", () => SaveSettings(complete: true));

        // Start, Help
        c.Register("nc_ConfigStartMenu", "Change start menu", _ => ShowSettingsAsync("Start menu"));
        c.Register("nc_Keyboard", "Keyboard shortcuts", _ => ExecuteAsync("nc_CommandBrowser"));
        c.Register("nc_WelcomeTour", "Welcome tour: the main keys, page by page", _ => ShowWelcomeTourAsync());
        c.Register("nc_About", "About", _ => AboutAsync());
    }

    /// <summary>Help > Welcome tour: the main keys with the keys the commands have now.</summary>
    public Task ShowWelcomeTourAsync() => _dialogs.ShowWelcomeTourAsync(Services.WelcomeTour.Steps(Hotkeys.GestureFor));

    /// <summary>
    /// The first start (no settings file yet): the welcome tour once. Marked as shown before it opens, so it is not
    /// shown again whether it is finished or skipped; written with the settings.
    /// </summary>
    public async Task ShowWelcomeTourAtFirstStartAsync()
    {
        if (_settings.WelcomeTourShown)
        {
            return;
        }
        _settings.WelcomeTourShown = true;
        await ShowWelcomeTourAsync();
        SaveSettings();
    }

    /// <summary>Show > Comments: a column set with the descript.ion comments; again: back to the automatic columns.</summary>
    private void ToggleCommentsView()
    {
        const string name = "Comments";
        if (string.Equals(ActivePanel.ActiveColumnSet?.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            ActivePanel.ChooseColumnSet(null);
            return;
        }
        if (!_settings.ColumnSets.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            _settings.ColumnSets.Add(new Core.Columns.ColumnSet { Name = name, Columns = [new() { Field = "comment.text", Width = 320 }] });
        }
        ActivePanel.ViewMode = PanelViewMode.Full;
        ActivePanel.ChooseColumnSet(name);
    }

    private async Task CustomTypeFilterAsync()
    {
        var mask = await _dialogs.PromptAsync("Custom file filter", "Files to show (e.g. *.txt *.log | *.bak):",
            ActivePanel.TypeFilter ?? _settings.LastTypeFilter ?? "*.*");
        if (mask is null)
        {
            return;
        }
        if (!string.IsNullOrWhiteSpace(mask) && mask.Trim() is not ("*" or "*.*"))
        {
            _settings.LastTypeFilter = mask.Trim();
        }
        ActivePanel.TypeFilter = mask;
    }

    /// <summary>
    /// nc_LinkShare: sharing on or off. Without a shared folder the configuration opens on its PC link page first (the
    /// folders are chosen there); sharing goes on when one is set.
    /// </summary>
    private async Task ToggleLinkSharingAsync()
    {
        if (!_settings.LinkSharing && (Link?.UsableShares.Count ?? 0) == 0)
        {
            await _dialogs.ShowMessageAsync("PC link", "Choose the folders to share first (Configuration > Operation > PC link).");
            await ShowSettingsAsync("PC link");
            if ((Link?.UsableShares.Count ?? 0) == 0)
            {
                return;
            }
            _settings.LinkSharing = true; // folders chosen: what the command was for
        }
        else
        {
            _settings.LinkSharing = !_settings.LinkSharing;
        }
        OnPropertyChanged(nameof(LinkSharing));
        if (Link is { } link)
        {
            await link.ApplyAsync();
            if (link.Problem is { } problem)
            {
                await _dialogs.ShowMessageAsync("PC link", $"Sharing could not start: {problem}");
            }
        }
        SaveSettings();
    }

    private async Task NetworkDialogAsync(bool connect)
    {
        var shown = connect ? _platform.ShowNetworkConnectDialog(WindowHandle) : _platform.ShowNetworkDisconnectDialog(WindowHandle);
        if (!shown)
        {
            await _dialogs.ShowMessageAsync(connect ? "Network connections" : "Disconnect network drives",
                "On this system network drives are connected with the system's mount tools (e.g. an smb:// address or mount).");
            return;
        }
        ActivePanel.RefreshDrives();
        OtherPanel.RefreshDrives();
    }

    private async Task ShareDialogAsync()
    {
        if (ActivePanel.CurrentPath is not { IsLocal: true } path || !_platform.ShowSharingDialog(path.Path))
        {
            await _dialogs.ShowMessageAsync("Sharing", "Folder sharing is not supported on this system or at this location.");
        }
    }

    /// <summary>Net > FTP new connection: connect to a typed address without saving it (also WebDAV and S3).</summary>
    private async Task QuickConnectAsync()
    {
        var text = await _dialogs.PromptAsync("Connect by address", "Address (sftp://, scp://, ftp://, ftps://, davs:// or dav:// (WebDAV), smb:// (Windows share), s3://, azblob:// or azfile:// (Azure) — user@server:port/path; for S3 the user is the access key, for Azure the storage account; the path is bucket/folder. http:// and https:// open a web server's folder listing (read only). For Google Drive, OneDrive, Dropbox and Box use Network > New connection):", "sftp://");
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }
        await OpenAddressAsync(text);
    }

    /// <summary>
    /// Opens a server's address (sftp://, smb:// ...) in the active panel, or a session (rdp://, telnet:// ...) in its client
    /// (Connect by address; Connect of an open port in the network tools).
    /// </summary>
    public async Task OpenAddressAsync(string text)
    {
        if (!VfsPath.TryParse(text.Trim(), out var path) || path!.IsLocal)
        {
            await _dialogs.ShowMessageAsync("Connect by address", $"Address not understood: {text}");
            return;
        }
        if (RemoteProtocols.FromScheme(path.Scheme) is { IsSession: true })
        {
            // rdp://, telnet://: a saved connection to the same address, else one made from it
            var typed = RemoteConnection.FromAuthority(path.Scheme, path.Authority);
            typed.Name = typed.Host;
            await OpenSessionAsync(_settings.Connections.FirstOrDefault(c => c.Protocol == typed.Protocol && c.Authority == typed.Authority) ?? typed);
            return;
        }
        await ActivePanel.NavigateAsync(path);
    }

    /// <summary>Net > FTP download from list: a text file with one address per line (http, https, ftp, sftp).</summary>
    private async Task DownloadFromListAsync()
    {
        if (ActivePanel.CurrentPath is not { } target)
        {
            return;
        }
        var file = await _dialogs.PickOpenFileAsync("Download list");
        if (file is null)
        {
            return;
        }
        var lines = (await File.ReadAllLinesAsync(file)).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
        var http = HttpDownloadJob.ParseUrls(string.Join('\n', lines.Where(l => l.StartsWith("http", StringComparison.OrdinalIgnoreCase))));
        var remote = new List<VfsEntry>();
        foreach (var line in lines.Where(l => !l.StartsWith("http", StringComparison.OrdinalIgnoreCase)))
        {
            if (VfsPath.TryParse(line, out var path) && !path!.IsLocal
                && await _registry.Resolve(path).GetEntryAsync(path, CancellationToken.None) is { } entry)
            {
                remote.Add(entry);
            }
        }
        if (http.Count + remote.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Download list", "No downloadable address found in the list.");
            return;
        }
        if (http.Count > 0)
        {
            await DownloadAsync(http, target);
        }
        if (remote.Count > 0)
        {
            var job = new CopyMoveJob(_registry, remote, target, move: false, Configured(new CopyOptions())) { Interaction = new Services.UiJobInteraction(_dialogs) };
            await RunJobAsync(job, queue: false, source: null, remote);
        }
    }

    /// <summary>Dark theme file ("dark") &lt;-&gt; system colors; a light theme file switches to the dark one.</summary>
    private void ToggleDark()
    {
        _settings.ColorThemeFile = IsDarkTheme ? string.Empty : ColorTheme.DarkThemeId;
        App.ApplyAppearance(_settings);
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(ColorThemeFile));
    }

    /// <summary>Color theme file in effect (empty: system colors).</summary>
    public string ColorThemeFile => _settings.ColorThemeFile;

    /// <summary>"nc_SetColorScheme dark" (a theme file name), "nc_SetColorScheme" or "nc_SetColorScheme System" for the system colors.</summary>
    private void SetColorScheme(string? parameter)
    {
        var id = parameter?.Trim() ?? string.Empty;
        var follow = id.Equals(ColorTheme.SystemThemeId, StringComparison.OrdinalIgnoreCase) || id.Equals("Default", StringComparison.OrdinalIgnoreCase)
            || id.Equals("Auto", StringComparison.OrdinalIgnoreCase);
        var system = id.Length == 0 || id.Equals("Light", StringComparison.OrdinalIgnoreCase);
        if (!follow && !system && Services.ColorThemes.Find(id) is null)
        {
            return;
        }
        _settings.ColorThemeFile = follow ? ColorTheme.SystemThemeId : system ? string.Empty : Services.ColorThemes.Find(id)!.Id;
        App.ApplyAppearance(_settings);
        OnPropertyChanged(nameof(ColorThemeFile));
        OnPropertyChanged(nameof(IsDarkTheme));
    }

    /// <summary>Start menu entries (Configuration > Change start menu).</summary>
    public IReadOnlyList<ButtonDefinition> StartMenu => _settings.StartMenu;

    private async Task AboutAsync()
    {
        var assembly = typeof(MainWindowViewModel).Assembly;
        var copyright = assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;
        var os = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})";
        var info = new Views.Dialogs.AboutInfo(
            NextCommander.Core.Tools.UpdateChecker.DisplayVersion(assembly),
            copyright,
            Environment.Version.ToString(),
            typeof(Avalonia.Application).Assembly.GetName().Version?.ToString(3) ?? "?",
            os,
            Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
            _store.Directory,
            Views.Dialogs.AboutInfo.BuiltInComponents,
            () => CheckForUpdatesAsync(interactive: true),
            folder => ActivePanel.NavigateAsync(VfsPath.Local(folder)));
        await _dialogs.ShowAboutAsync(info);
    }
}
