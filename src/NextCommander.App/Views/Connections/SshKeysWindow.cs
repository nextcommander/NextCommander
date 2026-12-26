using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.App.Services;
using NextCommander.App.Services.Icons;
using NextCommander.Core.Config;
using NextCommander.Core.Localization;
using NextCommander.Core.Ssh;

namespace NextCommander.App.Views.Connections;

/// <summary>What the SSH key manager works with; the main window fills it (tests: a temp folder and a fake ssh-keygen).</summary>
public sealed class SshKeysRequest
{
    /// <summary>The SSH folder (~/.ssh); its known_hosts is listed with the program's own trusted hosts.</summary>
    public required string Folder { get; init; }

    public required AppSettings Settings { get; init; }

    public required Action Save { get; init; }

    /// <summary>The installed ssh-keygen; null: New key and Change passphrase say it is missing.</summary>
    public SshKeyGen? KeyGen { get; init; }

    public Func<string, Task>? CopyText { get; init; }

    /// <summary>Opens the file's folder in the active panel with the cursor on it.</summary>
    public Func<string, Task>? ShowInPanel { get; init; }

    /// <summary>Moves a local file to the trash; null: no trash, the key is not deleted.</summary>
    public Func<string, Task>? MoveToTrash { get; init; }

    /// <summary>Logs in with the connection and adds the public key line to its authorized_keys.</summary>
    public Func<RemoteConnection, string, CancellationToken, Task<AuthorizedKeyResult>>? Install { get; init; }

    /// <summary>Whether the connection has a password of its own in the password store (not a shared credential's).</summary>
    public Func<RemoteConnection, bool>? HasSavedPassword { get; init; }

    /// <summary>Takes the connection's own saved password out of the password store.</summary>
    public Action<RemoteConnection>? ForgetPassword { get; init; }

    public string KnownHostsPath => Path.Combine(Folder, "known_hosts");
}

/// <summary>
/// The SSH key manager (Connection > SSH keys...; user's request, 20 December 2026): two tabs. Keys: the key pairs of
/// ~/.ssh as cards (type, size, SHA256 fingerprint, comment, passphrase or not, dates; lone .pub files too) with New
/// key, Copy public key, Show in panel, Install on a server, Change passphrase and Delete (to the trash) done in a
/// form above the list. Known hosts: OpenSSH's known_hosts and the program's own trusted hosts, searched, a host name
/// checked against them (hashed names too), entries deleted.
/// </summary>
public sealed class SshKeysWindow : Window
{
    private static readonly IBrush s_ok = new SolidColorBrush(Color.Parse("#2E9E44"));
    private static readonly IBrush s_warn = new SolidColorBrush(Color.Parse("#C98A00"));
    private static readonly IBrush s_bad = new SolidColorBrush(Color.Parse("#E5484D"));
    private static readonly FontFamily s_mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    private const string NoKeygen = "ssh-keygen was not found: install OpenSSH (on Windows: Settings > System > Optional features > OpenSSH Client).";

    private readonly SshKeysRequest _request;
    private readonly StackPanel _keyList = new() { Margin = new Thickness(20, 4, 20, 16) };
    private readonly StackPanel _hostList = new() { Margin = new Thickness(20, 4, 20, 16) };
    private readonly Border _form = new() { IsVisible = false, Margin = new Thickness(20, 12, 20, 8), Padding = new Thickness(16, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
    private readonly TextBlock _message = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(20, 10, 20, 0), Classes = { "noloc" } };
    private readonly TextBox _search = new() { PlaceholderText = "Search hosts, key types, fingerprints", MinWidth = 220 };
    private readonly TextBox _check = new() { PlaceholderText = "host or host:port", MinWidth = 180, Classes = { "noloc" } };
    private readonly TextBlock _checkResult = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Classes = { "noloc" } };
    private readonly TabControl _tabs = new();
    private readonly Button _newKey = new() { Content = "＋ New key", Classes = { "tb", "primary" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private List<SshKeyPair> _keys = [];
    private List<KnownHostEntry> _hosts = [];

    public SshKeysWindow(SshKeysRequest request)
    {
        _request = request;
        Title = "SSH keys";
        Width = 820;
        Height = 620;
        MinWidth = 560;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var icon = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0),
            Background = new SolidColorBrush(Color.FromArgb(28, 76, 141, 255)),
            Child = new Viewbox { Width = 22, Height = 22, Child = MenuIcons.Create("nc_SshKeys") ?? new Panel() },
        };
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.AddRange([
            new TextBlock { Text = "SSH keys", FontSize = 17, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = request.Folder, FontSize = 12.5, Opacity = 0.75, Classes = { "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis },
        ]);
        _newKey.Click += (_, _) => StartNewKey();
        var head = new DockPanel { Margin = new Thickness(20, 18, 20, 14) };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(_newKey, Dock.Right);
        head.Children.AddRange([icon, _newKey, titles]);
        var headLine = new Border { Child = head, BorderThickness = new Thickness(0, 0, 0, 1) };
        headLine[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");
        _form[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlBackgroundChromeMediumLowBrush");
        _form[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlHighlightAccentBrush");

        var keysPage = new DockPanel();
        DockPanel.SetDock(_message, Dock.Top);
        DockPanel.SetDock(_form, Dock.Top);
        keysPage.Children.AddRange([_message, _form, Scroll(_keyList)]);

        var checkLabel = new TextBlock { Text = "Check a host:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0), FontSize = 13 };
        var tools = new WrapPanel { Margin = new Thickness(20, 12, 20, 8) };
        tools.Children.AddRange([_search, checkLabel, _check, _checkResult]);
        Avalonia.Automation.AutomationProperties.SetName(_search, "Search");
        Avalonia.Automation.AutomationProperties.SetName(_check, "Check a host:");
        ToolTip.SetTip(_check, "Shows the entries for this host, hashed ones too");
        _search.TextChanged += (_, _) => ShowHosts();
        _check.TextChanged += (_, _) => ShowHosts();
        var hostsPage = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        hostsPage.Children.AddRange([tools, Scroll(_hostList)]);

        _tabs.ItemsSource = new List<TabItem>
        {
            new() { Header = "Keys", Content = keysPage },
            new() { Header = "Known hosts", Content = hostsPage },
        };
        _tabs.SelectedIndex = 0;
        _tabs.Margin = new Thickness(8, 4, 8, 0);
        _tabs.SelectionChanged += (_, _) => _newKey.IsVisible = _tabs.SelectedIndex == 0;

        var root = new DockPanel();
        DockPanel.SetDock(headLine, Dock.Top);
        root.Children.AddRange([headLine, _tabs]);
        var background = new Border { Child = root };
        background[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlBackgroundAltHighBrush");
        Content = background;
        Reload();
    }

    private static ScrollViewer Scroll(Control content) =>
        new() { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

    // ------------------------------------------------------------------ state for tests

    public IReadOnlyList<SshKeyPair> Keys => _keys;

    /// <summary>Every trusted host (known_hosts first, then the program's).</summary>
    public IReadOnlyList<KnownHostEntry> Hosts => _hosts;

    /// <summary>The hosts the search and the host check leave.</summary>
    public IReadOnlyList<KnownHostEntry> ShownHosts => [.. _hosts.Where(Shown)];

    /// <summary>The line above the keys (the last action's result); empty when hidden.</summary>
    public string Message => _message.IsVisible ? _message.Text ?? string.Empty : string.Empty;

    /// <summary>The problem the open form shows; empty when none.</summary>
    public string FormProblem { get; private set; } = string.Empty;

    public bool FormOpen => _form.IsVisible;

    public string CheckResult => _checkResult.Text ?? string.Empty;

    public int SelectedTab
    {
        get => _tabs.SelectedIndex;
        set => _tabs.SelectedIndex = value;
    }

    // TextChanged comes late (after the dispatcher's next turn): the list is drawn again at once here
    public void SetSearch(string text)
    {
        _search.Text = text;
        ShowHosts();
    }

    public void SetCheckHost(string text)
    {
        _check.Text = text;
        ShowHosts();
    }

    /// <summary>Reads the folder and the trusted hosts again.</summary>
    public void Reload()
    {
        _keys = [.. SshKeyFolder.Scan(_request.Folder)];
        _hosts = [.. KnownHosts.ReadFile(_request.KnownHostsPath), .. KnownHosts.FromProgram(_request.Settings.KnownHosts)];
        ShowKeys();
        ShowHosts();
    }

    private void Say(string text, IBrush? brush = null)
    {
        _message.Text = text;
        _message.Foreground = brush ?? s_ok;
        _message.IsVisible = text.Length > 0;
    }

    private static string Format(string text, params object[] values)
    {
        var result = Localizer.T(text);
        for (var i = 0; i < values.Length; i++)
        {
            result = result.Replace("{" + i.ToString(CultureInfo.InvariantCulture) + "}", Convert.ToString(values[i], CultureInfo.CurrentCulture), StringComparison.Ordinal);
        }
        return result;
    }

    // ------------------------------------------------------------------ keys

    private void ShowKeys()
    {
        _keyList.Children.Clear();
        if (_keys.Count == 0)
        {
            var empty = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40, 0, 0), MaxWidth = 480 };
            empty.Children.AddRange([
                new TextBlock { Text = "No SSH keys yet", FontSize = 16, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) },
                new TextBlock { Text = "A key lets you log in to servers without a password: make one with New key, then install it on a server.", FontSize = 13, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            ]);
            _keyList.Children.Add(empty);
            return;
        }
        foreach (var key in _keys)
        {
            _keyList.Children.Add(KeyCard(key));
        }
    }

    private static Border Chip(string text, IBrush? foreground = null, bool translate = true)
    {
        var block = new TextBlock { Text = text, FontSize = 11 };
        if (!translate)
        {
            block.Classes.Add("noloc");
        }
        if (foreground is not null)
        {
            block.Foreground = foreground;
        }
        return new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(20, 128, 128, 128)), Child = block,
        };
    }

    private static Button Small(string text, string glyph, string tip, Func<Task> click, bool enabled = true)
    {
        object content = text;
        if (IconPacks.Glyph(glyph, IconPacks.Current) is { } geometry)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.AddRange([new Viewbox { Width = 13, Height = 13, Child = IconPacks.Draw(geometry, Brushes.Gray) }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }]);
            content = row;
        }
        var button = new Button { Content = content, Tag = text, Classes = { "tb" }, Height = 28, MinHeight = 28, Padding = new Thickness(10, 0), FontSize = 12.5, IsEnabled = enabled, Margin = new Thickness(0, 4, 4, 0) };
        ToolTip.SetTip(button, tip);
        ToolTip.SetShowOnDisabled(button, true); // a disabled button says why
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        button.Click += async (_, _) => await click();
        return button;
    }

    private Border KeyCard(SshKeyPair key)
    {
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(new TextBlock { Text = key.Name, FontSize = 13.5, FontWeight = FontWeight.SemiBold, Classes = { "noloc" }, VerticalAlignment = VerticalAlignment.Center });
        if (key.PublicKey is { } pub)
        {
            top.Children.Add(Chip(pub.Bits > 0 ? $"{pub.Kind} · {pub.Bits}" : pub.Kind, translate: false));
        }
        else if (key.Format.Length > 0)
        {
            top.Children.Add(Chip(key.Format, translate: false));
        }
        top.Children.Add(key.Protection switch
        {
            KeyProtection.Passphrase => Chip("Passphrase", s_ok),
            KeyProtection.None => Chip("No passphrase", s_warn),
            _ => Chip(key.HasPrivateKey ? "Format not read" : "Public key only"),
        });
        var lines = new StackPanel();
        lines.Children.Add(top);
        lines.Children.Add(new TextBlock
        {
            Text = key.PublicKey?.Fingerprint ?? Localizer.T("No public key: the private key's format keeps it encrypted."),
            FontFamily = key.PublicKey is null ? FontFamily.Default : s_mono, FontSize = 12, Opacity = 0.8, Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" },
        });
        var details = Format("Changed {0}", key.Modified.ToString("g", CultureInfo.CurrentCulture));
        if (key.Comment.Length > 0)
        {
            details = key.Comment + "  ·  " + details;
        }
        lines.Children.Add(new TextBlock { Text = details, FontSize = 12, Opacity = 0.65, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } });

        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.AddRange([
            Small("Copy public key", "MiCopy", "Puts the public key on the clipboard, to paste it into a server or a web site", () => CopyPublicKeyAsync(key), key.PublicLine is not null),
            Small("Install on a server...", "MiArrowUp", "Adds the public key to authorized_keys on a saved SFTP or SCP server", () => { StartInstall(key); return Task.CompletedTask; }, key.PublicLine is not null),
            // ssh-keygen cannot read PuTTY's .ppk (20 December 2026): the button says so instead of failing
            Small("Change passphrase...", "MiLock", key.Format == "PuTTY" ? "PuTTYgen changes the passphrase of a PuTTY key (.ppk)." : "A new passphrase for the private key (ssh-keygen -p)",
                () => { StartChangePassphrase(key); return Task.CompletedTask; }, key.HasPrivateKey && key.Protection != KeyProtection.Unknown && key.Format != "PuTTY"),
            Small("Show in panel", "MiFolderOpen", "Opens the SSH folder in the active panel with the cursor on the key", () => ShowInPanelAsync(key)),
            Small("Delete", "MiTrash", "Moves the key and its public key to the trash", () => { AskDelete(key); return Task.CompletedTask; }),
        ]);
        lines.Children.Add(buttons);
        var card = new Border { Child = lines, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10), Margin = new Thickness(0, 8, 0, 0), Tag = key.Name };
        card[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlBackgroundChromeMediumLowBrush");
        card[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");
        return card;
    }

    public async Task CopyPublicKeyAsync(SshKeyPair key)
    {
        if (key.PublicLine is not { } line || _request.CopyText is null)
        {
            return;
        }
        await _request.CopyText(line);
        Say(Format("The public key of {0} is on the clipboard.", key.Name));
    }

    public async Task ShowInPanelAsync(SshKeyPair key)
    {
        if ((key.PrivatePath ?? key.PublicPath) is { } path && _request.ShowInPanel is not null)
        {
            await _request.ShowInPanel(path);
        }
    }

    // ------------------------------------------------------------------ the form above the keys

    private void OpenForm(string title, Control body, string confirm, Func<Task> run, bool danger = false)
    {
        FormProblem = string.Empty;
        var problem = new TextBlock { Foreground = s_bad, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, IsVisible = false, Margin = new Thickness(0, 6, 0, 0), Classes = { "noloc" } };
        var ok = new Button { Content = confirm, IsDefault = true, Classes = { "tb", danger ? "danger" : "primary" }, MinWidth = 88 };
        var cancel = new Button { Content = "Cancel", Classes = { "tb" }, MinWidth = 88 };
        cancel.Click += (_, _) => CloseForm();
        ok.Click += async (_, _) =>
        {
            ok.IsEnabled = false;
            try
            {
                await run();
            }
            finally
            {
                ok.IsEnabled = true;
                problem.Text = FormProblem;
                problem.IsVisible = FormProblem.Length > 0;
            }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.AddRange([cancel, ok]);
        var stack = new StackPanel();
        stack.Children.AddRange([new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 10), Classes = { "noloc" } }, body, problem, buttons]);
        _form.Child = stack;
        _form.IsVisible = true;
        _tabs.SelectedIndex = 0;
    }

    public void CloseForm()
    {
        _form.IsVisible = false;
        _form.Child = null;
        FormProblem = string.Empty;
    }

    private static Grid Row(string caption, Control input)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*"), Margin = new Thickness(0, 0, 0, 8) };
        var label = new TextBlock { Text = caption, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(input, 1);
        row.Children.AddRange([label, input]);
        Avalonia.Automation.AutomationProperties.SetName(input, caption);
        return row;
    }

    private static TextBox Secret() => new() { PasswordChar = '•', Classes = { "noloc" } };

    /// <summary>New key: the form (kind, file name, comment, passphrase twice).</summary>
    public void StartNewKey()
    {
        if (_request.KeyGen is null)
        {
            Say(Localizer.T(NoKeygen), s_bad);
            return;
        }
        var kinds = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        kinds.ItemsSource = new[] { Localizer.T("Ed25519 (recommended)"), Localizer.T("RSA 4096 (for old servers)"), Localizer.T("ECDSA P-521") };
        kinds.SelectedIndex = 0;
        var name = new TextBox { Text = SshKeyFolder.FreeName(_request.Folder, SshKeyGen.DefaultName(NewKeyKind.Ed25519)), Classes = { "noloc" } };
        var comment = new TextBox { Text = $"{Environment.UserName}@{Environment.MachineName}", Classes = { "noloc" } };
        var pass = Secret();
        var repeat = Secret();
        pass.PlaceholderText = Localizer.T("empty: no passphrase");
        kinds.SelectionChanged += (_, _) =>
        {
            var kind = (NewKeyKind)Math.Max(0, kinds.SelectedIndex);
            if (name.Text is { } now && now.StartsWith("id_", StringComparison.Ordinal))
            {
                name.Text = SshKeyFolder.FreeName(_request.Folder, SshKeyGen.DefaultName(kind));
            }
        };
        var body = new StackPanel();
        body.Children.AddRange([Row("Key type", kinds), Row("File name", name), Row("Comment", comment), Row("Passphrase", pass), Row("Repeat the passphrase", repeat),
            new TextBlock { Text = "A passphrase protects the key if the file is ever copied; the SSH agent can remember it for you.", FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap }]);
        OpenForm(Localizer.T("New SSH key"), body, Localizer.T("Create"),
            () => CreateKeyAsync((NewKeyKind)Math.Max(0, kinds.SelectedIndex), name.Text ?? string.Empty, comment.Text ?? string.Empty, pass.Text ?? string.Empty, repeat.Text ?? string.Empty));
        name.Focus();
    }

    /// <summary>Checks the fields and makes the key with ssh-keygen; false (and <see cref="FormProblem"/>) when it was not made.</summary>
    public async Task<bool> CreateKeyAsync(NewKeyKind kind, string name, string comment, string passphrase, string repeat)
    {
        name = name.Trim();
        if (_request.KeyGen is not { } keygen)
        {
            FormProblem = Localizer.T(NoKeygen);
            return false;
        }
        if (SshKeyFolder.NameProblem(_request.Folder, name) is { } problem)
        {
            FormProblem = Localizer.T(problem);
            return false;
        }
        if (passphrase != repeat)
        {
            FormProblem = Localizer.T("The two passphrases differ.");
            return false;
        }
        if (passphrase.Length is > 0 and < 5)
        {
            FormProblem = Localizer.T("A passphrase needs at least 5 characters (ssh-keygen refuses shorter ones).");
            return false;
        }
        try
        {
            await keygen.CreateAsync(kind, Path.Combine(_request.Folder, name), comment.Trim(), passphrase, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            FormProblem = ex.Message;
            return false;
        }
        CloseForm();
        Reload();
        Say(Format("The key {0} was made. Install it on a server to log in with it.", name));
        return true;
    }

    /// <summary>Change passphrase: the old one (when it has one), the new one twice (empty: none).</summary>
    public void StartChangePassphrase(SshKeyPair key)
    {
        if (_request.KeyGen is null)
        {
            Say(Localizer.T(NoKeygen), s_bad);
            return;
        }
        var old = Secret();
        var pass = Secret();
        var repeat = Secret();
        pass.PlaceholderText = Localizer.T("empty: no passphrase");
        var body = new StackPanel();
        if (key.Protection == KeyProtection.Passphrase)
        {
            body.Children.Add(Row("Current passphrase", old));
        }
        body.Children.AddRange([Row("New passphrase", pass), Row("Repeat the passphrase", repeat)]);
        OpenForm(Format("Passphrase of {0}", key.Name), body, Localizer.T("Change"),
            () => ChangePassphraseAsync(key, old.Text ?? string.Empty, pass.Text ?? string.Empty, repeat.Text ?? string.Empty));
        (key.Protection == KeyProtection.Passphrase ? old : pass).Focus();
    }

    public async Task<bool> ChangePassphraseAsync(SshKeyPair key, string oldPassphrase, string newPassphrase, string repeat)
    {
        if (_request.KeyGen is not { } keygen || key.PrivatePath is not { } path)
        {
            return false;
        }
        if (newPassphrase != repeat)
        {
            FormProblem = Localizer.T("The two passphrases differ.");
            return false;
        }
        if (newPassphrase.Length is > 0 and < 5)
        {
            FormProblem = Localizer.T("A passphrase needs at least 5 characters (ssh-keygen refuses shorter ones).");
            return false;
        }
        try
        {
            await keygen.ChangePassphraseAsync(path, oldPassphrase, newPassphrase, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            FormProblem = ex.Message.Contains("passphrase", StringComparison.OrdinalIgnoreCase) && key.Protection == KeyProtection.Passphrase
                ? Localizer.T("The current passphrase is wrong.") : ex.Message;
            return false;
        }
        CloseForm();
        Reload();
        Say(newPassphrase.Length == 0 ? Format("{0} has no passphrase now.", key.Name) : Format("{0} has a new passphrase.", key.Name));
        return true;
    }

    /// <summary>Delete: asked in the form; the private key and its .pub go to the trash.</summary>
    public void AskDelete(SshKeyPair key)
    {
        var files = new[] { key.PrivatePath, key.PublicPath }.OfType<string>().Select(Path.GetFileName);
        var body = new StackPanel();
        body.Children.AddRange([
            new TextBlock { Text = string.Join(", ", files), FontFamily = s_mono, FontSize = 12.5, Classes = { "noloc" }, Margin = new Thickness(0, 0, 0, 6) },
            new TextBlock { Text = key.HasPrivateKey ? "Servers that know only this key will not let you log in any more. The files go to the trash." : "The files go to the trash.", FontSize = 12.5, TextWrapping = TextWrapping.Wrap },
        ]);
        OpenForm(Format("Delete the key {0}?", key.Name), body, Localizer.T("Delete"), () => DeleteAsync(key), danger: true);
    }

    public async Task<bool> DeleteAsync(SshKeyPair key)
    {
        if (_request.MoveToTrash is not { } trash)
        {
            FormProblem = Localizer.T("There is no trash on this computer: delete the files in the panel instead.");
            return false;
        }
        try
        {
            foreach (var path in new[] { key.PrivatePath, key.PublicPath }.OfType<string>().Where(File.Exists))
            {
                await trash(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            FormProblem = ex.Message;
            Reload();
            return false;
        }
        CloseForm();
        Reload();
        Say(Format("{0} is in the trash.", key.Name));
        return true;
    }

    // ------------------------------------------------------------------ install on a server

    /// <summary>The saved connections a key can be installed through: SFTP and SCP.</summary>
    public IReadOnlyList<RemoteConnection> InstallTargets =>
        [.. _request.Settings.Connections.Where(c => c.Protocol is RemoteProtocol.Sftp or RemoteProtocol.Scp).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];

    public void StartInstall(SshKeyPair key)
    {
        var targets = InstallTargets;
        var body = new StackPanel();
        if (targets.Count == 0)
        {
            body.Children.Add(new TextBlock { Text = "There is no saved SFTP or SCP connection yet: make one in the connection manager first.", FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = s_bad });
            OpenForm(Format("Install {0} on a server", key.Name), body, Localizer.T("Install"), () => Task.CompletedTask);
            return;
        }
        var pick = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "noloc" } };
        pick.ItemsSource = targets.Select(c => $"{c.Name}  ({c.User}@{c.Host})").ToList();
        pick.SelectedIndex = 0;
        body.Children.AddRange([
            Row("Server", pick),
            new TextBlock { Text = "Logs in with the connection's settings and adds the public key to ~/.ssh/authorized_keys there.", FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap },
        ]);
        OpenForm(Format("Install {0} on a server", key.Name), body, Localizer.T("Install"),
            async () =>
            {
                if (pick.SelectedIndex >= 0)
                {
                    await InstallAsync(key, targets[pick.SelectedIndex]);
                }
            });
    }

    /// <summary>Installs the key through the connection; the result is said in the form, which then offers to log in with the key.</summary>
    public async Task<AuthorizedKeyResult?> InstallAsync(SshKeyPair key, RemoteConnection connection)
    {
        if (key.PublicLine is not { } line || _request.Install is not { } install)
        {
            return null;
        }
        AuthorizedKeyResult result;
        try
        {
            result = await install(connection, line, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            FormProblem = Format("Could not install the key on {0}: {1}", connection.Name, ex.Message);
            return null;
        }
        var said = result == AuthorizedKeyResult.Added
            ? Format("The key was added on {0}.", connection.Name)
            : Format("{0} knows this key already: nothing was changed.", connection.Name);
        var usesIt = key.PrivatePath is { } own && string.Equals(connection.KeyFile, own, StringComparison.Ordinal);
        if (key.PrivatePath is null || usesIt)
        {
            CloseForm();
            Say(said);
            return result;
        }
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock
        {
            Text = Format("Log in to {0} with this key from now on? The connection then uses the key file instead of a password or the SSH agent.", connection.Name),
            FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Classes = { "noloc" },
        });
        // the password saved for the connection is not needed any more (20 December 2026: it stayed in the store)
        CheckBox? forget = null;
        if (_request.HasSavedPassword?.Invoke(connection) == true && _request.ForgetPassword is not null)
        {
            forget = new CheckBox { Content = Localizer.T("Forget the saved password"), IsChecked = true };
            body.Children.Add(forget);
        }
        ForgetPasswordSwitch = forget;
        OpenForm(said, body, Localizer.T("Use the key"), () =>
        {
            UseKeyFor(connection, key, forgetPassword: forget?.IsChecked == true);
            return Task.CompletedTask;
        });
        return result;
    }

    /// <summary>The "Forget the saved password" switch of the last Use the key question (tests).</summary>
    internal CheckBox? ForgetPasswordSwitch { get; private set; }

    /// <summary>The connection logs in with the key file from now on (saved), its own saved password forgotten when asked.</summary>
    public void UseKeyFor(RemoteConnection connection, SshKeyPair key, bool forgetPassword = false)
    {
        if (key.PrivatePath is not { } path)
        {
            return;
        }
        connection.KeyFile = path;
        connection.UseSshAgent = false;
        if (forgetPassword && _request.ForgetPassword is { } forget)
        {
            forget(connection);
            connection.SavePassword = false;
        }
        _request.Save();
        CloseForm();
        Say(Format("{0} logs in with {1} now.", connection.Name, key.Name));
    }

    // ------------------------------------------------------------------ known hosts

    private (string Host, int Port)? CheckedHost => KnownHosts.ParseHost(_check.Text ?? string.Empty);

    private bool Shown(KnownHostEntry entry)
    {
        var search = (_search.Text ?? string.Empty).Trim();
        if (search.Length > 0 && !entry.Contains(search))
        {
            return false;
        }
        return CheckedHost is not { } host || entry.Matches(host.Host, host.Port);
    }

    private void ShowHosts()
    {
        _hostList.Children.Clear();
        if (CheckedHost is { } host)
        {
            var count = _hosts.Count(e => e.Matches(host.Host, host.Port));
            _checkResult.Text = count == 0 ? Localizer.T("No entry for this host") : Format("Matches {0} entries", count);
            _checkResult.Foreground = count == 0 ? s_warn : s_ok;
        }
        else
        {
            _checkResult.Text = string.Empty;
        }
        var shown = _hosts.Where(Shown).ToList();
        if (shown.Count == 0)
        {
            _hostList.Children.Add(new TextBlock
            {
                Text = _hosts.Count == 0 ? "No trusted hosts yet: they are added when you first connect to a server." : "No entry matches.",
                FontSize = 13, Opacity = 0.75, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        foreach (var group in shown.GroupBy(e => e.Source))
        {
            _hostList.Children.Add(new TextBlock
            {
                Text = group.Key == KnownHostSource.OpenSsh ? "OpenSSH (known_hosts)" : "NextCommander's trusted servers",
                FontSize = 12.5, FontWeight = FontWeight.SemiBold, Opacity = 0.75, Margin = new Thickness(2, 10, 0, 2),
            });
            foreach (var entry in group)
            {
                _hostList.Children.Add(HostRow(entry));
            }
        }
    }

    private Border HostRow(KnownHostEntry entry)
    {
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        if (entry.IsHashed)
        {
            top.Children.Add(new TextBlock { Text = "Hashed host name", FontSize = 13, FontStyle = FontStyle.Italic, VerticalAlignment = VerticalAlignment.Center });
        }
        else
        {
            top.Children.Add(new TextBlock { Text = entry.Hosts, FontSize = 13, FontWeight = FontWeight.SemiBold, Classes = { "noloc" }, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 420 });
        }
        if (entry.Kind.Length > 0)
        {
            top.Children.Add(Chip(entry.Kind, translate: false));
        }
        if (entry.Marker.Length > 0)
        {
            top.Children.Add(Chip(entry.Marker, entry.Marker == "@revoked" ? s_bad : null, translate: false));
        }
        if (entry.Source == KnownHostSource.Program && entry.Comment.Length > 0)
        {
            top.Children.Add(Chip(entry.Comment.ToUpperInvariant(), translate: false));
        }
        var lines = new StackPanel();
        lines.Children.Add(top);
        lines.Children.Add(new TextBlock { Text = entry.Fingerprint, FontFamily = s_mono, FontSize = 12, Opacity = 0.8, Margin = new Thickness(0, 2, 0, 0), Classes = { "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis });
        var delete = Small("Delete", "MiTrash", "Forgets the server's key: the next connection asks again", () =>
        {
            DeleteHost(entry);
            return Task.CompletedTask;
        });
        delete.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        DockPanel.SetDock(delete, Dock.Right);
        row.Children.AddRange([delete, lines]);
        var card = new Border { Child = row, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(12, 6), Margin = new Thickness(0, 4, 0, 0) };
        card[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlBackgroundChromeMediumLowBrush");
        card[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");
        return card;
    }

    /// <summary>Removes the entry: its line of known_hosts (the file before kept as known_hosts.old), or the program's own entry.</summary>
    public void DeleteHost(KnownHostEntry entry)
    {
        try
        {
            if (entry.Source == KnownHostSource.Program)
            {
                if (entry.ProgramKey is { } key && _request.Settings.KnownHosts.Remove(key))
                {
                    _request.Save();
                }
            }
            else
            {
                KnownHosts.RemoveLines(_request.KnownHostsPath, [entry.LineNumber]);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say(ex.Message, s_bad);
        }
        Reload();
    }
}
