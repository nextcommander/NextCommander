using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services.Design;
using NextCommander.Platform.Linux;

namespace NextCommander.App.Views.Dialogs;

/// <summary>What the package install window shows and may do (the main window fills it).</summary>
public sealed class InstallPackageRequest
{
    /// <summary>The .deb / .rpm file.</summary>
    public required string PackagePath { get; init; }

    /// <summary>Moves the package file to the trash after the install (when the switch is on).</summary>
    public Func<string, Task> MoveToTrash { get; init; } = _ => Task.CompletedTask;

    /// <summary>After an install (the panels refresh).</summary>
    public Action Installed { get; init; } = () => { };
}

public enum PackageInstallState
{
    Reading,
    Ready,
    Installing,
    Done,
    Failed,
}

/// <summary>
/// Linux: a .deb / .rpm installed the way a .dmg is on macOS (user's request, 13 December 2026): the package's name,
/// version, architecture and summary and the version installed now; Install runs the system's package manager behind
/// pkexec's password dialog (<see cref="LinuxPackageInstaller"/>), its output shown as it comes; at the end the package
/// file can go to the trash.
/// </summary>
public sealed class InstallPackageWindow : Window
{
    private const string Box = "M2.5,5 L8,2.2 L13.5,5 L13.5,11 L8,13.8 L2.5,11 Z M2.5,5 L8,7.8 L13.5,5 M8,7.8 L8,13.8";
    private const string Warn = "M8,2 L14.5,13.5 L1.5,13.5 Z M8,6.5 L8,9.5 M8,11.5 L8,11.6";
    private const string InfoGlyph = "M14,8 A6,6 0 1 1 2,8 A6,6 0 1 1 14,8 Z M8,7.5 L8,11 M8,5 L8,5.1";

    private readonly InstallPackageRequest _request;
    private readonly TextBlock _title = new() { Classes = { "nc-title", "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Classes = { "noloc" } };
    private readonly Grid _facts = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 6, ColumnSpacing = 16 };
    private readonly Border _status = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11) };
    private readonly ContentControl _statusIcon = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };
    private readonly TextBlock _statusText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly ProgressBar _progress = new() { Height = 6, IsIndeterminate = true, CornerRadius = new CornerRadius(3), IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBox _output = new()
    {
        IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, Height = 150, FontSize = 11.5, IsVisible = false,
        Classes = { "noloc" },
    };
    private readonly CheckBox _trash = new() { IsChecked = false };
    private readonly Button _primary = Nc.Button("Install", "primary");
    private readonly Button _close = Nc.Button("Cancel");
    private readonly System.Text.StringBuilder _lines = new();
    private bool _outputQueued;

    public InstallPackageWindow(InstallPackageRequest request)
    {
        _request = request;
        Nc.Apply(this);
        Title = Path.GetFileName(request.PackagePath);
        Width = 600;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var badge = new Border { Classes = { "nc-badge-lg" }, Child = Nc.Icon(Box, 22, "NcAccentBrush", 1.5), VerticalAlignment = VerticalAlignment.Center };
        _title.Text = LinuxPackageInstaller.NameFromFile(request.PackagePath);
        var meta = new TextBlock { Text = Path.GetFileName(request.PackagePath), Classes = { "nc-meta", "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis };
        var head = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        head.Children.AddRange([badge, new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, meta } }]);

        var card = new Border
        {
            CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(18, 16),
            Child = new StackPanel { Spacing = 12, Children = { _summary, _facts } },
        };
        card[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurface2Brush");
        card[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");

        var statusRow = new DockPanel();
        DockPanel.SetDock(_statusIcon, Dock.Left);
        statusRow.Children.AddRange([_statusIcon, _statusText]);
        _status.Child = new StackPanel { Children = { statusRow, _progress } };
        _output[!TextBox.FontFamilyProperty] = new DynamicResourceExtension("NcMonoFont");

        var content = new StackPanel
        {
            Spacing = 16, Margin = new Thickness(24, 20, 24, 22),
            Children =
            {
                head, card, _status, _output,
                Nc.Options(Nc.Option(_trash, "Move the package to the trash after installing", "Only when the install succeeded.")),
            },
        };

        _primary.IsDefault = true;
        _close.IsCancel = true;
        _primary.Click += async (_, _) => await InstallAsync();
        _close.Click += (_, _) => Close();
        var root = new DockPanel();
        var footer = Nc.Footer([], _close, _primary);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.AddRange([footer, content]);
        Content = root;

        Show(PackageInstallState.Reading);
        Opened += async (_, _) => await ReadAsync();
        Closing += (_, e) => e.Cancel = State == PackageInstallState.Installing; // the package manager is not stopped half way
    }

    public PackageInstallState State { get; private set; }

    /// <summary>The package's fields (after reading).</summary>
    public LinuxPackageInfo? Info { get; private set; }

    /// <summary>The text of the status line (tests).</summary>
    public string StatusText => _statusText.Text ?? string.Empty;

    /// <summary>The text of the main button (tests).</summary>
    public string PrimaryText => Nc.TextOf(_primary);

    /// <summary>The output of the package manager so far (tests).</summary>
    public string OutputText
    {
        get
        {
            lock (_lines)
            {
                return _lines.ToString();
            }
        }
    }

    public bool TrashPackage
    {
        get => _trash.IsChecked == true;
        set => _trash.IsChecked = value;
    }

    /// <summary>Reads the package's fields and the installed version (also called by tests without opening the window).</summary>
    public async Task ReadAsync()
    {
        try
        {
            Info = await LinuxPackageInstaller.ReadInfoAsync(_request.PackagePath, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Info = new LinuxPackageInfo(LinuxPackageInstaller.NameFromFile(_request.PackagePath), string.Empty, string.Empty, string.Empty, null);
            Serilog.Log.Warning(ex, "The package could not be read");
        }
        ShowInfo(Info);
        Show(PackageInstallState.Ready);
    }

    /// <summary>Installs the package through the package manager (pkexec asks for the password).</summary>
    public async Task InstallAsync()
    {
        if (State is PackageInstallState.Installing or PackageInstallState.Reading)
        {
            return;
        }
        if (State == PackageInstallState.Done)
        {
            Close();
            return;
        }
        lock (_lines)
        {
            _lines.Clear();
        }
        _output.Text = string.Empty;
        Show(PackageInstallState.Installing);
        try
        {
            await Task.Run(() => LinuxPackageInstaller.InstallAsync(_request.PackagePath, Append, CancellationToken.None));
            FlushOutput();
            if (Info is { } info)
            {
                Info = info with { InstalledVersion = await LinuxPackageInstaller.InstalledVersionAsync(_request.PackagePath, info.Name, CancellationToken.None) ?? info.Version };
                ShowInfo(Info);
            }
            Show(PackageInstallState.Done);
            _request.Installed();
            if (TrashPackage)
            {
                await _request.MoveToTrash(_request.PackagePath);
            }
        }
        catch (OperationCanceledException)
        {
            FlushOutput();
            Show(PackageInstallState.Ready, "The password was not given; nothing was installed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            FlushOutput();
            Show(PackageInstallState.Failed, ex.Message);
        }
    }

    private void Append(string line)
    {
        lock (_lines)
        {
            _lines.AppendLine(line);
            if (_outputQueued)
            {
                return;
            }
            _outputQueued = true;
        }
        Dispatcher.UIThread.Post(FlushOutput, DispatcherPriority.Background);
    }

    private void FlushOutput()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(FlushOutput);
            return;
        }
        lock (_lines)
        {
            _outputQueued = false;
            _output.Text = _lines.ToString();
        }
        _output.CaretIndex = _output.Text?.Length ?? 0;
    }

    // ------------------------------------------------------------ look

    private void ShowInfo(LinuxPackageInfo info)
    {
        _title.Text = info.Name;
        _summary.Text = info.Summary;
        _summary.IsVisible = info.Summary.Length > 0;
        _facts.Children.Clear();
        _facts.RowDefinitions.Clear();
        var installed = info.InstalledVersion ?? Core.Localization.Localizer.T("Not installed");
        foreach (var (label, value) in new[] { ("Version", info.Version), ("Architecture", info.Architecture), ("Installed version", installed) })
        {
            if (value.Length == 0)
            {
                continue;
            }
            var row = _facts.RowDefinitions.Count;
            _facts.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = new TextBlock { Text = label, Classes = { "nc-meta" } };
            var text = new TextBlock { Text = value, FontSize = 13, Classes = { "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis };
            Grid.SetRow(name, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            _facts.Children.AddRange([name, text]);
        }
    }

    private void Show(PackageInstallState state, string? message = null)
    {
        State = state;
        var name = Info?.Name ?? _title.Text ?? string.Empty;
        var same = Info is { InstalledVersion: { } now, Version.Length: > 0 } i && now == i.Version;
        _progress.IsVisible = state == PackageInstallState.Installing;
        _output.IsVisible = state is PackageInstallState.Installing or PackageInstallState.Failed || (_output.Text?.Length > 0 && state != PackageInstallState.Done);
        _primary.IsEnabled = state is not (PackageInstallState.Installing or PackageInstallState.Reading);
        _primary.IsVisible = state != PackageInstallState.Done;
        _close.Content = Core.Localization.Localizer.T(state == PackageInstallState.Done ? "Done" : "Cancel");
        _close.IsEnabled = state != PackageInstallState.Installing;
        _trash.IsEnabled = state != PackageInstallState.Installing;
        _primary.Content = Core.Localization.Localizer.T(same ? "Reinstall" : Info?.InstalledVersion is not null ? "Update" : "Install");
        switch (state)
        {
            case PackageInstallState.Reading:
                Status("NcSurface3Brush", InfoGlyph, "NcMutedBrush", Format("Reading {0}…", Path.GetFileName(_request.PackagePath)));
                break;
            case PackageInstallState.Ready:
                Status("NcSurface3Brush", InfoGlyph, "NcMutedBrush", message ?? (same
                    ? Format("{0} {1} is installed already. Reinstall puts it back as it is in this package.", name, Info!.Version)
                    : Info?.InstalledVersion is { } older
                        ? Format("{0} {1} is installed. Update replaces it with {2}; the system asks for your password.", name, older, Info.Version)
                        : Format("Install puts {0} on this computer with its dependencies; the system asks for your password.", name)));
                break;
            case PackageInstallState.Installing:
                Status("NcAccentSoftBrush", InfoGlyph, "NcAccentBrush", Format("Installing {0}…", name));
                break;
            case PackageInstallState.Done:
                Status("NcOkSoftBrush", Nc.Icons.Check, "NcOkBrush", Format("{0} is installed.", name));
                break;
            case PackageInstallState.Failed:
                Status("NcBadSoftBrush", Warn, "NcBadBrush", message ?? string.Empty);
                break;
        }
    }

    private void Status(string background, string icon, string iconBrush, string text)
    {
        _status[!Border.BackgroundProperty] = new DynamicResourceExtension(background);
        _statusIcon.Content = Nc.Icon(icon, 16, iconBrush, 1.7);
        _statusText.Text = text;
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    private static string Format(string pattern, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Core.Localization.Localizer.T(pattern), args);
#pragma warning restore CA1863
}
