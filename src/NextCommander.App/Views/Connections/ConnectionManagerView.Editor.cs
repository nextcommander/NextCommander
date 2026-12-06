using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.App.Services.Icons;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;

namespace NextCommander.App.Views.Connections;

public sealed partial class ConnectionManagerView
{
    /// <summary>The connection types: their name, a line about them and their group in the type choice.</summary>
    private static readonly (RemoteProtocol Protocol, string Name, string Description, string Group)[] s_types =
    [
        (RemoteProtocol.Sftp, "SFTP", "File transfer over SSH", "Servers"),
        (RemoteProtocol.Scp, "SCP", "SSH servers without SFTP (routers, small devices)", "Servers"),
        (RemoteProtocol.Ftp, "FTP", "Plain FTP (not encrypted)", "Servers"),
        (RemoteProtocol.FtpsExplicit, "FTPS", "FTP with explicit TLS", "Servers"),
        (RemoteProtocol.FtpsImplicit, "FTPS (implicit)", "FTP with implicit TLS (port 990)", "Servers"),
        (RemoteProtocol.WebDavs, "WebDAV", "Nextcloud, ownCloud, SharePoint, NAS (HTTPS)", "Servers"),
        (RemoteProtocol.WebDav, "WebDAV (HTTP)", "WebDAV without encryption", "Servers"),
        (RemoteProtocol.Smb, "SMB", "Windows shares, Samba, NAS", "Local network"),
        (RemoteProtocol.Nfs, "NFS", "Unix and Linux servers, NAS (NFSv3)", "Local network"),
        (RemoteProtocol.Link, "PC link", "Another computer running NextCommander, over a cable (USB, Ethernet) or the network", "Local network"),
        (RemoteProtocol.S3, "Amazon S3", "S3 and compatible stores (MinIO, R2, Wasabi, B2 ...)", "Cloud storage"),
        (RemoteProtocol.AzureBlob, "Azure Blob", "Azure Blob Storage", "Cloud storage"),
        (RemoteProtocol.AzureFiles, "Azure Files", "The file shares of an Azure storage account", "Cloud storage"),
        (RemoteProtocol.Swift, "OpenStack Swift", "OpenStack clouds (OVHcloud, Infomaniak ...), Rackspace Cloud Files", "Cloud storage"),
        (RemoteProtocol.GoogleDrive, "Google Drive", "My Drive, shared with me, shared drives", "Cloud drives"),
        (RemoteProtocol.OneDrive, "OneDrive", "Personal, work or school; SharePoint sites", "Cloud drives"),
        (RemoteProtocol.Dropbox, "Dropbox", "Your Dropbox", "Cloud drives"),
        (RemoteProtocol.Box, "Box", "Your Box account", "Cloud drives"),
        (RemoteProtocol.Rdp, "Remote desktop (RDP)", "The desktop of a Windows computer, in the system's RDP client", "Remote sessions"),
        (RemoteProtocol.Telnet, "Telnet", "A text session in the internal terminal (routers, switches, old systems)", "Remote sessions"),
        (RemoteProtocol.Ssh, "SSH", "A shell on a server in the internal terminal", "Remote sessions"),
        (RemoteProtocol.Vnc, "VNC", "The screen of another computer, in a VNC viewer", "Remote sessions"),
        (RemoteProtocol.Rsh, "rsh / rlogin", "Old Unix hosts without SSH, in the internal terminal (not encrypted)", "Remote sessions"),
        (RemoteProtocol.Serial, "Serial port", "The console of a switch, router, server or board over a serial cable, in the internal terminal", "Remote sessions"),
    ];

    private static readonly (string Name, string Color)[] s_colors =
    [
        ("No color", ""), ("Red (production)", "#ED4245"), ("Yellow (test)", "#F0B232"), ("Green", "#3BA55D"), ("Blue", "#4C8DFF"), ("Purple", "#9B59B6"),
    ];

    public static string TypeName(RemoteProtocol protocol) => s_types.First(t => t.Protocol == protocol).Name;

    /// <summary>The connection types (the wizard's cards): protocol, name, a line about it, its group.</summary>
    internal static IReadOnlyList<(RemoteProtocol Protocol, string Name, string Description, string Group)> Types => s_types;

    /// <summary>How to set up a connection of its type (translated; empty: nothing to say).</summary>
    internal static string NoteOf(RemoteConnection c) => Note(c) is { Length: > 0 } note ? Core.Localization.Localizer.T(note) : string.Empty;

    /// <summary>The place of a type in the type list (the order of the groups in the connections menu).</summary>
    public static int TypeOrder(RemoteProtocol protocol) => Array.FindIndex(s_types, t => t.Protocol == protocol);

    /// <summary>The width of the footer buttons (Test, Duplicate, Delete, Save, Connect).</summary>
    public const double FooterButtonWidth = 96;

    private TextBox? _nameBox;
    private TextBlock? _address;
    private TextBlock _problem = NewProblem();
    private CancellationTokenSource? _testCts;

    private static TextBlock NewProblem() => new() { Foreground = new SolidColorBrush(Color.Parse("#ED4245")), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };

    /// <summary>The problem shown under the editor (tests).</summary>
    public string? ProblemText => _problem.Text;

    /// <summary>The tab shown (kept when another connection is selected).</summary>
    private int _tab;

    /// <summary>F2: the name of the shown connection (in place of its title) or folder, ready to type.</summary>
    public void FocusName()
    {
        if (Current is { } c && _title is not null)
        {
            StartRename(c);
            return;
        }
        _nameBox?.Focus();
        _nameBox?.SelectAll();
    }

    private void ShowProblem(string problem)
    {
        _problem.Text = Core.Localization.Localizer.T(problem);
        _problem.IsVisible = true;
    }

    private static readonly IBrush s_problemBrush = new SolidColorBrush(Color.Parse("#ED4245"));

    /// <summary>The fields of the shown connection that are checked: the field, its input and the line for its problem.</summary>
    private readonly List<(ConnectionField Field, Control Input, TextBlock Message)> _marks = [];

    /// <summary>The fields with a problem of the shown connection (tests).</summary>
    public IReadOnlyList<ConnectionField> MarkedFields => [.. _marks.Where(m => m.Message.IsVisible).Select(m => m.Field)];

    /// <summary>
    /// A field that is checked (user's request, 18 November 2026): a red * after the caption when it must be filled in
    /// for the type, and what is wrong with it in red under it (its input framed in red).
    /// </summary>
    private Control Checked(string caption, Control control, ConnectionField field, bool required = true, string? note = null)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        head.Children.Add(new TextBlock { Text = caption, FontSize = 12, Opacity = 0.7 });
        if (required)
        {
            var star = new TextBlock { Text = "*", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = s_problemBrush, Classes = { "noloc" } };
            ToolTip.SetTip(star, "Required");
            head.Children.Add(star);
        }
        var message = new TextBlock { FontSize = 11, Foreground = s_problemBrush, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var panel = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 14, 12) };
        panel.Children.AddRange([head, control, message]);
        if (note is not null)
        {
            panel.Children.Add(new TextBlock { Text = note, FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
        }
        _marks.Add((field, control, message));
        return panel;
    }

    /// <summary>Shows the problems of the connection at its fields.</summary>
    private void MarkFields(RemoteConnection c)
    {
        var problems = ConnectionChecks.Problems(c);
        foreach (var (field, input, message) in _marks)
        {
            var problem = problems.FirstOrDefault(p => p.Field == field);
            message.Text = problem is null ? string.Empty : Core.Localization.Localizer.T(problem.Text);
            message.IsVisible = problem is not null;
            foreach (var box in Avalonia.LogicalTree.LogicalExtensions.GetSelfAndLogicalDescendants(input).OfType<TextBox>())
            {
                box.Classes.Set(Dialogs.SettingsView.InvalidJsonClass, problem is not null);
            }
        }
    }

    /// <summary>The editor's tab of a field (General, Login, Advanced, Proxy).</summary>
    private static int TabOf(ConnectionField field) => field switch
    {
        ConnectionField.Host or ConnectionField.Port => 0,
        ConnectionField.User or ConnectionField.ClientId or ConnectionField.ClientSecret or ConnectionField.KeyFile => 1,
        ConnectionField.Proxy => 3,
        _ => 2,
    };

    /// <summary>
    /// The connection cannot be saved or used yet: its problems are marked at their fields, the tab of the first one is
    /// shown with the focus in it, and the first problem under the editor.
    /// </summary>
    private void ShowProblems(RemoteConnection c)
    {
        if (ConnectionChecks.Problems(c) is not [var first, ..])
        {
            return;
        }
        if (ReferenceEquals(Current, c))
        {
            var tab = TabOf(first.Field);
            if (tab != _tab || !_marks.Any(m => m.Field == first.Field))
            {
                // its tab, built again (a field that came with a changed setting, such as the key file)
                _tab = tab;
                ShowDetail();
            }
            else
            {
                MarkFields(c);
            }
            if (_marks.FirstOrDefault(m => m.Field == first.Field).Input is { } input)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    var box = Avalonia.LogicalTree.LogicalExtensions.GetSelfAndLogicalDescendants(input).OfType<InputElement>().FirstOrDefault(e => e.Focusable);
                    (box ?? input).Focus();
                }, Avalonia.Threading.DispatcherPriority.Loaded);
            }
        }
        ShowProblem(first.Text);
    }

    /// <summary>Builds the right side for the selected row: home, a folder or a connection.</summary>
    private void ShowDetail()
    {
        _problem = NewProblem();
        _marks.Clear();
        _footerLeft.Children.Clear();
        _footerRight.Children.Clear();
        _title = null;
        _renaming = null;
        Remember();
        var page = new StackPanel { MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(32, 22, 32, 28) };
        switch (Selected)
        {
            case null:
                page.Children.Add(Home());
                _bottom.Content = null;
                break;
            case { Folder: { } folder }:
                page.Children.Add(FolderDetail(folder));
                _bottom.Content = null;
                break;
            case { Connection: { } c }:
                page.Children.Add(ConnectionDetail(c));
                MarkFields(c);
                UpdateDirty(c);
                break;
        }
        _detail.Content = page;
        UpdateActionBar();
        UpdateNav();
        UpdateSideExtras();
    }

    // ---------------------------------------------------------------- the location bar and the history

    private readonly List<string> _history = [];
    private readonly List<string> _ahead = [];
    private string? _place;
    private bool _travelling;

    /// <summary>Where the page is: "home", "new" or a row's key.</summary>
    private string PlaceKey => _wizard is not null ? "new" : Selected?.Key ?? "home";

    /// <summary>The page shown becomes a step of the history (Back goes to the one before).</summary>
    private void Remember()
    {
        var key = PlaceKey;
        if (_travelling || key == _place)
        {
            _place = key;
            return;
        }
        if (_place is not null && _place != "new")
        {
            _history.Add(_place);
            if (_history.Count > 50)
            {
                _history.RemoveAt(0);
            }
            _ahead.Clear();
        }
        _place = key;
    }

    private bool Exists(string key) => key == "home" || BuildAllRows().Any(r => r.Key == key);

    /// <summary>Every row, with the folders open (to find a row of the history that a closed folder hides).</summary>
    private List<Row> BuildAllRows()
    {
        var rows = new List<Row>();
        void Walk(string folder, int depth)
        {
            var (folders, connections) = ConnectionFolders.ChildrenOf(_settings, folder);
            foreach (var sub in folders)
            {
                rows.Add(new Row(sub, null, depth));
                Walk(sub, depth + 1);
            }
            rows.AddRange(connections.Select(c => new Row(null, c, depth)));
        }
        Walk(string.Empty, 0);
        return rows;
    }

    private void Travel(string key)
    {
        _travelling = true;
        try
        {
            _place = key;
            if (key == "home")
            {
                _tree.SelectedItem = null;
                ShowDetail();
                return;
            }
            var row = BuildAllRows().First(r => r.Key == key);
            if (row.Connection is { } c)
            {
                Reveal(c);
            }
            else
            {
                Reveal(null, row.Folder);
            }
        }
        finally
        {
            _travelling = false;
        }
        UpdateNav();
    }

    /// <summary>Alt+Left, the back button: the page before.</summary>
    public void GoBack()
    {
        if (_wizard is { } wizard)
        {
            // the new connection's details: back to its types; the types: back to where it was opened
            if (wizard.Step == WizardStep.Details)
            {
                wizard.Back();
                UpdateNav();
            }
            else
            {
                wizard.Close();
            }
            return;
        }
        while (_history.Count > 0)
        {
            var key = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (Exists(key) && key != PlaceKey)
            {
                _ahead.Add(PlaceKey);
                Travel(key);
                return;
            }
        }
        UpdateNav();
    }

    /// <summary>Alt+Right, the forward button.</summary>
    public void GoForward()
    {
        while (_ahead.Count > 0)
        {
            var key = _ahead[^1];
            _ahead.RemoveAt(_ahead.Count - 1);
            if (Exists(key) && key != PlaceKey)
            {
                _history.Add(PlaceKey);
                Travel(key);
                return;
            }
        }
        UpdateNav();
    }

    /// <summary>Alt+Home, Home of the side: recently used and quick connect.</summary>
    public void GoHome()
    {
        _wizard?.Close();
        if (Selected is not null)
        {
            _tree.SelectedItem = null;
        }
        else
        {
            ShowDetail();
        }
        FocusSelectedRow(); // nothing selected: the search (the row that had the focus keeps no frame)
    }

    /// <summary>The location bar: Home › folders › the name (• while unsaved), or Home › New connection › its name.</summary>
    private void UpdateNav()
    {
        _backButton.IsEnabled = _history.Any(Exists) || _wizard is not null;
        _forwardButton.IsEnabled = _ahead.Any(Exists);
        _crumbs.Children.Clear();
        void Part(string text, bool current, Action? go = null, bool noloc = true)
        {
            if (_crumbs.Children.Count > 0)
            {
                _crumbs.Children.Add(ConnectionLook.Muted(new TextBlock { Text = "›", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0), Classes = { "noloc" } }, 3));
            }
            var label = new TextBlock { Text = text, FontSize = 13, FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260, VerticalAlignment = VerticalAlignment.Center };
            if (!current)
            {
                ConnectionLook.Muted(label);
            }
            if (noloc)
            {
                label.Classes.Add("noloc");
            }
            if (go is null)
            {
                label.Margin = new Thickness(6, 0);
                _crumbs.Children.Add(label);
                return;
            }
            var button = new Button { Content = label, Padding = new Thickness(7, 0), Height = 28, MinHeight = 28, VerticalAlignment = VerticalAlignment.Center, Classes = { "tb", "ghost" } };
            button.Click += (_, _) => go();
            _crumbs.Children.Add(button);
        }
        var home = PlaceKey == "home";
        Part(Core.Localization.Localizer.T(OverviewTitle), home, home ? null : GoHome);
        if (_wizard is { } wizard)
        {
            Part(Core.Localization.Localizer.T("New connection"), wizard.Step == WizardStep.Type, wizard.Step == WizardStep.Type ? null : wizard.ShowTypes);
            if (wizard.Step == WizardStep.Details)
            {
                Part(wizard.Title, true);
            }
            return;
        }
        var folderPath = Selected switch
        {
            { Folder: { } f } => ConnectionFolders.ParentOf(f),
            { Connection: { } c } => c.Folder.Trim('/'),
            _ => string.Empty,
        };
        var path = string.Empty;
        foreach (var part in folderPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            path = ConnectionFolders.Join(path, part);
            var target = path;
            Part(part, false, () => Reveal(null, target));
        }
        if (Selected is { Folder: { } folder })
        {
            Part(ConnectionFolders.NameOf(folder), true);
        }
        else if (Current is { } current)
        {
            Part(current.Name + (_dirty ? " •" : string.Empty), true);
        }
    }

    // ---------------------------------------------------------------- home

    /// <summary>
    /// Home (nothing selected): the first start (no connections yet) shows how to begin: an address to paste, the common
    /// types, every type, import from another program; later the recently used connections and an address to paste.
    /// </summary>
    private Control Home()
    {
        var panel = new StackPanel();
        var detect = new TextBlock { FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, MinHeight = 18 };
        var address = ConnectionWizard.AddressBox(detect, text =>
        {
            if (ConnectionWizard.Describe(text ?? string.Empty) is null)
            {
                return false;
            }
            _ = NewConnectionAsync(address: text);
            return true;
        });
        static TextBlock Caption(string text, double top = 22) => ConnectionLook.GroupTitle(text, new Thickness(2, top, 0, 8));
        if (_settings.Connections.Count == 0)
        {
            var hero = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 8) };
            var badge = new Border { Width = 72, Height = 72, CornerRadius = new CornerRadius(18), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14), Child = GlyphIcon("MiPlug", 32) };
            badge[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ConnAccentSoft");
            hero.Children.AddRange([
                badge,
                new TextBlock { Text = "Connect to your first server", FontSize = 24, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                ConnectionLook.Muted(new TextBlock { Text = "Servers, network shares, cloud storage and remote desktops in one place. Saved connections open in a panel like a local drive.", FontSize = 13.5, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 560, Margin = new Thickness(0, 6, 0, 20) }),
            ]);
            address.MaxWidth = 560;
            detect.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.AddRange([hero, address, detect]);
            panel.Children.Add(Caption("Or start with a common type"));
            var common = new CardGrid { MinColumnWidth = 220 };
            foreach (var type in s_types.Where(t => ConnectionLook.IsCommon(t.Protocol)))
            {
                common.Children.Add(ConnectionWizard.TypeCard(type.Protocol, type.Name, type.Description, p => _ = NewConnectionAsync(p), showCommon: false));
            }
            panel.Children.Add(common);
            var all = new Button { Content = Core.Localization.Localizer.T("See all {0} types").Replace("{0}", s_types.Length.ToString(System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal), Tag = "See all types", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0), Classes = { "tb", "ghost", "noloc" } };
            all[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ConnAccent");
            all.Click += (_, _) => _ = NewConnectionAsync();
            panel.Children.Add(all);
            panel.Children.Add(Caption("Moving from another program?", 26));
            var imports = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
            foreach (var (name, import) in Importers())
            {
                var button = new Button { Content = name, Tag = name, Classes = { "tb" }, Height = 30, MinHeight = 30, Padding = new Thickness(12, 0) };
                button.Click += async (_, _) => await import();
                imports.Children.Add(button);
            }
            panel.Children.Add(imports);
            return panel;
        }
        panel.Children.Add(new TextBlock { Text = "Connections", FontSize = 24, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(ConnectionLook.Muted(new TextBlock { Text = "Choose a connection on the left, or connect to one right away.", FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) }));
        panel.Children.Add(Caption("Recently used", 10));
        var recent = new CardGrid { MinColumnWidth = 200 };
        foreach (var c in _settings.Connections.OrderByDescending(c => c.LastUsed ?? DateTime.MinValue).ThenByDescending(c => c.Favorite).Take(4))
        {
            var tile = ConnectionLook.Tile(c.Protocol, 32, _request.IsConnected(c));
            tile.Margin = new Thickness(0, 0, 10, 0);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.AddRange([
                new TextBlock { Text = c.Name, FontWeight = FontWeight.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } },
                ConnectionLook.Muted(new TextBlock { Text = _request.IsConnected(c) ? Core.Localization.Localizer.T("Connected") : LastUsedText(c), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } }, 3),
            ]);
            var row = new DockPanel();
            DockPanel.SetDock(tile, Dock.Left);
            row.Children.AddRange([tile, text]);
            var card = new Button { Content = row, Padding = new Thickness(12, 10), VerticalContentAlignment = VerticalAlignment.Center, Classes = { "conncard" } };
            ToolTip.SetTip(card, Core.Localization.Localizer.T("Connect to {0}").Replace("{0}", c.Name, StringComparison.Ordinal));
            var connection = c;
            card.Click += (_, _) => Connect([connection], right: false);
            recent.Children.Add(card);
        }
        panel.Children.Add(recent);
        panel.Children.Add(Caption("Connect to an address"));
        panel.Children.AddRange([address, detect]);
        return panel;
    }

    /// <summary>"Today 09:42", "Yesterday", "12 Nov", "Never".</summary>
    private static string LastUsedText(RemoteConnection c)
    {
        if (c.LastUsed is not { } when)
        {
            return Core.Localization.Localizer.T("Never used");
        }
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        return when.Date == DateTime.Today ? Core.Localization.Localizer.T("Today {0}").Replace("{0}", when.ToString("t", culture), StringComparison.Ordinal)
            : when.Date == DateTime.Today.AddDays(-1) ? Core.Localization.Localizer.T("Yesterday")
            : when.ToString("d MMM", culture);
    }

    /// <summary>The header: icon, the name (editable), a line under it.</summary>
    private Control Header(Control icon, string name, string description, Action<string> rename)
    {
        _nameBox = new TextBox { Text = name, FontSize = 16, FontWeight = FontWeight.SemiBold, Classes = { "noloc" }, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        _nameBox.TextChanged += (_, _) => rename(_nameBox.Text ?? string.Empty);
        _address = new TextBlock { Text = description, Opacity = 0.65, Margin = new Thickness(7, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
        var text = new StackPanel();
        text.Children.AddRange([_nameBox, _address]);
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        icon.Margin = new Thickness(0, 0, 12, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        header.Children.AddRange([icon, text]);
        return header;
    }

    private static Control Crumb(string folder) => new TextBlock
    {
        Text = "📍 " + folder.Replace("/", " › ", StringComparison.Ordinal), FontSize = 11, Opacity = 0.6, Margin = new Thickness(0, 0, 0, 6), Classes = { "noloc" },
        IsVisible = folder.Length > 0,
    };

    /// <summary>An action of the bar above the editor: its icon and text (Tag: the text, for tests); all in the accent color (user's request, 20 November 2026).</summary>
    private Button FooterButton(string text, Action click, bool accent = false, bool right = false, string? icon = null, bool danger = false)
    {
        _ = right;
        object content = text;
        if (icon is not null && IconPacks.Glyph(icon, IconPacks.Current) is { } geometry)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            _ = danger;
            IBrush brush = Brushes.White;
            row.Children.AddRange([new Viewbox { Width = 14, Height = 14, Child = IconPacks.Draw(geometry, brush) }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }]);
            content = row;
        }
        var button = new Button { Content = content, Tag = text, Classes = { "tb" }, Padding = new Thickness(12, 0), MinHeight = 32 };
        if (accent)
        {
            button.Classes.Add("primary");
        }
        else if (content is StackPanel withIcon)
        {
            foreach (var shape in withIcon.Children.OfType<Viewbox>().Select(v => v.Child).OfType<Avalonia.Controls.Shapes.Shape>())
            {
                shape[!Avalonia.Controls.Shapes.Shape.FillProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SystemControlForegroundBaseHighBrush");
            }
        }
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A footer button: left ones in order, right ones from the right edge inwards (the first added is rightmost).</summary>
    private void AddFooter(Button button, bool right)
    {
        if (right)
        {
            _footerRight.Children.Insert(0, button);
        }
        else
        {
            _footerLeft.Children.Add(button);
        }
    }

    // ---------------------------------------------------------------- folder

    private Control FolderDetail(string folder)
    {
        var connections = ConnectionFolders.ConnectionsIn(_settings, folder);
        var (subfolders, direct) = ConnectionFolders.ChildrenOf(_settings, folder);
        var color = ConnectionFolders.ColorOf(_settings, folder);
        var panel = new StackPanel();
        var icon = GlyphIcon("MiFolderOpen", 40, color.Length > 0 ? new SolidColorBrush(Color.Parse(color)) : new SolidColorBrush(Color.Parse("#E0A526")));
        panel.Children.Add(Header(icon, ConnectionFolders.NameOf(folder),
            CountText(connections.Count, "1 connection", "{0} connections") + " · " + CountText(subfolders.Count, "1 subfolder", "{0} subfolders"), name =>
            {
                var target = ConnectionFolders.Join(ConnectionFolders.ParentOf(folder), name.Trim());
                if (name.Trim().Length > 0 && !name.Contains('/', StringComparison.Ordinal) && ConnectionFolders.Move(_settings, folder, target))
                {
                    _expanded.Remove(folder);
                    _expanded.Add(target);
                    folder = target;
                    _refreshing = true;
                    try
                    {
                        _tree.ItemsSource = BuildRows();
                        _tree.SelectedItem = Rows.FirstOrDefault(r => r.Folder == target);
                    }
                    finally
                    {
                        _refreshing = false;
                    }
                }
            }));
        var colors = new ComboBox { ItemsSource = s_colors.Select(c => c.Name).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(s_colors, c => c.Color == color)), MinWidth = 200 };
        colors.SelectionChanged += (_, _) =>
        {
            ConnectionFolders.SetColor(_settings, folder, s_colors[Math.Max(0, colors.SelectedIndex)].Color);
            RefreshTree();
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 16) };
        actions.Children.AddRange([ConnectionLook.Detached(_footerLeft), ConnectionLook.Detached(_footerRight)]);
        panel.Children.Add(actions);
        panel.Children.Add(Field("Color label", colors));
        panel.Children.Add(ConnectionLook.GroupTitle("Content"));
        var cards = new CardGrid { MinColumnWidth = 220 };
        foreach (var sub in subfolders)
        {
            var subColor = ConnectionFolders.ColorOf(_settings, sub);
            cards.Children.Add(Card(GlyphIcon("MiFolderOpen", 20, new SolidColorBrush(Color.Parse(subColor.Length > 0 ? subColor : "#E0A526"))), ConnectionFolders.NameOf(sub),
                CountText(ConnectionFolders.ConnectionsIn(_settings, sub).Count, "1 connection", "{0} connections"), () => Reveal(null, sub), mono: false));
        }
        foreach (var c in direct)
        {
            cards.Children.Add(Card(ConnectionLook.Tile(c.Protocol, 32, _request.IsConnected(c)), c.Name, ConnectionChecks.Address(c), () => Reveal(c)));
        }
        panel.Children.Add(cards.Children.Count > 0 ? cards : ConnectionLook.Muted(new TextBlock { Text = "Empty folder: drag connections here." }, 3));
        AddFooter(FooterButton("New connection", () => _ = NewConnectionAsync(folder: folder), icon: "MiPlus"), right: false);
        AddFooter(FooterButton("New subfolder", () => NewFolder(folder), icon: "MiFolderOpen"), right: false);
        AddFooter(FooterButton("Delete", () => _ = DeleteAsync(Selected!), icon: "MiTrash", danger: true), right: false);
        var usable = connections.Where(c => ConnectionChecks.Problem(c) is null).ToList();
        var all = FooterButton($"Connect to all ({usable.Count})", () => Connect(usable, right: false), accent: true, right: true, icon: "MiPlug");
        all.IsEnabled = usable.Count > 0;
        AddFooter(all, right: true);
        return panel;
    }

    /// <summary>A card of a folder's content: its icon, name and a line under it (the address of a connection).</summary>
    private static Button Card(Control icon, string title, string subtitle, Action click, bool mono = true)
    {
        icon.Margin = new Thickness(0, 0, 10, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        var line = ConnectionLook.Muted(new TextBlock { Text = subtitle, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } }, 3);
        if (mono)
        {
            line.FontFamily = ConnectionLook.Mono;
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.AddRange([new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13, Classes = { "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis }, line]);
        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.AddRange([icon, text]);
        var card = new Button { Content = row, Padding = new Thickness(12, 10), VerticalContentAlignment = VerticalAlignment.Center, Classes = { "conncard" } };
        card.Click += (_, _) => click();
        return card;
    }

    /// <summary>"1 connection", "3 connections" (the English text of each is its key).</summary>
    private static string CountText(int count, string one, string many) => count == 1
        ? Core.Localization.Localizer.T(one)
        : Core.Localization.Localizer.T(many).Replace("{0}", count.ToString(System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal);

    private void Rename(RemoteConnection c, string name)
    {
        c.Name = name;
        RefreshTree();
    }

    // ---------------------------------------------------------------- connection

    private Control ConnectionDetail(RemoteConnection c)
    {
        var panel = new StackPanel();
        var type = s_types.First(t => t.Protocol == c.Protocol);
        var connected = _request.IsConnected(c);

        // the header: tile, the name (click or F2: rename), the address and its state; the actions on the right
        var tile = ConnectionLook.Tile(c.Protocol, 48, connected);
        tile.Margin = new Thickness(0, 0, 14, 0);
        tile.VerticalAlignment = VerticalAlignment.Top;
        _title = new ContentControl { Content = TitleText(c) };
        _address = ConnectionLook.Muted(new TextBlock { Text = ConnectionChecks.Address(c), FontFamily = ConnectionLook.Mono, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } });
        var pill = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var pillText = new TextBlock { FontSize = 11.5, FontWeight = FontWeight.Medium, Classes = { "noloc" } };
        if (connected)
        {
            pillText.Text = "● " + Core.Localization.Localizer.T("Connected");
            pillText[!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ConnOk");
            pill[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ConnOkBack");
        }
        else
        {
            pillText.Text = type.Name;
            ConnectionLook.Muted(pillText);
            pill[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("ConnSelected");
        }
        pill.Child = pillText;
        var addressLine = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(pill, Dock.Right);
        addressLine.Children.AddRange([pill, _address]);
        addressLine.HorizontalAlignment = HorizontalAlignment.Left;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.AddRange([_title, addressLine]);

        var star = new ToggleButton { Content = "★", IsChecked = c.Favorite, Classes = { "connstar", "noloc" } };
        ToolTip.SetTip(star, c.Favorite ? "Remove from favorites" : "Add to favorites");
        star.Click += (_, _) =>
        {
            c.Favorite = !c.Favorite; // a click (or a key) changes it once
            star.IsChecked = c.Favorite;
            ToolTip.SetTip(star, c.Favorite ? "Remove from favorites" : "Add to favorites");
            RefreshTree();
        };
        var more = ConnectionLook.IconButton("⋯", "Rename, duplicate, copy the address, delete", 32, 16);
        more.Click += (_, _) => ShowConnectionMenu(c, more);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Top };
        actions.Children.AddRange([star, more, FooterButton("Test", () => _ = TestAsync(c), icon: "MiRefresh"),
            FooterButton(connected ? "Open in panel" : "Connect", () => Connect([c], right: false), accent: true, icon: "MiPlug")]);
        if (connected)
        {
            ((Button)actions.Children[^1]).Tag = "Connect";
        }
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.AddRange([tile, actions, titles]);
        panel.Children.Add(head);

        if (_tests.TryGetValue(c, out var test))
        {
            panel.Children.Add(ConnectionLook.Banner((test.Ok ? "✓ " : "✗ ") + test.Text, test.Ok ? "ok" : "problem"));
        }
        if (ConnectionLook.IsUnencrypted(c.Protocol))
        {
            panel.Children.Add(ConnectionLook.Banner(Core.Localization.Localizer.T("This type is not encrypted: the password travels as readable text. Use an encrypted type if the server offers one."), "problem"));
        }
        if (Note(c) is { Length: > 0 } note)
        {
            panel.Children.Add(ConnectionLook.Banner(Core.Localization.Localizer.T(note)));
        }
        var tabs = new TabControl { Classes = { "conntabs" } };
        TabItem Tab(string header, Control content) => new() { Header = header, Content = content };
        tabs.Items.Add(Tab("General", General(c)));
        tabs.Items.Add(Tab("Login", Login(c)));
        tabs.Items.Add(Tab("Advanced", Advanced(c)));
        if (c.Protocol == RemoteProtocol.Rdp)
        {
            // a remote desktop's own pages (user's request, 19 November 2026)
            tabs.Items.Add(Tab("Display", Fields([.. RdpDisplay(c)])));
            tabs.Items.Add(Tab("Local resources", Fields([.. RdpResources(c)])));
            tabs.Items.Add(Tab("Experience", Fields([.. RdpExperience(c)])));
        }
        if (HasProxy(c.Protocol))
        {
            tabs.Items.Add(Tab("Proxy", ProxyTab(c)));
        }
        tabs.Items.Add(Tab("Log", LogTab(c)));
        tabs.SelectedIndex = Math.Min(_tab, tabs.Items.Count - 1);
        tabs.SelectionChanged += (_, _) => _tab = Math.Max(0, tabs.SelectedIndex);
        panel.Children.Add(tabs);
        panel.Children.Add(_problem);

        // a change to any field: the bar of unsaved changes follows
        void Touched(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
            Avalonia.Threading.Dispatcher.UIThread.Post(() => UpdateDirty(c), Avalonia.Threading.DispatcherPriority.Background);
        panel.AddHandler(TextBox.TextChangedEvent, Touched, handledEventsToo: true);
        panel.AddHandler(ToggleButton.IsCheckedChangedEvent, Touched, handledEventsToo: true);
        panel.AddHandler(SelectingItemsControl.SelectionChangedEvent, Touched, handledEventsToo: true);
        return panel;
    }

    /// <summary>The connection's ⋯ menu: rename, duplicate, copy the address, its files, export, forget the password, delete.</summary>
    private void ShowConnectionMenu(RemoteConnection c, Control anchor) => ConnectionMenu(c).Open(anchor);

    /// <summary>The items of a connection's ⋯ menu (tests use them without opening it).</summary>
    public ContextMenu ConnectionMenu(RemoteConnection c)
    {
        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Rename", "connections.rename", () => StartRename(c), "F2"));
        menu.Items.Add(MenuItem("Duplicate", "connections.duplicate", () => Duplicate(c), "Ctrl+D"));
        menu.Items.Add(MenuItem("Copy address", "connections.copy", () =>
        {
            _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(ConnectionChecks.Address(c));
            Toast("Address copied (without the password)");
        }));
        if (c.Protocol == RemoteProtocol.Rdp)
        {
            menu.Items.Add(MenuItem("Files (SMB)", "connections.files", () => Connect([SmbOf(c)], right: false)));
        }
        if (c.Protocol == RemoteProtocol.Ssh)
        {
            // the files of an SSH session's computer: a saved SFTP connection, else the same login over SFTP
            menu.Items.Add(MenuItem("Files (SFTP)", "connections.files", () => Connect([c.FilesOverSsh(_settings.Connections)], right: false)));
        }
        menu.Items.Add(MenuItem("Forget the saved password", "connections.forget", () =>
        {
            _ = _request.ForgetPassword(c);
            Toast("The saved password is forgotten");
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Delete", "connections.delete", () => _ = DeleteAsync(Selected!), "Delete"));
        return menu;
    }

    // ---------------------------------------------------------------- the name in the header

    private ContentControl? _title;
    private RemoteConnection? _renaming;

    /// <summary>The name as a title: a click (or F2) changes it in place.</summary>
    private Control TitleText(RemoteConnection c)
    {
        var name = new TextBlock { Text = c.Name, FontSize = 22, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Cursor = new Cursor(StandardCursorType.Ibeam), Classes = { "noloc" } };
        ToolTip.SetTip(name, "Click to rename (F2)");
        name.PointerPressed += (_, _) => StartRename(c);
        var pen = new Button { Content = "✎", Width = 28, Height = 28, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
        ToolTip.SetTip(pen, "Rename (F2)");
        pen.Click += (_, _) => StartRename(c);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        row.Children.AddRange([name, pen]);
        return row;
    }

    /// <summary>The name ready to type in place of the title (Enter keeps it, Esc goes back).</summary>
    private void StartRename(RemoteConnection c)
    {
        if (_title is null)
        {
            return;
        }
        _renaming = c;
        var box = _nameBox = new TextBox { Text = c.Name, FontSize = 19, FontWeight = FontWeight.SemiBold, MinHeight = 38, MinWidth = 260, Classes = { "noloc" } };
        Avalonia.Automation.AutomationProperties.SetName(box, "Connection name");
        var note = new TextBlock { Text = "Enter to save · Esc to cancel", FontSize = 11.5, Opacity = 0.6, Margin = new Thickness(0, 4, 0, 2) };
        box.TextChanged += (_, _) =>
        {
            var text = box.Text?.Trim() ?? string.Empty;
            var twin = text.Length > 0 ? _settings.Connections.FirstOrDefault(o => !ReferenceEquals(o, c) && o.Folder == c.Folder && string.Equals(o.Name, text, StringComparison.OrdinalIgnoreCase)) : null;
            note.Text = Core.Localization.Localizer.T(text.Length == 0 ? "A name can't be empty."
                : twin is not null ? "Another connection in this folder has this name. You can still save it." : "Enter to save · Esc to cancel");
            note.Foreground = text.Length == 0 ? ConnectionLook.Problem : twin is not null ? ConnectionLook.Warning : null;
        };
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                StopRename(commit: true);
            }
        };
        var ok = FooterButton("Save", () => StopRename(commit: true), accent: true);
        ok.Tag = "Save name";
        var cancel = FooterButton("Cancel", () => StopRename(commit: false));
        var row = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0) };
        buttons.Children.AddRange([ok, cancel]);
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.AddRange([buttons, box]);
        var stack = new StackPanel();
        stack.Children.AddRange([row, note]);
        _title.Content = stack;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        }, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Ends renaming: the name typed (not empty) is kept, or the old one stays.</summary>
    private void StopRename(bool commit)
    {
        if (_renaming is not { } c || _title is null)
        {
            return;
        }
        var text = _nameBox?.Text?.Trim() ?? string.Empty;
        _renaming = null;
        if (commit && text.Length == 0)
        {
            Toast("A name can't be empty");
            return;
        }
        if (commit && text != c.Name)
        {
            var old = c.Name;
            c.Name = text;
            Toast(Core.Localization.Localizer.T("Renamed to “{0}”").Replace("{0}", text, StringComparison.Ordinal));
            _ = old;
            RefreshTree();
            UpdateDirty(c);
        }
        _title.Content = TitleText(c);
        UpdateNav();
        FocusSelectedRow();
    }

    // ---------------------------------------------------------------- unsaved changes

    private RemoteConnection? _snapshotOf;
    private string? _snapshot;
    private bool _dirty;

    /// <summary>Whether the shown connection has changes not saved yet (tests).</summary>
    public bool HasUnsavedChanges => _dirty;

    private static readonly System.Text.Json.JsonSerializerOptions s_snapshotJson = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private static string Snapshot(RemoteConnection c) => System.Text.Json.JsonSerializer.Serialize(c, s_snapshotJson);

    /// <summary>The bar of unsaved changes: shown while the connection differs from its saved state (Discard, Save).</summary>
    private void UpdateDirty(RemoteConnection c)
    {
        if (!ReferenceEquals(_snapshotOf, c))
        {
            _snapshotOf = c;
            _snapshot = Snapshot(c);
        }
        var dirty = ReferenceEquals(Current, c) && Snapshot(c) != _snapshot;
        if (dirty == _dirty && (_bottom.Content is not null) == dirty)
        {
            return;
        }
        _dirty = dirty;
        if (!dirty)
        {
            _bottom.Content = null;
            UpdateNav();
            return;
        }
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        dot[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SystemControlHighlightAccentBrush");
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.AddRange([dot, new TextBlock { Text = "Unsaved changes", FontSize = 13, Opacity = 0.8 }]);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.AddRange([FooterButton("Discard", () => Discard(c)), FooterButton("Save", Save, accent: true, icon: "MiSave")]);
        _bottom.Content = ConnectionLook.BottomBar(left, right);
        UpdateNav();
    }

    /// <summary>Discard: the connection as it was saved last.</summary>
    public void Discard(RemoteConnection c)
    {
        if (!ReferenceEquals(_snapshotOf, c) || _snapshot is null
            || System.Text.Json.JsonSerializer.Deserialize<RemoteConnection>(_snapshot, s_snapshotJson) is not { } saved)
        {
            return;
        }
        foreach (var property in typeof(RemoteConnection).GetProperties().Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0))
        {
            property.SetValue(c, property.GetValue(saved));
        }
        _dirty = false;
        _bottom.Content = null;
        RefreshTree();
        ShowDetail();
        Toast("Changes discarded");
    }

    /// <summary>
    /// The files of a remote desktop's computer: a saved SMB connection to the same server, else one made from it (the
    /// same user; its password is asked when it connects).
    /// </summary>
    public RemoteConnection SmbOf(RemoteConnection rdp) =>
        _settings.Connections.FirstOrDefault(s => s.Protocol == RemoteProtocol.Smb && s.Host.Equals(rdp.Host, StringComparison.OrdinalIgnoreCase))
        ?? new RemoteConnection { Name = rdp.Host, Protocol = RemoteProtocol.Smb, Host = rdp.Host, User = rdp.User, Proxy = rdp.Proxy };

    /// <summary>The changed connection: the tree row and the address under the name follow.</summary>
    private void Changed(RemoteConnection c)
    {
        _problem.Text = string.Empty;
        _tests.Remove(c);
        if (ReferenceEquals(Current, c))
        {
            MarkFields(c);
        }
        if (_address is not null && ReferenceEquals(Current, c))
        {
            _address.Text = Core.Localization.Localizer.T(s_types.First(t => t.Protocol == c.Protocol).Description) + " · " + ConnectionChecks.Address(c);
        }
        RefreshTree();
    }

    /// <summary>A labeled field; <paramref name="wide"/> fields take the whole row, others half of it.</summary>
    private static Control Field(string caption, Control control, string? note = null)
    {
        var panel = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 14, 12) };
        panel.Children.Add(new TextBlock { Text = caption, FontSize = 12, Opacity = 0.7 });
        panel.Children.Add(control);
        if (note is not null)
        {
            panel.Children.Add(new TextBlock { Text = note, FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
        }
        return panel;
    }

    /// <summary>Fields in two columns (a null starts a new row; a field alone in its row takes it whole).</summary>
    private Grid Fields(params Control?[] fields)
    {
        var columns = _narrow ? 1 : 2;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(_narrow ? "*" : "*,*"), Margin = new Thickness(0, 12, 0, 0) };
        var row = 0;
        var column = 0;
        var rows = new List<List<Control>> { new() };
        foreach (var field in fields)
        {
            if (field is null)
            {
                rows.Add([]);
                continue;
            }
            if (rows[^1].Count == columns)
            {
                rows.Add([]);
            }
            rows[^1].Add(field);
        }
        foreach (var line in rows.Where(r => r.Count > 0))
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            column = 0;
            foreach (var field in line)
            {
                Grid.SetRow(field, row);
                Grid.SetColumn(field, column++);
                Grid.SetColumnSpan(field, line.Count == 1 ? columns : 1);
                grid.Children.Add(field);
            }
            row++;
        }
        return grid;
    }

    private static TextBox Text(string? value, Action<string> set, string? placeholder = null, bool noloc = true)
    {
        var box = new TextBox { Text = value, PlaceholderText = placeholder };
        if (noloc)
        {
            box.Classes.Add("noloc");
        }
        // TextChanged also comes (later) for the first text: only a change by the user counts
        var typed = false;
        box.TextChanged += (_, _) =>
        {
            if (typed || (box.Text ?? string.Empty) != (value ?? string.Empty))
            {
                typed = true;
                set(box.Text ?? string.Empty);
            }
        };
        return box;
    }

    private static CheckBox Check(string text, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 0, 14, 10) };
        box.IsCheckedChanged += (_, _) => set(box.IsChecked == true);
        return box;
    }

    private static ComboBox Choice(IReadOnlyList<string> items, int selected, Action<int> set)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = Math.Max(0, selected), HorizontalAlignment = HorizontalAlignment.Stretch };
        box.SelectionChanged += (_, _) => set(Math.Max(0, box.SelectedIndex));
        return box;
    }

    private TextBox Number(int value, Action<int> set, string placeholder)
    {
        var initial = value > 0 ? value.ToString(CultureInfo.InvariantCulture) : string.Empty;
        var box = new TextBox { Text = initial, PlaceholderText = placeholder, Classes = { "noloc" } };
        var typed = false;
        box.TextChanged += (_, _) =>
        {
            var text = box.Text?.Trim() ?? string.Empty;
            if (!typed && text == initial)
            {
                return; // the first text, not a change
            }
            typed = true;
            if (text.Length == 0)
            {
                set(0);
            }
            else if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 0 and <= 65535)
            {
                set(n);
            }
            else
            {
                ShowProblem("Enter a whole number.");
            }
        };
        return box;
    }

    private static bool IsSsh(RemoteProtocol p) => p is RemoteProtocol.Sftp or RemoteProtocol.Scp or RemoteProtocol.Ssh;

    private static bool IsFtp(RemoteProtocol p) => p is RemoteProtocol.Ftp or RemoteProtocol.FtpsExplicit or RemoteProtocol.FtpsImplicit;

    private static bool IsAzure(RemoteProtocol p) => p is RemoteProtocol.AzureBlob or RemoteProtocol.AzureFiles;

    // ---------------------------------------------------------------- tabs

    private Control General(RemoteConnection c)
    {
        var fields = new List<Control?>();
        var presets = ConnectionPresets.For(c.Protocol);
        TextBox? host = null;
        if (presets.Count > 0)
        {
            var names = new[] { Core.Localization.Localizer.T("Other (enter the server)") }.Concat(presets.Select(p => p.Name)).ToList();
            fields.Add(Field("Service", Choice(names, 0, i =>
            {
                if (i > 0 && i <= presets.Count)
                {
                    var preset = presets[i - 1];
                    var automatic = c.Name.StartsWith("New ", StringComparison.Ordinal) || c.Name == TypeName(c.Protocol) || c.Name == c.Host || presets.Any(p => p.Name == c.Name);
                    c.Host = preset.Host;
                    c.Port = preset.Port;
                    c.Region = preset.Region;
                    c.S3VirtualHost = preset.VirtualHost;
                    c.PlainHttp = preset.PlainHttp;
                    if (c.Protocol == RemoteProtocol.Swift)
                    {
                        c.SwiftAuthPath = preset.SwiftAuthPath;
                        c.SwiftApiKey = preset.SwiftApiKey;
                    }
                    c.InitialPath = ConnectionPresets.StartFolder(preset, c.User);
                    if (automatic) // a name of its own stays
                    {
                        c.Name = preset.Name;
                    }
                    ShowDetail(); // the fields with the service's values, and its note
                }
            })));
            fields.Add(null);
        }
        if (IsFtp(c.Protocol))
        {
            var kinds = new[] { RemoteProtocol.FtpsExplicit, RemoteProtocol.FtpsImplicit, RemoteProtocol.Ftp };
            fields.Add(Field("Encryption", Choice(["Explicit TLS (recommended)", "Implicit TLS (port 990)", "None (not secure)"], Array.IndexOf(kinds, c.Protocol), i =>
            {
                c.Protocol = kinds[i];
                Changed(c);
            })));
            fields.Add(Field("Mode", Check("Passive mode", c.Passive, v =>
            {
                c.Passive = v;
                _tab = 0;
                ShowDetail(); // the active mode ports of the Advanced tab follow
            })));
            fields.Add(null);
        }
        if (c.Protocol == RemoteProtocol.Serial)
        {
            fields.Add(Checked("Serial port", SerialPortBox(c), ConnectionField.Host, note: Core.Localization.Localizer.T("COM3 on Windows; /dev/ttyUSB0, /dev/ttyACM0 on Linux; /dev/cu.usbserial-... on macOS.")));
            fields.Add(Field("Speed (bits per second)", Choice([.. s_baudRates.Select(b => b.ToString(CultureInfo.InvariantCulture))],
                Math.Max(0, Array.IndexOf(s_baudRates, c.BaudRate)), i =>
                {
                    c.BaudRate = s_baudRates[i];
                    Changed(c);
                })));
            return Fields([.. fields]);
        }
        if (!c.IsCloudDrive)
        {
            host = Text(c.Host, v =>
            {
                c.Host = v.Trim();
                Changed(c);
            }, c.Protocol switch
            {
                RemoteProtocol.S3 => "s3.eu-central-1.amazonaws.com",
                RemoteProtocol.AzureBlob => "account.blob.core.windows.net",
                RemoteProtocol.AzureFiles => "account.file.core.windows.net",
                RemoteProtocol.Swift => "auth.cloud.example.com",
                RemoteProtocol.WebDav or RemoteProtocol.WebDavs => "cloud.example.com",
                _ => "server.example.com",
            });
            fields.Add(Checked("Server", host, ConnectionField.Host));
            if (c.Protocol != RemoteProtocol.Nfs) // NFS: the port comes from the server's portmapper
            {
                fields.Add(Checked("Port", Number(c.Port, v =>
                {
                    c.Port = v;
                    Changed(c);
                }, "default " + RemoteConnection.DefaultPort(c.Protocol)), ConnectionField.Port, required: false));
            }
        }
        if (c.Protocol == RemoteProtocol.S3)
        {
            fields.Add(Field("Region", Text(c.Region, v => c.Region = v.Trim(), Core.Localization.Localizer.T("empty: from the server name or us-east-1"))));
        }
        if (c.Protocol == RemoteProtocol.Swift)
        {
            fields.Add(Field("Identity path", Text(c.SwiftAuthPath, v =>
            {
                c.SwiftAuthPath = string.IsNullOrWhiteSpace(v) ? "/v3" : v.Trim();
                Changed(c);
            }, "/v3"), Core.Localization.Localizer.T("/v3: Keystone v3 (most clouds); /v2.0: Keystone v2 (Rackspace); /auth/v1.0: the v1 login of small installations.")));
            fields.Add(Field("Region", Text(c.Region, v => c.Region = v.Trim(), Core.Localization.Localizer.T("empty: the first one the cloud lists"))));
        }
        if (c.IsSession)
        {
            return Fields([.. fields]);
        }
        fields.Add(Field("Start folder", Text(c.InitialPath, v =>
        {
            c.InitialPath = string.IsNullOrWhiteSpace(v) ? "/" : "/" + v.Trim().Trim('/');
            Changed(c);
        }, c.Protocol switch { RemoteProtocol.S3 or RemoteProtocol.Swift => "/bucket/folder", RemoteProtocol.Smb => "/share", RemoteProtocol.Nfs => "/srv|nfs", _ => "/" })));
        return Fields([.. fields]);
    }

    private Control Login(RemoteConnection c)
    {
        var panel = new StackPanel();
        var methods = Methods(c);
        if (methods.Count > 1)
        {
            var segment = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 4) };
            foreach (var (name, active, apply) in methods)
            {
                var button = new ToggleButton { Content = name, IsChecked = active, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(0) };
                button.Click += (_, _) =>
                {
                    apply();
                    Changed(c);
                    _tab = 1;
                    ShowDetail();
                };
                segment.Children.Add(button);
            }
            panel.Children.Add(Field("Method", segment));
        }
        panel.Children.Add(Fields([.. LoginFields(c)]));
        return panel;
    }

    /// <summary>Set up the application...: the guide to the service's application id in a window of its own.</summary>
    private Control SetUpButton(RemoteConnection c)
    {
        var button = new Button { Content = "Set up the application...", Classes = { "tb" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 14, 12) };
        button.Click += async (_, _) => await SetUpApplicationAsync(c);
        return button;
    }

    /// <summary>The application guide of a connection (its fields change the connection directly); the login tab is drawn again after it.</summary>
    public async Task SetUpApplicationAsync(RemoteConnection c)
    {
        if (AppRegistrationGuides.For(c) is not { } guide)
        {
            return;
        }
        var view = new AppRegistrationView(c, guide, new AppRegistrationContext(_settings.Connections, _request.OpenUrl, _request.LoadClientSecret), () => Changed(c));
        var close = new Button { Content = "Close", Classes = { "tb", "primary" }, IsDefault = true, IsCancel = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var root = new DockPanel { Margin = new Thickness(22, 18) };
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.AddRange([close, new ScrollViewer { Content = view, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }]);
        var window = new Window
        {
            Title = Core.Localization.Localizer.T("The {0} application").Replace("{0}", guide.Name, StringComparison.Ordinal),
            Width = 680, Height = 720, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Content = root,
        };
        ConnectionLook.Apply(window);
        close.Click += (_, _) => window.Close();
        LastApplicationWindow = window;
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            await window.ShowDialog(owner);
        }
        else
        {
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            await closed.Task;
        }
        if (ReferenceEquals(Current, c))
        {
            _tab = 1;
            ShowDetail();
        }
    }

    /// <summary>The last application window opened (tests).</summary>
    public Window? LastApplicationWindow { get; private set; }

    /// <summary>The login methods of a type: name, whether it is the one in use, and how to switch to it.</summary>
    private List<(string Name, bool Active, Action Apply)> Methods(RemoteConnection c)
    {
        if (IsSsh(c.Protocol))
        {
            var key = !string.IsNullOrEmpty(c.KeyFile);
            return
            [
                ("Password", !key && !c.UseSshAgent, () => (c.KeyFile, c.UseSshAgent) = (null, false)),
                ("Key file", key, () => (c.KeyFile, c.UseSshAgent) = (c.KeyFile ?? string.Empty, false)),
                ("SSH agent", c.UseSshAgent && !key, () => (c.KeyFile, c.UseSshAgent) = (null, true)),
            ];
        }
        if (c.Protocol == RemoteProtocol.S3)
        {
            var profile = c.AwsProfile is not null;
            return
            [
                ("Access key", !profile, () => c.AwsProfile = null),
                ("AWS profile / SSO", profile, () => c.AwsProfile ??= AwsProfiles.Names() is [var first, ..] ? first : "default"),
            ];
        }
        if (IsAzure(c.Protocol))
        {
            return
            [
                ("Account key or SAS", !c.AzureEntraId, () => c.AzureEntraId = false),
                ("Microsoft Entra ID", c.AzureEntraId, () => c.AzureEntraId = true),
            ];
        }
        if (IsFtp(c.Protocol))
        {
            var anonymous = c.User is "" or "anonymous";
            return
            [
                ("Password", !anonymous, () => c.User = c.User == "anonymous" ? string.Empty : c.User),
                ("Anonymous", anonymous && c.User.Length == 0, () => c.User = string.Empty),
            ];
        }
        return [];
    }

    private List<Control?> LoginFields(RemoteConnection c)
    {
        var fields = new List<Control?>();
        TextBox User(string caption, string? placeholder = null)
        {
            var box = Text(c.User, v =>
            {
                c.User = v.Trim();
                Changed(c);
            }, placeholder);
            // an SSH login, S3's access key and Azure's account cannot be left out
            var required = IsSsh(c.Protocol) || IsAzure(c.Protocol) || c.Protocol == RemoteProtocol.S3;
            fields.Add(Checked(caption, box, ConnectionField.User, required));
            return box;
        }
        CheckBox Remember(string text) => Check(text, c.SavePassword, v => c.SavePassword = v);
        if (c.Protocol == RemoteProtocol.Link)
        {
            fields.Add(new TextBlock
            {
                Text = "No user or password: the first time both screens show the same code, and the other computer allows this one.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Opacity = 0.8,
            });
            return fields;
        }
        if (c.Protocol == RemoteProtocol.Nfs)
        {
            NfsLoginFields(c, fields.Add);
            return fields;
        }
        if (c.Protocol == RemoteProtocol.Serial)
        {
            fields.Add(new TextBlock
            {
                Text = "No login here: the device asks for its user and password in the terminal, if it has them.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
            });
            return fields;
        }
        if (c.Protocol == RemoteProtocol.Vnc)
        {
            User("User (only when the server asks for one)");
            fields.Add(null);
            fields.Add(new TextBlock { Text = "The VNC viewer asks for the password and can remember it.", TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });
            return fields;
        }
        if (c.Protocol == RemoteProtocol.Rsh)
        {
            User("User on the server", Core.Localization.Localizer.T("empty: the same as on this computer"));
            fields.Add(Field("User on this computer", Text(c.LocalUser, v => c.LocalUser = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Environment.UserName)));
            fields.Add(null);
            fields.Add(new TextBlock
            {
                Text = "No password: the server lets this computer in by its .rhosts or hosts.equiv file. rlogin asks for one in the terminal when it does not.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
            });
            return fields;
        }
        if (c.Protocol == RemoteProtocol.Telnet)
        {
            fields.Add(new TextBlock
            {
                Text = "The server asks for the user and the password in the terminal.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
            });
            return fields;
        }
        if (SharedCredential.CanUse(c) && SharedLoginChoice(c, fields))
        {
            return fields; // the shared login gives the user, the key and the password
        }
        if (c.Protocol == RemoteProtocol.Swift)
        {
            var version = NextCommander.Vfs.Remote.SwiftFileSystemProvider.AuthOf(c.SwiftAuthPath).Version;
            var credential = c.SwiftAppCredential && version == NextCommander.Vfs.Remote.SwiftFileSystemProvider.AuthVersion.V3;
            User(credential ? "Application credential id" : "User");
            if (version == NextCommander.Vfs.Remote.SwiftFileSystemProvider.AuthVersion.V3)
            {
                fields.Add(null);
                fields.Add(Check("Log in with an application credential (its id and secret)", c.SwiftAppCredential, v =>
                {
                    c.SwiftAppCredential = v;
                    Changed(c);
                    _tab = 1;
                    ShowDetail(); // its project comes with it: no project or domain
                }));
            }
            if (!credential && version != NextCommander.Vfs.Remote.SwiftFileSystemProvider.AuthVersion.V1) // a credential is bound to its project
            {
                fields.Add(Field("Project", Text(c.SwiftProject, v => c.SwiftProject = string.IsNullOrWhiteSpace(v) ? null : v.Trim(),
                    Core.Localization.Localizer.T("empty: the user's default project")), Core.Localization.Localizer.T("The project (tenant) whose containers are opened.")));
            }
            if (version == NextCommander.Vfs.Remote.SwiftFileSystemProvider.AuthVersion.V3 && !credential)
            {
                fields.Add(Field("Domain", Text(c.SwiftDomain, v => c.SwiftDomain = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), "Default")));
            }
            if (version == NextCommander.Vfs.Remote.SwiftFileSystemProvider.AuthVersion.V2)
            {
                fields.Add(null);
                fields.Add(Check("The password is an API key (Rackspace)", c.SwiftApiKey, v => c.SwiftApiKey = v));
            }
            fields.Add(null);
            fields.Add(Remember("Save password (asked on first connect)"));
            return fields;
        }
        if (c.Protocol == RemoteProtocol.Rdp)
        {
            User("User (DOMAIN\\user; empty: asked by the client)");
            fields.Add(null);
            if (NextCommander.Platform.RemoteDesktopLauncher.TakesPassword)
            {
                fields.Add(Remember("Save password (asked on first connect)"));
            }
            else
            {
                fields.Add(new TextBlock { Text = "The remote desktop client asks for the password and can remember it.", TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });
            }
            return fields;
        }
        if (c.IsCloudDrive)
        {
            User("Account name", Core.Localization.Localizer.T("e.g. personal, work (tells several accounts apart)"));
            fields.Add(Checked("Application id", Text(c.ClientId, v =>
            {
                c.ClientId = v.Trim();
                Changed(c);
            }, Core.Localization.Localizer.T("id of the registered application")), ConnectionField.ClientId));
            if (c.Protocol is RemoteProtocol.GoogleDrive or RemoteProtocol.Box)
            {
                var secret = Text(c.ClientSecret, v =>
                {
                    if (v.Length > 0 || c.ClientSecretChanged)
                    {
                        c.SetClientSecret(v);
                    }
                    Changed(c);
                }, Core.Localization.Localizer.T(c.ClientSecretSaved ? "saved in the password store" : "the client secret of the application"));
                secret.PasswordChar = '•';
                fields.Add(Checked("Client secret", secret, ConnectionField.ClientSecret, required: true));
            }
            fields.Add(null);
            fields.Add(SetUpButton(c));
            fields.Add(null);
            fields.Add(Remember("Remember the sign-in (sign in once in the browser)"));
            return fields;
        }
        if (IsSsh(c.Protocol))
        {
            User("User");
            if (c.KeyFile is not null)
            {
                var key = Text(c.KeyFile, v =>
                {
                    c.KeyFile = v.Trim();
                    Changed(c);
                }, Core.Localization.Localizer.T("OpenSSH or PuTTY private key"));
                var browse = new Button { Content = "...", Margin = new Thickness(6, 0, 0, 0) };
                browse.Click += async (_, _) =>
                {
                    if (await _request.PickFile("Private key file") is { } file)
                    {
                        key.Text = file;
                    }
                };
                var row = new DockPanel();
                DockPanel.SetDock(browse, Dock.Right);
                row.Children.AddRange([browse, key]);
                fields.Add(Checked("Private key", row, ConnectionField.KeyFile, note: Core.Localization.Localizer.T("A passphrase is asked as the password when the key has one.")));
                fields.Add(null);
                fields.Add(Remember("Save the passphrase (asked on first connect)"));
            }
            else if (c.UseSshAgent)
            {
                var agent = SshAgent.Find();
                fields.Add(null);
                fields.Add(new TextBlock
                {
                    Text = agent is not null
                        ? $"The keys of the running SSH agent are used ({agent.Name})."
                        : Core.Localization.Localizer.T("No SSH agent is running now (Windows OpenSSH agent, Pageant, or SSH_AUTH_SOCK). Without one the password is asked."),
                    TextWrapping = TextWrapping.Wrap, Opacity = 0.75,
                });
            }
            else
            {
                fields.Add(null);
                fields.Add(Remember("Save password (asked on first connect)"));
            }
            return fields;
        }
        if (c.Protocol == RemoteProtocol.S3)
        {
            if (c.AwsProfile is not null)
            {
                var names = AwsProfiles.Names();
                var shown = names.Select(n => AwsProfiles.LoadSso(n) is not null ? n + " (SSO)" : n).ToList();
                var profiles = new ComboBox { ItemsSource = shown, SelectedIndex = Math.Max(0, names.ToList().IndexOf(c.AwsProfile)), HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "noloc" } };
                profiles.SelectionChanged += (_, _) =>
                {
                    if (profiles.SelectedIndex >= 0)
                    {
                        c.AwsProfile = names[profiles.SelectedIndex];
                    }
                };
                fields.Add(Field("AWS profile", names.Count > 0 ? profiles : Text(c.AwsProfile, v => c.AwsProfile = v.Trim()),
                    Core.Localization.Localizer.T("From ~/.aws/credentials and ~/.aws/config. An SSO profile signs in in the browser when its token has run out (as aws sso login).")));
            }
            else
            {
                User("Access key id");
                fields.Add(null);
                fields.Add(Remember("Save the secret key (asked at the first login)"));
            }
            return fields;
        }
        if (IsAzure(c.Protocol))
        {
            User("Storage account");
            if (c.AzureEntraId)
            {
                fields.Add(Field("Tenant", Text(c.TenantId, v => c.TenantId = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Core.Localization.Localizer.T("empty: the account's own organization"))));
                fields.Add(Field("Application id", Text(c.ClientId, v => c.ClientId = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Core.Localization.Localizer.T("empty: the Azure CLI's application")),
                    Core.Localization.Localizer.T("The account needs a data role on the storage (Storage Blob Data / Storage File Data ...).")));
                fields.Add(null);
                fields.Add(SetUpButton(c));
                fields.Add(null);
                fields.Add(Remember("Remember the sign-in (sign in once in the browser)"));
            }
            else
            {
                fields.Add(null);
                fields.Add(Remember("Save the account key or SAS (asked at the first login)"));
            }
            return fields;
        }
        if (IsFtp(c.Protocol) && c.User.Length == 0)
        {
            fields.Add(new TextBlock { Text = "Anonymous login (user \"anonymous\").", Opacity = 0.75 });
            var named = new Button { Content = "Log in with a user instead" };
            named.Click += (_, _) =>
            {
                c.User = "user";
                _tab = 1;
                ShowDetail();
            };
            fields.Add(named);
            return fields;
        }
        User(c.Protocol == RemoteProtocol.Smb ? "User (DOMAIN\\user; empty: guest)" : "User");
        fields.Add(null);
        fields.Add(Remember("Save password (asked on first connect)"));
        return fields;
    }

    /// <summary>
    /// "Login": the connection's own user and password, or one of the shared logins (Logins... edits them). True when a
    /// shared login is chosen: it replaces the user, key and password fields.
    /// </summary>
    private bool SharedLoginChoice(RemoteConnection c, List<Control?> fields)
    {
        var logins = _settings.SharedCredentials;
        var names = new List<string> { Core.Localization.Localizer.T("Own user and password") };
        names.AddRange(logins.Select(l => l.Name));
        var current = SharedCredential.Of(c, _settings);
        var choice = new ComboBox { ItemsSource = names, SelectedIndex = current is null ? 0 : logins.IndexOf(current) + 1, HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "noloc" } };
        Avalonia.Automation.AutomationProperties.SetName(choice, "Login");
        choice.SelectionChanged += (_, _) =>
        {
            var chosen = choice.SelectedIndex > 0 ? logins[choice.SelectedIndex - 1] : null;
            if (ReferenceEquals(chosen, SharedCredential.Of(c, _settings)))
            {
                return;
            }
            SharedCredential.Use(c, chosen);
            Changed(c);
            ShowDetail();
        };
        var manage = new Button { Content = "Logins...", Margin = new Thickness(6, 0, 0, 0) };
        ToolTip.SetTip(manage, "Logins shared by several connections: a user and a password (or key) kept once");
        manage.Click += async (_, _) => await EditSharedLoginsAsync();
        var row = new DockPanel();
        DockPanel.SetDock(manage, Dock.Right);
        row.Children.AddRange([manage, choice]);
        fields.Add(Field("Login", row));
        if (current is null)
        {
            return false;
        }
        var others = SharedCredential.UsedBy(current, _settings).Count(o => !ReferenceEquals(o, c));
        var text = Core.Localization.Localizer.T("User {0}, the password (or key) of the login \"{1}\"; {2} other connections use it too.")
            .Replace("{0}", current.User, StringComparison.Ordinal).Replace("{1}", current.Name, StringComparison.Ordinal)
            .Replace("{2}", others.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);
        fields.Add(null);
        fields.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Classes = { "noloc" } });
        return true;
    }

    /// <summary>The shared logins dialog; OK gives the connections their logins' users and keys again.</summary>
    public async Task EditSharedLoginsAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }
        var dialog = new SharedLoginsDialog(_settings, _request.HasSecret, _request.StoreSecret, _request.PickFile);
        await dialog.ShowDialog(owner);
        if (dialog.Saved)
        {
            _request.Save();
            ShowDetail();
        }
    }

    private Control Advanced(RemoteConnection c)
    {
        var fields = new List<Control?>
        {
            Field("Timeout (seconds)", Number(c.TimeoutSeconds, v => c.TimeoutSeconds = v, Core.Localization.Localizer.T("default"))),
        };
        if (!c.IsSession)
        {
            fields.Add(Field("Simultaneous connections", Number(c.MaxConnections, v => c.MaxConnections = Math.Max(1, v), "3")));
        }
        if (IsSsh(c.Protocol) || IsFtp(c.Protocol) || c.Protocol == RemoteProtocol.Telnet)
        {
            fields.Add(Field("Keep-alive (seconds)", Number(c.KeepAliveSeconds, v => c.KeepAliveSeconds = v, Core.Localization.Localizer.T("off")),
                Core.Localization.Localizer.T("A small message this often keeps an idle connection from being dropped.")));
        }
        if (IsSsh(c.Protocol))
        {
            fields.Add(Checked("Jump host", Text(c.JumpHost, v =>
            {
                c.JumpHost = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
                Changed(c);
            }, "user@bastion.example.com:22"), ConnectionField.JumpHost, required: false,
                Core.Localization.Localizer.T("The connection goes through this SSH server; it logs in with the same key file, agent or password.")));
            if (c.Protocol == RemoteProtocol.Sftp)
            {
                fields.Add(Field("Request size (KB)", Number(c.SftpBufferKb, v => c.SftpBufferKb = v, "32"),
                    Core.Localization.Localizer.T("Larger requests can be faster on far servers (4 to 256).")));
            }
        }
        if (IsFtp(c.Protocol))
        {
            var encodings = FtpFileSystemProvider.Encodings;
            fields.Add(null);
            fields.Add(Field("File name encoding", Choice([.. encodings.Select(e => e.Length == 0 ? Core.Localization.Localizer.T("Automatic (UTF-8 when the server has it)") : e)],
                Array.IndexOf([.. encodings], c.FtpEncoding ?? string.Empty), i => c.FtpEncoding = encodings[i].Length == 0 ? null : encodings[i])));
            fields.Add(Field("Folder listing", Choice(["Automatic (MLSD when the server has it)", "Always LIST"], (int)c.FtpListing, i => c.FtpListing = (FtpListing)i)));
            fields.Add(Check("Show hidden files (LIST -a)", c.FtpShowHidden, v => c.FtpShowHidden = v));
            var zones = s_timeOffsets;
            fields.Add(Field("Server time zone", Choice([.. zones.Select(z => z is null ? Core.Localization.Localizer.T("UTC (or as the server tells)") : OffsetText(z.Value))],
                Math.Max(0, Array.IndexOf(zones, c.FtpTimeOffsetMinutes)), i => c.FtpTimeOffsetMinutes = zones[i]),
                Core.Localization.Localizer.T("For servers that list their local times (LIST without MLSD).")));
            var active = Text(c.FtpActivePorts, v =>
            {
                c.FtpActivePorts = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
                Changed(c);
            }, Core.Localization.Localizer.T("the program's setting"));
            active.IsEnabled = !c.Passive;
            fields.Add(Checked("Active mode ports", active, ConnectionField.ActivePorts, required: false, Core.Localization.Localizer.T("A range such as 50000-50100 (only in active mode).")));
            if (c.Protocol != RemoteProtocol.Ftp)
            {
                fields.Add(null);
                fields.Add(Check("Encrypt the data connections too", c.FtpEncryptData, v => c.FtpEncryptData = v));
            }
        }
        if (c.Protocol is RemoteProtocol.WebDav or RemoteProtocol.WebDavs)
        {
            fields.Add(Field("Authentication", Choice(["Automatic (as the server asks)", "Basic", "Digest", "NTLM", "Negotiate (Kerberos)"], (int)c.WebDavAuth, i => c.WebDavAuth = (WebDavAuth)i)));
        }
        if (c.Protocol == RemoteProtocol.S3)
        {
            TextBox? kms = null;
            fields.Add(null);
            fields.Add(Field("Server-side encryption", Choice(["Bucket default", "SSE-S3 (AES256)", "SSE-KMS"], (int)c.S3Encryption, i =>
            {
                c.S3Encryption = (S3Encryption)i;
                kms!.IsEnabled = c.S3Encryption == S3Encryption.Kms;
            })));
            kms = Text(c.KmsKeyId, v => c.KmsKeyId = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Core.Localization.Localizer.T("empty: the account's default key"));
            kms.IsEnabled = c.S3Encryption == S3Encryption.Kms;
            fields.Add(Field("KMS key", kms));
            var classes = s_storageClasses;
            fields.Add(Field("Storage class", Choice([.. classes.Select(k => k.Length == 0 ? Core.Localization.Localizer.T("Bucket default (STANDARD)") : k)],
                Math.Max(0, Array.IndexOf(classes, c.S3StorageClass ?? string.Empty)), i => c.S3StorageClass = classes[i].Length == 0 ? null : classes[i]),
                Core.Localization.Localizer.T("Of new uploads; the Glacier classes are read only after a restore.")));
            var acls = s_acls;
            fields.Add(Field("Access (ACL)", Choice([.. acls.Select(a => a.Length == 0 ? Core.Localization.Localizer.T("None (private)") : a)],
                Math.Max(0, Array.IndexOf(acls, c.S3Acl ?? string.Empty)), i => c.S3Acl = acls[i].Length == 0 ? null : acls[i])));
            fields.Add(Field("Part size (MB)", Number(c.S3PartSizeMb, v => c.S3PartSizeMb = v, "32"),
                Core.Localization.Localizer.T("Of large uploads, 5 to 5120 MB.")));
            fields.Add(null);
            fields.Add(Check("Virtual-hosted addresses (bucket.server/key)", c.S3VirtualHost, v => c.S3VirtualHost = v));
            fields.Add(Check("Requester pays (the bucket's owner does not pay the transfers)", c.S3RequesterPays, v => c.S3RequesterPays = v));
        }
        if (c.Protocol == RemoteProtocol.AzureBlob)
        {
            var tiers = s_accessTiers;
            fields.Add(Field("Access tier", Choice([.. tiers.Select(t => t.Length == 0 ? Core.Localization.Localizer.T("The account's default") : t)],
                Math.Max(0, Array.IndexOf(tiers, c.AzureAccessTier ?? string.Empty)), i => c.AzureAccessTier = tiers[i].Length == 0 ? null : tiers[i]),
                Core.Localization.Localizer.T("Of new uploads; an archived blob is read only after it is rehydrated.")));
        }
        if (c.Protocol == RemoteProtocol.S3 || IsAzure(c.Protocol) || c.Protocol == RemoteProtocol.Swift)
        {
            fields.Add(null);
            fields.Add(Check("No TLS: plain HTTP (a local MinIO or Azurite)", c.PlainHttp, v =>
            {
                c.PlainHttp = v;
                Changed(c);
            }));
        }
        if (c.Protocol == RemoteProtocol.Smb)
        {
            fields.Add(null);
            fields.Add(Check("Show the hidden administrative shares (C$, ADMIN$)", c.SmbShowHiddenShares, v => c.SmbShowHiddenShares = v));
        }
        if (c.Protocol is RemoteProtocol.GoogleDrive or RemoteProtocol.OneDrive or RemoteProtocol.Box)
        {
            fields.Add(null);
            fields.Add(Check(c.Protocol == RemoteProtocol.OneDrive
                ? "Delete permanently, not to the recycle bin (work / school accounts)"
                : "Delete permanently, not to the trash", c.DeletePermanently, v => c.DeletePermanently = v));
        }
        if (c.Protocol == RemoteProtocol.GoogleDrive)
        {
            fields.Add(Field("Google documents as", Choice(["Microsoft Office (.docx, .xlsx, .pptx)", "OpenDocument (.odt, .ods, .odp)", "PDF"], (int)c.GoogleExport, i => c.GoogleExport = (GoogleExport)i)));
        }
        if (c.Protocol == RemoteProtocol.OneDrive)
        {
            fields.Add(Check("Show SharePoint sites too (work / school account)", c.IncludeSharePoint, v => c.IncludeSharePoint = v));
        }
        if (c.Protocol == RemoteProtocol.Rdp)
        {
            RdpFields(c, fields);
        }
        if (c.Protocol == RemoteProtocol.Telnet)
        {
            TelnetFields(c, fields);
        }
        if (c.Protocol is RemoteProtocol.Ssh or RemoteProtocol.Rsh)
        {
            fields.Add(null);
            fields.Add(Field(c.Protocol == RemoteProtocol.Ssh ? "Command when it opens" : "Command", Text(c.RemoteCommand,
                v => c.RemoteCommand = string.IsNullOrWhiteSpace(v) ? null : v.Trim(),
                Core.Localization.Localizer.T(c.Protocol == RemoteProtocol.Ssh ? "e.g. tmux attach (empty: the shell only)" : "empty: a login session (rlogin)")),
                c.Protocol == RemoteProtocol.Rsh ? Core.Localization.Localizer.T("With a command: rsh runs it and shows its output (port 514); without one: rlogin (port 513).") : null));
            TerminalFields(c, fields);
        }
        if (c.Protocol == RemoteProtocol.Serial)
        {
            SerialFields(c, fields);
        }
        if (c.Protocol == RemoteProtocol.Vnc)
        {
            fields.Add(null);
            fields.Add(Check("Full screen", c.FullScreen, v => c.FullScreen = v));
            fields.Add(Check("View only (no keys or mouse sent)", c.VncViewOnly, v => c.VncViewOnly = v));
        }
        if (HasTls(c))
        {
            fields.Add(null);
            fields.Add(Field("TLS version", Choice(["Automatic (TLS 1.2 or 1.3)", "TLS 1.2 only", "TLS 1.3 only"], (int)c.TlsVersion, i => c.TlsVersion = (TlsVersion)i)));
        }
        if (HasFingerprint(c))
        {
            fields.Add(Field(IsSsh(c.Protocol) ? "Pinned host key" : "Pinned certificate", Text(c.PinnedFingerprint, v =>
                c.PinnedFingerprint = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), "SHA256:..."),
                Core.Localization.Localizer.T("Only this fingerprint is trusted; another key is refused without asking. Empty: the one accepted on first connect.")));
        }
        if (!c.IsCloudDrive && !c.IsSession && c.Protocol is not (RemoteProtocol.Sftp or RemoteProtocol.Scp or RemoteProtocol.Ftp or RemoteProtocol.WebDav or RemoteProtocol.Smb or RemoteProtocol.Nfs or RemoteProtocol.Link))
        {
            fields.Add(null);
            fields.Add(Check("Accept any certificate (not recommended)", c.AcceptAnyCertificate, v => c.AcceptAnyCertificate = v));
        }
        fields.Add(null);
        fields.Add(Check("Favorite", c.Favorite, v =>
        {
            c.Favorite = v;
            RefreshTree();
        }));
        return Fields([.. fields]);
    }

    private static readonly int?[] s_timeOffsets = [null, .. Enumerable.Range(-24, 53).Select(h => (int?)(h * 30)).Where(m => m != 0)];

    private static readonly string[] s_storageClasses = ["", "STANDARD", "INTELLIGENT_TIERING", "STANDARD_IA", "ONEZONE_IA", "GLACIER_IR", "GLACIER", "DEEP_ARCHIVE", "REDUCED_REDUNDANCY"];

    private static readonly string[] s_acls = ["", "private", "public-read", "authenticated-read", "bucket-owner-read", "bucket-owner-full-control"];

    private static readonly string[] s_accessTiers = ["", "Hot", "Cool", "Cold", "Archive"];

    private static string OffsetText(int minutes) =>
        "UTC" + (minutes < 0 ? "−" : "+") + TimeSpan.FromMinutes(Math.Abs(minutes)).ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    /// <summary>FTPS and the HTTPS types (TLS versions can be chosen).</summary>
    private static bool HasTls(RemoteConnection c) =>
        c.Protocol is RemoteProtocol.FtpsExplicit or RemoteProtocol.FtpsImplicit or RemoteProtocol.WebDavs
        || (c.Protocol == RemoteProtocol.S3 || IsAzure(c.Protocol) || c.Protocol == RemoteProtocol.Swift) && !c.PlainHttp;

    /// <summary>The types whose server key or certificate is checked by fingerprint.</summary>
    private static bool HasFingerprint(RemoteConnection c) => IsSsh(c.Protocol) || HasTls(c);

    /// <summary>The types that can go through a proxy (RDP has its own client; PC link stays on the local network).</summary>
    private static bool HasProxy(RemoteProtocol p) => p is not (RemoteProtocol.Rdp or RemoteProtocol.Vnc or RemoteProtocol.Link or RemoteProtocol.Serial or RemoteProtocol.Nfs);

    /// <summary>
    /// NFS's login: no password, the user and group numbers the server trusts (empty: this computer's own). Shared by the
    /// editor and the new connection's page.
    /// </summary>
    internal static void NfsLoginFields(RemoteConnection c, Action<Control> add)
    {
        var (uid, gid) = NextCommander.Vfs.Remote.NfsFileSystemProvider.IdsOf(new RemoteConnection { Protocol = RemoteProtocol.Nfs });
        TextBox Id(int? value, Action<int?> set, int own)
        {
            var box = new TextBox
            {
                Text = value?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                PlaceholderText = Core.Localization.Localizer.T("empty: {0} (this computer's)").Replace("{0}", own.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal),
                Classes = { "noloc" },
            };
            box.TextChanged += (_, _) => set(int.TryParse(box.Text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : null);
            return box;
        }
        add(Field("User number (uid)", Id(c.NfsUid, v => c.NfsUid = v, uid)));
        add(Field("Group number (gid)", Id(c.NfsGid, v => c.NfsGid = v, gid)));
        add(new TextBlock
        {
            Text = "No password: the server trusts these numbers (as its own users' files are owned by them). Many servers allow only ports below 1024; for this computer the export may need the \"insecure\" option.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.8,
            Margin = new Thickness(0, 4, 0, 0),
        });
    }

    /// <summary>A remote desktop's Advanced tab: the gateway, the console session, reconnecting, the Windows keys.</summary>
    private static void RdpFields(RemoteConnection c, List<Control?> fields)
    {
        fields.Add(null);
        fields.Add(Field("Remote Desktop Gateway", Text(c.RdpGateway, v => c.RdpGateway = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), "gateway.example.com"),
            Core.Localization.Localizer.T("Empty: connect directly. The gateway uses the same user.")));
        fields.Add(Field("Windows key combinations", Choice(["On this computer", "On the remote computer", "On the remote computer in full screen only"], (int)c.RdpKeyboard,
            i => c.RdpKeyboard = (RdpKeyboard)i), Core.Localization.Localizer.T("Where Alt+Tab, the Windows key and the like go.")));
        fields.Add(null);
        fields.Add(Check("Reconnect by itself when the connection drops", c.RdpAutoReconnect, v => c.RdpAutoReconnect = v));
        fields.Add(Check("Administrative session (console)", c.RdpAdmin, v => c.RdpAdmin = v));
    }

    /// <summary>A remote desktop's Display tab: where it opens, its size, its colors.</summary>
    private static List<Control?> RdpDisplay(RemoteConnection c)
    {
        var fields = new List<Control?>();
        ComboBox? size = null;
        if (RemoteDesktopView.IsSupported)
        {
            fields.Add(Check("Open in the client's own window (not in a tab)", c.RdpOwnWindow, v => c.RdpOwnWindow = v));
        }
        fields.Add(Check("Full screen", c.FullScreen, v =>
        {
            c.FullScreen = v;
            size!.IsEnabled = !v;
        }));
        fields.Add(Check("All monitors (with full screen)", c.RdpMultiMonitor, v => c.RdpMultiMonitor = v));
        var sizes = Core.Net.RemoteDesktop.Sizes;
        size = Choice([.. sizes.Select(z => z.Width == 0 ? Core.Localization.Localizer.T("Follow the window") : $"{z.Width} × {z.Height}")],
            Math.Max(0, sizes.ToList().IndexOf((c.RdpWidth, c.RdpHeight))), i => (c.RdpWidth, c.RdpHeight) = sizes[i]);
        size.IsEnabled = !c.FullScreen;
        fields.Add(null);
        fields.Add(Field("Size in a window", size));
        var depths = Core.Net.RemoteDesktop.ColorDepths;
        fields.Add(Field("Colors", Choice([.. depths.Select(d => d switch
            {
                0 => Core.Localization.Localizer.T("Highest (32 bit)"),
                32 => Core.Localization.Localizer.T("True color (32 bit)"),
                24 => Core.Localization.Localizer.T("True color (24 bit)"),
                16 => Core.Localization.Localizer.T("High color (16 bit)"),
                _ => Core.Localization.Localizer.T("High color (15 bit)"),
            })], Math.Max(0, depths.ToList().IndexOf(c.RdpColorDepth)), i => c.RdpColorDepth = depths[i])));
        return fields;
    }

    /// <summary>A remote desktop's Local resources tab: sound, microphone, clipboard, drives, printers, smart cards.</summary>
    private static List<Control?> RdpResources(RemoteConnection c)
    {
        var fields = new List<Control?>();
        ComboBox? quality = null;
        fields.Add(Field("Sound", Choice(["Play on this computer", "Play on the remote computer", "Do not play"], (int)c.RdpAudio, i =>
        {
            c.RdpAudio = (RdpAudio)i;
            quality!.IsEnabled = c.RdpAudio == RdpAudio.Here;
        })));
        quality = Choice(["Automatic (as the connection allows)", "Medium (less bandwidth)", "High (a fast network)"], (int)c.RdpAudioQuality,
            i => c.RdpAudioQuality = (RdpAudioQuality)i);
        quality.IsEnabled = c.RdpAudio == RdpAudio.Here;
        fields.Add(Field("Sound quality", quality));
        fields.Add(null);
        fields.Add(Check("Record from this computer (microphone)", c.RdpMicrophone, v => c.RdpMicrophone = v));
        fields.Add(null);
        fields.Add(Check("Share the clipboard", c.RdpClipboard, v => c.RdpClipboard = v));
        fields.Add(Check("Share this computer's printers", c.RdpPrinters, v => c.RdpPrinters = v));
        fields.Add(Check("Share this computer's drives", c.RdpDrives, v => c.RdpDrives = v));
        fields.Add(Check(OperatingSystem.IsWindows()
            ? "Share the active panel's folder (Remote Desktop Connection shares its drive)"
            : "Share the active panel's folder", c.RdpShareFolder, v => c.RdpShareFolder = v));
        fields.Add(Check("Smart cards (to log in with one)", c.RdpSmartCards, v => c.RdpSmartCards = v));
        return fields;
    }

    /// <summary>
    /// A remote desktop's Experience tab: the connection's speed and the visual effects it allows (detected with the
    /// automatic speed: the effects then follow it; a chosen speed fills them in, and each can be changed).
    /// </summary>
    private static List<Control?> RdpExperience(RemoteConnection c)
    {
        var fields = new List<Control?>();
        var effects = new List<CheckBox>();
        void Fill(RdpConnectionSpeed speed)
        {
            var e = Core.Net.RemoteDesktop.Effects(speed);
            bool[] values = [e.Wallpaper, e.FontSmoothing, e.Composition, e.WindowDrag, e.Animations, e.Themes];
            for (var i = 0; i < effects.Count; i++)
            {
                effects[i].IsChecked = values[i];
                effects[i].IsEnabled = speed != RdpConnectionSpeed.Automatic;
            }
        }
        fields.Add(Field("Connection speed", Choice(
            ["Detect automatically", "LAN (10 Mbit/s or more)", "WAN (10 Mbit/s or more, high latency)", "High-speed broadband (2 to 10 Mbit/s)", "Low-speed broadband (256 kbit/s to 2 Mbit/s)", "Modem (56 kbit/s)"],
            (int)c.RdpSpeed, i =>
            {
                c.RdpSpeed = (RdpConnectionSpeed)i;
                Fill(c.RdpSpeed); // the effects that suit the speed
            }), Core.Localization.Localizer.T("The visual effects below follow it; with a chosen speed each can be changed.")));
        fields.Add(null);
        void Effect(string text, bool value, Action<bool> set)
        {
            var box = Check(text, value, set);
            box.IsEnabled = c.RdpSpeed != RdpConnectionSpeed.Automatic;
            effects.Add(box);
            fields.Add(box);
        }
        Effect("Desktop background", c.RdpWallpaper, v => c.RdpWallpaper = v);
        Effect("Font smoothing", c.RdpFontSmoothing, v => c.RdpFontSmoothing = v);
        Effect("Desktop composition (transparency, shadows)", c.RdpDesktopComposition, v => c.RdpDesktopComposition = v);
        Effect("Show window contents while dragging", c.RdpWindowDrag, v => c.RdpWindowDrag = v);
        Effect("Menu and window animations", c.RdpAnimations, v => c.RdpAnimations = v);
        Effect("Visual styles", c.RdpThemes, v => c.RdpThemes = v);
        return fields;
    }

    /// <summary>The terminal type and character set of a session in the internal terminal (Telnet, SSH, rsh).</summary>
    private void TerminalFields(RemoteConnection c, List<Control?> fields)
    {
        fields.Add(null);
        fields.Add(Field("Terminal type", Text(c.TerminalType, v => c.TerminalType = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), c.Protocol == RemoteProtocol.Ssh ? "xterm-256color" : "xterm"),
            Core.Localization.Localizer.T("Told to the server (xterm, vt100, ansi ...).")));
        var encodings = Services.Terminal.TelnetTerminal.Encodings;
        fields.Add(Field("Character set", Choice([.. encodings.Select(e => e.Length == 0 ? "UTF-8" : e)],
            Math.Max(0, Array.IndexOf([.. encodings], c.TerminalEncoding ?? string.Empty)), i => c.TerminalEncoding = encodings[i].Length == 0 ? null : encodings[i])));
        LookFields(c, fields);
    }

    /// <summary>The connection's own look in the terminal: font, size, color scheme, tab color.</summary>
    private void LookFields(RemoteConnection c, List<Control?> fields)
    {
        fields.Add(null);
        fields.Add(Field("Font", Text(c.TerminalFont, v => c.TerminalFont = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Core.Localization.Localizer.T("the terminal's font"))));
        fields.Add(Field("Font size", Number(c.TerminalFontSize, v => c.TerminalFontSize = Math.Clamp(v, 0, 48), Core.Localization.Localizer.T("the terminal's size"))));
        var schemes = TerminalLook.Schemes;
        fields.Add(Field("Color scheme", Choice([.. schemes.Select(s => s.Name)], Math.Max(0, schemes.ToList().FindIndex(s => s.Id == (c.TerminalScheme ?? string.Empty))),
            i => c.TerminalScheme = schemes[i].Id.Length == 0 ? null : schemes[i].Id)));
        var colors = TerminalLook.TabColors;
        fields.Add(Field("Tab color", Choice([.. colors.Select(t => t.Name)], Math.Max(0, colors.ToList().FindIndex(t => string.Equals(t.Color, c.TabColor ?? string.Empty, StringComparison.OrdinalIgnoreCase))),
            i => c.TabColor = colors[i].Color.Length == 0 ? null : colors[i].Color), Core.Localization.Localizer.T("For example red for a production server.")));
    }

    /// <summary>The speeds offered for a serial port.</summary>
    private static readonly int[] s_baudRates = [300, 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200, 230400, 460800, 921600];

    /// <summary>The port name: typed, or chosen from the ports found on this computer.</summary>
    private Control SerialPortBox(RemoteConnection c)
    {
        var box = new AutoCompleteBox
        {
            Text = c.Host,
            ItemsSource = Services.Terminal.SerialTerminal.PortNames(),
            MinimumPrefixLength = 0,
            FilterMode = AutoCompleteFilterMode.StartsWithOrdinal,
            PlaceholderText = OperatingSystem.IsWindows() ? "COM3" : "/dev/ttyUSB0",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Classes = { "noloc" },
        };
        box.TextChanged += (_, _) =>
        {
            var port = box.Text?.Trim() ?? string.Empty;
            if (port != c.Host)
            {
                c.Host = port;
                Changed(c);
            }
        };
        box.GotFocus += (_, _) => box.IsDropDownOpen = true; // the ports found, without typing
        return box;
    }

    private void SerialFields(RemoteConnection c, List<Control?> fields)
    {
        fields.Add(null);
        fields.Add(Field("Data bits", Choice(["8", "7", "6", "5"], 8 - c.DataBits, i => c.DataBits = 8 - i)));
        fields.Add(Field("Parity", Choice(["None", "Odd", "Even", "Mark", "Space"], (int)c.Parity, i => c.Parity = (SerialParity)i)));
        fields.Add(Field("Stop bits", Choice(["1", "1.5", "2"], (int)c.StopBits, i => c.StopBits = (SerialStopBits)i)));
        fields.Add(Field("Flow control", Choice(["None", "XON / XOFF (software)", "RTS / CTS (hardware)"], (int)c.FlowControl, i => c.FlowControl = (SerialFlowControl)i)));
        fields.Add(null);
        fields.Add(Check("DTR on while connected (off for devices that reset on it)", c.SerialDtr, v => c.SerialDtr = v));
        TerminalFields(c, fields);
        fields.Add(Field("Backspace sends", Choice(["DEL (127)", "Ctrl+H (8)"], (int)c.TelnetBackspace, i => c.TelnetBackspace = (TelnetBackspace)i)));
        var enters = new[] { TelnetEnter.Cr, TelnetEnter.CrLf, TelnetEnter.Lf };
        fields.Add(Field("Enter sends", Choice(["CR", "CR LF", "LF"], Math.Max(0, Array.IndexOf(enters, c.TelnetEnter)), i => c.TelnetEnter = enters[i])));
        fields.Add(Field("Local echo", Choice(["Off (the device echoes)", "On"], c.LocalEcho == LocalEcho.On ? 1 : 0, i => c.LocalEcho = i == 1 ? LocalEcho.On : LocalEcho.Off)));
    }

    private void TelnetFields(RemoteConnection c, List<Control?> fields)
    {
        TerminalFields(c, fields);
        fields.Add(Field("Backspace sends", Choice(["DEL (127)", "Ctrl+H (8)"], (int)c.TelnetBackspace, i => c.TelnetBackspace = (TelnetBackspace)i)));
        fields.Add(Field("Enter sends", Choice(["CR LF", "CR NUL", "LF"], (int)c.TelnetEnter, i => c.TelnetEnter = (TelnetEnter)i)));
        fields.Add(Field("Local echo", Choice(["Automatic (when the server does not echo)", "On", "Off"], (int)c.LocalEcho, i => c.LocalEcho = (LocalEcho)i)));
    }

    /// <summary>
    /// The Proxy tab: the program's proxy setting, none, or the connection's own proxy (kind, server, port, user,
    /// password, key file for an SSH proxy). The password goes to the password store when the connection is saved.
    /// </summary>
    /// <summary>
    /// The advanced options of a connection that is not in the list yet (the advanced step of the wizard): the
    /// Advanced tab, a remote desktop's pages and the Proxy tab of the editor; <paramref name="rebuild"/> draws them
    /// again when a choice changes what they show. Their problems are the wizard's to show.
    /// </summary>
    internal Control AdvancedEditor(RemoteConnection c, Action rebuild)
    {
        var marks = _marks.Count;
        var tabs = new TabControl();
        TabItem Tab(string header, Control content) => new() { Header = header, Content = content, FontSize = 13, MinHeight = 30, Padding = new Thickness(10, 3) };
        tabs.Items.Add(Tab("Advanced", Advanced(c)));
        if (c.Protocol == RemoteProtocol.Rdp)
        {
            tabs.Items.Add(Tab("Display", Fields([.. RdpDisplay(c)])));
            tabs.Items.Add(Tab("Local resources", Fields([.. RdpResources(c)])));
            tabs.Items.Add(Tab("Experience", Fields([.. RdpExperience(c)])));
        }
        if (HasProxy(c.Protocol))
        {
            tabs.Items.Add(Tab("Proxy", ProxyTab(c, rebuild)));
        }
        _marks.RemoveRange(marks, _marks.Count - marks); // not the marks of the connection shown in the manager
        return tabs;
    }

    private Control ProxyTab(RemoteConnection c, Action? rebuild = null)
    {
        rebuild ??= () =>
        {
            _tab = 3;
            ShowDetail();
        };
        var panel = new StackPanel();
        var segment = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 4) };
        foreach (var (name, use) in new[] { ("The program's setting", Core.Net.ConnectionProxy.Default), ("No proxy", Core.Net.ConnectionProxy.None), ("Its own proxy", Core.Net.ConnectionProxy.Custom) })
        {
            var button = new ToggleButton { Content = name, IsChecked = c.Proxy == use, Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(0) };
            button.Click += (_, _) =>
            {
                c.Proxy = use;
                Changed(c);
                rebuild();
            };
            segment.Children.Add(button);
        }
        panel.Children.Add(Field("Proxy", segment));
        if (c.Proxy != Core.Net.ConnectionProxy.Custom)
        {
            panel.Children.Add(new TextBlock
            {
                Text = c.Proxy == Core.Net.ConnectionProxy.None
                    ? "The connection goes directly, whatever Configuration > Proxy says."
                    : "As Configuration > Operation > Proxy says.",
                TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 8, 0, 0),
            });
            return panel;
        }
        var fields = new List<Control?>();
        var kinds = Dialogs.SettingsView.ProxyKinds;
        TextBox? port = null;
        fields.Add(Field("Type", Choice([.. kinds.Select(k => k.Text)], Math.Max(0, Array.FindIndex(kinds, k => k.Kind == c.ProxyKind)), i =>
        {
            if (kinds[i].Kind == c.ProxyKind)
            {
                return;
            }
            c.ProxyKind = kinds[i].Kind;
            Changed(c);
            rebuild(); // the port's placeholder and the key file follow the kind
        })));
        fields.Add(null);
        fields.Add(Checked("Server", Text(c.ProxyHost, v =>
        {
            c.ProxyHost = string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            Changed(c);
        }, "proxy.example.com"), ConnectionField.Proxy));
        port = Number(c.ProxyPort, v =>
        {
            c.ProxyPort = v;
            Changed(c);
        }, "default " + Core.Net.ProxyOptions.DefaultPort(c.ProxyKind));
        fields.Add(Field("Port", port));
        fields.Add(Field("User", Text(c.ProxyUser, v => c.ProxyUser = string.IsNullOrWhiteSpace(v) ? null : v.Trim(),
            Core.Localization.Localizer.T(c.ProxyKind is Core.Net.ProxyKind.Socks4 or Core.Net.ProxyKind.Socks4a ? "the user id (optional)" : "only when the proxy asks for one"))));
        var id = Core.Net.WebProxyConfig.SecretIdOf(c);
        var password = new TextBox
        {
            PasswordChar = '•',
            PlaceholderText = Core.Localization.Localizer.T(_request.HasSecret?.Invoke(id) == true ? "saved (type to change)" : "kept encrypted in the password store"),
        };
        password.TextChanged += (_, _) =>
        {
            var text = password.Text ?? string.Empty;
            _proxyPasswords[id] = text;
            Core.Net.WebProxyConfig.SetPassword(id, text.Length > 0 ? text : null); // the test and the connection use it at once
        };
        if (c.ProxyKind is not (Core.Net.ProxyKind.Socks4 or Core.Net.ProxyKind.Socks4a))
        {
            fields.Add(Field(c.ProxyKind == Core.Net.ProxyKind.Ssh && !string.IsNullOrEmpty(c.ProxyKeyFile) ? "Key passphrase" : "Password", password));
        }
        if (c.ProxyKind == Core.Net.ProxyKind.Ssh)
        {
            var key = Text(c.ProxyKeyFile, v => c.ProxyKeyFile = string.IsNullOrWhiteSpace(v) ? null : v.Trim(), Core.Localization.Localizer.T("empty: the password logs in"));
            var browse = new Button { Content = "...", Margin = new Thickness(6, 0, 0, 0) };
            browse.Click += async (_, _) =>
            {
                if (await _request.PickFile("Private key file") is { } file)
                {
                    key.Text = file;
                }
            };
            var row = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            row.Children.AddRange([browse, key]);
            fields.Add(null);
            fields.Add(Field("Private key", row, Core.Localization.Localizer.T("The SSH server's key is checked as for any SSH connection.")));
        }
        panel.Children.Add(Fields([.. fields]));
        return panel;
    }

    /// <summary>The note above the tabs: how to set up the type, and the chosen service's own note.</summary>
    private static string Note(RemoteConnection c)
    {
        var preset = ConnectionPresets.For(c.Protocol).FirstOrDefault(p => p.Host == c.Host && p.Name == c.Name);
        var note = c.Protocol switch
        {
            RemoteProtocol.GoogleDrive or RemoteProtocol.OneDrive or RemoteProtocol.Dropbox or RemoteProtocol.Box =>
                "On first use you sign in with your account in the browser. NextCommander has no application id of its own: Set up the application... (Login tab) shows how to register one with the service, step by step.",
            RemoteProtocol.Nfs => "NFSv3 exports of a Unix or Linux server or a NAS, without mounting. The root lists the server's exports; an export's path is one folder with its separators as | (/srv/nfs is srv|nfs). NFSv4-only servers cannot be used.",
            RemoteProtocol.Smb => "SMB2/3 shares (Windows, Samba, NAS); they open without mounting on Linux and macOS too. User: DOMAIN\\user or user; empty for a guest login. The root lists the machine's shares; the start folder can be a share (e.g. /documents).",
            RemoteProtocol.Link => "Another computer running NextCommander that shares folders (Net > Share with PC link there). Server: its computer name (as Net > PC link lists it) or its address, e.g. 169.254.12.34 on a direct cable. A USB-C / Thunderbolt cable or a USB link cable works when the system shows it as a network connection.",
            RemoteProtocol.Rdp => "Opens in the system's remote desktop client: Remote Desktop Connection on Windows, Microsoft's Windows App on macOS, FreeRDP or Remmina on Linux. The remote computer must allow remote desktop connections (port 3389).",
            RemoteProtocol.Telnet => "Opens a tab in the internal terminal. Telnet is not encrypted: what is typed, the password too, can be read on the network. Use it for devices that have nothing else (routers, switches, old systems).",
            RemoteProtocol.Ssh => "Opens a shell of the server in a tab of the internal terminal. It logs in as SFTP does: the password (asked, or saved), a key file or the SSH agent, through a jump host or a proxy when set; the server's key is the one trusted for SFTP.",
            RemoteProtocol.Vnc => "Opens in a VNC viewer of this computer: TigerVNC, RealVNC, TightVNC or UltraVNC; Screen Sharing on macOS; Remmina or KRDC on Linux. Port 5900 is display :0, 5901 display :1 ... The viewer asks for the password.",
            RemoteProtocol.Rsh => "For old Unix hosts that have no SSH. Nothing is encrypted, and the server trusts this computer by name. The connection comes from a port below 1024 when this computer allows it (servers usually want that; on Linux and macOS only as root).",
            RemoteProtocol.Serial => "Opens the port in a tab of the internal terminal. The speed and the frame (usually 9600 or 115200, 8N1) must be those of the device. On Linux the user must be in the dialout group (uucp on some systems) to use the port; a USB serial adapter may need its driver on Windows and macOS.",
            RemoteProtocol.AzureFiles => "Server: account.file.core.windows.net. The account key or a SAS token is asked as the password. The root lists the file shares; the start folder can be a share (e.g. /documents).",
            RemoteProtocol.AzureBlob => "Server: account.blob.core.windows.net (at another address, such as Azurite, requests go as server/account/container). The account key or a SAS token is asked as the password. The root lists the containers.",
            RemoteProtocol.Swift => "Server: the cloud's identity service (Keystone), which gives the storage address of the region. The user and password are those of an OpenStack user of the project (Rackspace: the user name and the API key). The root lists the containers; the start folder can be a container (e.g. /backups).",
            RemoteProtocol.S3 => "Server: the S3 endpoint (AWS, MinIO, R2 ...). User: the access key id; the secret key is asked as the password. With an AWS profile the keys (and the session token of temporary keys) are read from ~/.aws/credentials. The root lists the buckets; the start folder can be a bucket (e.g. /backups).",
            RemoteProtocol.WebDav or RemoteProtocol.WebDavs => "The start folder is the WebDAV path of the server, e.g. Nextcloud: /remote.php/dav/files/<user>. Without a user the connection is anonymous.",
            _ => string.Empty,
        };
        return preset is not null ? Core.Localization.Localizer.T(preset.Hint) + (note.Length > 0 ? "\n\n" + Core.Localization.Localizer.T(note) : string.Empty) : note;
    }

    // ---------------------------------------------------------------- log

    /// <summary>The Log tab's index (the last tab).</summary>
    public int LogTabIndex(RemoteConnection c) => 3 + (c.Protocol == RemoteProtocol.Rdp ? 3 : 0) + (HasProxy(c.Protocol) ? 1 : 0);

    /// <summary>Shows a connection's log tab (the connection selected).</summary>
    public void ShowLog(RemoteConnection c)
    {
        Reveal(c);
        _tab = LogTabIndex(c);
        ShowDetail();
    }

    /// <summary>The text of the Log tab of the shown connection (tests).</summary>
    public string? LogText { get; private set; }

    /// <summary>
    /// The connection's log (user's request, 18 November 2026): connecting, logging in, the server's key, the end of
    /// sessions and the errors with their causes, errors in red; it follows new entries while it is shown.
    /// </summary>
    private Control LogTab(RemoteConnection c)
    {
        var lines = new SelectableTextBlock
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "noloc" },
        };
        var scroller = new ScrollViewer { Content = lines, MaxHeight = 420, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        void Fill()
        {
            var text = Core.Net.ConnectionLog.Read(c);
            LogText = text;
            lines.Inlines?.Clear();
            lines.Inlines ??= [];
            if (text.Length == 0)
            {
                lines.Inlines.Add(new Avalonia.Controls.Documents.Run(Core.Localization.Localizer.T("Nothing logged yet: the log fills when the connection is opened or tested.")) { FontStyle = FontStyle.Italic });
                return;
            }
            var error = false;
            foreach (var line in text.TrimEnd('\n').Split('\n'))
            {
                // an entry starts with its time; the lines under an error (its causes) stay red
                if (line.Length > 24 && char.IsDigit(line[0]))
                {
                    error = line.AsSpan(24).StartsWith("ERROR", StringComparison.Ordinal);
                }
                var run = new Avalonia.Controls.Documents.Run(line + "\n");
                if (error)
                {
                    run.Foreground = s_problemBrush;
                }
                lines.Inlines.Add(run);
            }
            Avalonia.Threading.Dispatcher.UIThread.Post(scroller.ScrollToEnd, Avalonia.Threading.DispatcherPriority.Loaded);
        }
        Fill();
        var name = Core.Net.ConnectionLog.NameOf(c);
        void OnWritten(object? sender, Core.Net.ConnectionLogEntry entry)
        {
            if (entry.Connection == name)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(Fill);
            }
        }
        lines.AttachedToVisualTree += (_, _) => Core.Net.ConnectionLog.Written += OnWritten;
        lines.DetachedFromVisualTree += (_, _) => Core.Net.ConnectionLog.Written -= OnWritten;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 8) };
        var refresh = new Button { Content = "Refresh" };
        refresh.Click += (_, _) => Fill();
        var copy = new Button { Content = "Copy" };
        copy.Click += (_, _) => _ = TopLevel.GetTopLevel(this)?.Clipboard?.SetTextAsync(Core.Net.ConnectionLog.Read(c));
        var clear = new Button { Content = "Clear the log" };
        clear.Click += (_, _) =>
        {
            Core.Net.ConnectionLog.Clear(c);
            Fill();
        };
        buttons.Children.AddRange([refresh, copy, clear]);
        var panel = new StackPanel();
        panel.Children.Add(buttons);
        if (Core.Net.ConnectionLog.FileOf(c) is { } file)
        {
            panel.Children.Add(new SelectableTextBlock { Text = file, FontSize = 11, Opacity = 0.6, Margin = new Thickness(0, 0, 0, 8), Classes = { "noloc" }, TextWrapping = TextWrapping.Wrap });
        }
        panel.Children.Add(new Border
        {
            Child = scroller,
            Padding = new Thickness(10, 8),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(64, 128, 128, 128)),
        });
        return panel;
    }

    // ---------------------------------------------------------------- test

    private static Control TestResult(bool ok, string text) => new Border
    {
        Child = new TextBlock { Text = (ok ? "✓ " : "✗ ") + text, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), FontSize = 12 },
        Padding = new Thickness(10, 8), Margin = new Thickness(0, 16, 0, 0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
        BorderBrush = new SolidColorBrush(Color.Parse(ok ? "#3BA55D" : "#ED4245")), Classes = { "noloc" },
    };

    /// <summary>Connects with the current settings and lists the start folder; the result shows under the tabs.</summary>
    public async Task TestAsync(RemoteConnection c)
    {
        if (ConnectionChecks.Problem(c) is not null)
        {
            ShowProblems(c);
            return;
        }
        _testCts?.Cancel();
        var cts = _testCts = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        Toast("Testing ...");
        Core.Net.ConnectionLog.Info(c, "Test ...");
        (bool, string) result;
        try
        {
            result = (true, await _request.Test(c, cts.Token));
            Core.Net.ConnectionLog.Info(c, "Test succeeded: " + result.Item2.ReplaceLineEndings(" "));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or ArgumentException)
        {
            // the whole chain of causes on the screen, as in the log
            result = (false, ex is OperationCanceledException ? Core.Localization.Localizer.T("Timed out.") : Core.Net.ConnectionLog.Causes(ex));
            Core.Net.ConnectionLog.Error(c, "Test failed: " + (ex is OperationCanceledException ? "timed out" : ex.Message), ex);
        }
        _tests[c] = result;
        if (ReferenceEquals(Current, c))
        {
            ShowDetail();
        }
        RefreshTree();
        Toast(result.Item1 ? "The test succeeded" : "The test failed");
    }

    /// <summary>The last test result of a connection (tests).</summary>
    public (bool Ok, string Text)? TestResultOf(RemoteConnection c) => _tests.TryGetValue(c, out var r) ? r : null;
}
