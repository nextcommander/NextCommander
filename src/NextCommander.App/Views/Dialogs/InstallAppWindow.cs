using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services.Design;
using NextCommander.Platform;

namespace NextCommander.App.Views.Dialogs;

/// <summary>What the install window shows and what it may do (the main window fills it).</summary>
public sealed class InstallAppRequest
{
    /// <summary>The window's title: the mounted image's volume name.</summary>
    public required string Title { get; init; }

    /// <summary>The image the items come from (eject / trash offered), or null for an app outside an image.</summary>
    public string? ImagePath { get; init; }

    /// <summary>The apps and installer packages that can be installed.</summary>
    public required IReadOnlyList<string> Items { get; init; }

    /// <summary>Where apps go (/Applications, or ~/Applications).</summary>
    public required string TargetFolder { get; init; }

    /// <summary>Moves the installed app that is replaced away (the trash).</summary>
    public Func<string, Task> MoveToTrash { get; init; } = _ => Task.CompletedTask;

    /// <summary>Opens a path with the system: starts an installed app, opens a package in Apple's Installer.</summary>
    public Action<string> Open { get; init; } = _ => { };

    /// <summary>Shows the installed app in a panel.</summary>
    public Func<string, Task> ShowInFolder { get; init; } = _ => Task.CompletedTask;

    /// <summary>Ejects the image; true: also moves the image file to the trash.</summary>
    public Func<bool, Task> Eject { get; init; } = _ => Task.CompletedTask;
}

public enum InstallState
{
    Ready,
    Asking,
    Copying,
    Done,
    Failed,
}

/// <summary>
/// macOS: installing the app of a disk image the way Finder's image window does it (user's request, 5 December 2026):
/// the app's own icon, an arrow and the Applications folder; dragging the app onto Applications or Install copies it
/// (progress from the copied bytes), an installed one of the same name is replaced only after asking here; at the end
/// the app can be opened or shown, and on closing the image is ejected (and moved to the trash) as the switches say.
/// </summary>
public sealed class InstallAppWindow : Window
{
    private const int IconPixels = 160;
    private const string Arrow = "M2,8 L13,8 M9,4 L13,8 L9,12";
    private const string Warn = "M8,2 L14.5,13.5 L1.5,13.5 Z M8,6.5 L8,9.5 M8,11.5 L8,11.6";
    private const string Info = "M14,8 A6,6 0 1 1 2,8 A6,6 0 1 1 14,8 Z M8,7.5 L8,11 M8,5 L8,5.1";

    private readonly InstallAppRequest _request;
    private readonly Dictionary<string, Border> _tiles = new(StringComparer.Ordinal);
    private readonly Border _target;
    private readonly Control _arrow;
    private readonly Border _status = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11) };
    private readonly ContentControl _statusIcon = new() { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };
    private readonly TextBlock _statusText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _statusButtons = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 10, 0, 0), IsVisible = false };
    private readonly ProgressBar _progress = new() { Height = 6, Minimum = 0, Maximum = 1, CornerRadius = new CornerRadius(3), IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
    private readonly CheckBox _eject = new() { IsChecked = true };
    private readonly CheckBox _trash = new() { IsChecked = false };
    private readonly Button _primary = Nc.Button("Install", "primary");
    private readonly Button _secondary = Nc.Button("Show in folder");
    private readonly Button _close = Nc.Button("Cancel");
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private string? _dragged;
    private long _copyTotal;

    public InstallAppWindow(InstallAppRequest request)
    {
        _request = request;
        Nc.Apply(this);
        Title = request.Title;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Selected = request.Items.FirstOrDefault(i => !MacAppInstaller.IsPackage(i)) ?? (request.Items.Count > 0 ? request.Items[0] : null);

        // the head: the image and what it holds
        var badge = new Border { Classes = { "nc-badge-lg" }, Child = Nc.Icon(Nc.Icons.Disk, 22, "NcAccentBrush"), VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = request.Title, Classes = { "nc-title", "noloc" } };
        var meta = new TextBlock
        {
            Text = request.ImagePath is { } image ? Path.GetFileName(image) : Path.GetDirectoryName(request.Items[0]) ?? string.Empty,
            Classes = { "nc-meta", "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var head = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        head.Children.AddRange([badge, new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { title, meta } }]);

        // the stage: the apps → the Applications folder, as in Finder's image window
        var items = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in request.Items)
        {
            var tile = Tile(item);
            _tiles[item] = tile;
            items.Children.Add(tile);
        }
        _arrow = Nc.Icon(Arrow, 34, "NcFaintBrush", 2);
        _arrow.Margin = new Thickness(18, 0);
        _target = TargetTile();
        Highlight(false);
        var stageGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*") };
        Grid.SetColumn(_arrow, 1);
        Grid.SetColumn(_target, 2);
        stageGrid.Children.AddRange([items, _arrow, _target]);
        var stage = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(24, 26),
            Child = stageGrid,
        };
        stage[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurface2Brush");
        stage[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");

        // the status line: what to do, the copy, a question, the result
        var statusRow = new DockPanel();
        DockPanel.SetDock(_statusIcon, Dock.Left);
        statusRow.Children.AddRange([_statusIcon, _statusText]);
        _status.Child = new StackPanel { Children = { statusRow, _progress, _statusButtons } };

        var content = new StackPanel { Spacing = 16, Margin = new Thickness(24, 20, 24, 22), Children = { head, stage, _status } };
        if (request.ImagePath is not null)
        {
            _eject.IsCheckedChanged += (_, _) => _trash.IsEnabled = _eject.IsChecked == true;
            content.Children.Add(Nc.Options(
                Nc.Option(_eject, "Eject the disk image when closing", "Its volume leaves Finder and the drive list."),
                Nc.Option(_trash, "Move the disk image to the trash", "Only after an app was installed from it.")));
        }

        // the footer: the buttons (where apps go is under the Applications folder)
        _primary.IsDefault = true;
        _close.IsCancel = true;
        _secondary.IsVisible = false;
        _primary.Click += async (_, _) => await PrimaryAsync();
        _secondary.Click += async (_, _) =>
        {
            if (Installed is { } installed)
            {
                await _request.ShowInFolder(installed);
                Close();
            }
        };
        _close.Click += (_, _) => Close();

        var root = new DockPanel();
        var footer = Nc.Footer([], _close, _secondary, _primary);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.AddRange([footer, content]);
        Content = root;

        _progressTimer.Tick += (_, _) => UpdateProgress();
        Closed += (_, _) => Finished = FinishAsync();
        Show(InstallState.Ready);
    }

    /// <summary>The app or package Install acts on.</summary>
    public string? Selected { get; private set; }

    public InstallState State { get; private set; }

    /// <summary>Where the app was installed (after <see cref="InstallState.Done"/>).</summary>
    public string? Installed { get; private set; }

    /// <summary>The text of the status line (tests).</summary>
    public string StatusText => _statusText.Text ?? string.Empty;

    /// <summary>The text of the main button (tests).</summary>
    public string PrimaryText => Nc.TextOf(_primary);

    public bool EjectWhenClosing
    {
        get => _eject.IsChecked == true;
        set => _eject.IsChecked = value;
    }

    public bool TrashImage
    {
        get => _trash.IsChecked == true;
        set => _trash.IsChecked = value;
    }

    /// <summary>The eject after closing (tests wait for it).</summary>
    public Task? Finished { get; private set; }

    public void Select(string item)
    {
        if (State is InstallState.Copying or InstallState.Asking || !_tiles.ContainsKey(item))
        {
            return;
        }
        Selected = item;
        Show(InstallState.Ready);
    }

    /// <summary>Install / Open installer / Open the app, by the state.</summary>
    public async Task PrimaryAsync()
    {
        if (State == InstallState.Done && Installed is { } installed)
        {
            _request.Open(installed);
            Close();
            return;
        }
        await InstallAsync();
    }

    /// <summary>Installs the selected item: a package opens in Apple's Installer, an app is copied (asking first when one is there).</summary>
    public async Task InstallAsync()
    {
        if (Selected is not { } item || State is InstallState.Copying or InstallState.Asking)
        {
            return;
        }
        if (MacAppInstaller.IsPackage(item))
        {
            _request.Open(item);
            Installed = null;
            Show(InstallState.Done, Format("Apple's Installer is open for {0}.", Path.GetFileName(item)));
            return;
        }
        if (Directory.Exists(TargetOf(item)))
        {
            Show(InstallState.Asking);
            return;
        }
        await CopyAsync(item);
    }

    /// <summary>The question's answer: the installed app to the trash, then the copy.</summary>
    public async Task ReplaceAsync()
    {
        if (State != InstallState.Asking || Selected is not { } item)
        {
            return;
        }
        try
        {
            await _request.MoveToTrash(TargetOf(item));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(InstallState.Failed, ex.Message);
            return;
        }
        await CopyAsync(item);
    }

    /// <summary>The question's other answer: nothing is changed.</summary>
    public void KeepInstalled()
    {
        if (State == InstallState.Asking)
        {
            Show(InstallState.Ready);
        }
    }

    private string TargetOf(string item) => Path.Combine(_request.TargetFolder, Path.GetFileName(item.TrimEnd('/')));

    private async Task CopyAsync(string item)
    {
        _copyTotal = Math.Max(1, await Task.Run(() => MacAppInstaller.SizeOf(item)));
        Show(InstallState.Copying);
        _progressTimer.Start();
        try
        {
            Installed = await MacAppInstaller.InstallAppAsync(item, _request.TargetFolder, CancellationToken.None);
            Show(InstallState.Done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Show(InstallState.Failed, ex.Message);
        }
        finally
        {
            _progressTimer.Stop();
        }
    }

    private void UpdateProgress()
    {
        if (Selected is { } item && State == InstallState.Copying)
        {
            var done = Math.Min(1.0, MacAppInstaller.SizeOf(TargetOf(item)) / (double)_copyTotal);
            _progress.Value = done;
            _statusText.Text = Format("Copying {0}… {1}", NameOf(item), done.ToString("P0", CultureInfo.CurrentCulture));
        }
    }

    /// <summary>On closing: the image ejected (and moved to the trash after an install) as the switches say.</summary>
    private async Task FinishAsync()
    {
        _progressTimer.Stop();
        if (_request.ImagePath is null || !EjectWhenClosing)
        {
            return;
        }
        try
        {
            await _request.Eject(TrashImage && Installed is not null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Serilog.Log.Warning(ex, "The disk image could not be ejected");
        }
    }

    // ------------------------------------------------------------ look

    private void Show(InstallState state, string? message = null)
    {
        State = state;
        var item = Selected;
        var name = item is null ? string.Empty : NameOf(item);
        var package = item is not null && MacAppInstaller.IsPackage(item);
        var folder = Path.GetFileName(_request.TargetFolder.TrimEnd('/'));
        _progress.IsVisible = state == InstallState.Copying;
        _progress.Value = 0;
        _statusButtons.Children.Clear();
        _statusButtons.IsVisible = false;
        _primary.IsEnabled = state is not (InstallState.Copying or InstallState.Asking) && item is not null;
        _secondary.IsVisible = state == InstallState.Done && Installed is not null;
        _close.Content = state == InstallState.Done ? Core.Localization.Localizer.T("Done") : Core.Localization.Localizer.T("Cancel");
        _close.IsEnabled = state != InstallState.Copying;
        _arrow.IsVisible = !package;
        _target.Opacity = package ? 0.35 : 1;
        SetPrimary(state == InstallState.Done && Installed is not null ? Format("Open {0}", name) : package ? "Open installer" : "Install");
        foreach (var (path, tile) in _tiles)
        {
            Mark(tile, ReferenceEquals(path, item) || path == item);
        }

        switch (state)
        {
            case InstallState.Ready:
                Status("NcSurface3Brush", Info, "NcMutedBrush", package
                    ? Format("{0} installs with Apple's Installer.", Path.GetFileName(item!))
                    : Format("Drag {0} onto {1}, or press Install.", name, folder));
                break;
            case InstallState.Asking:
                Status("NcWarnSoftBrush", Warn, "NcWarnBrush", Format("{0} is already in {1}. Replace it? The installed one goes to the trash.", name, folder));
                var keep = Nc.Button("Keep the installed one", "sm");
                keep.Click += (_, _) => KeepInstalled();
                var replace = Nc.Button("Replace", "primary sm");
                replace.Click += async (_, _) => await ReplaceAsync();
                _statusButtons.Children.AddRange([keep, replace]);
                _statusButtons.IsVisible = true;
                break;
            case InstallState.Copying:
                Status("NcAccentSoftBrush", Info, "NcAccentBrush", Format("Copying {0}… {1}", name, 0.0.ToString("P0", CultureInfo.CurrentCulture)));
                break;
            case InstallState.Done:
                Status("NcOkSoftBrush", Nc.Icons.Check, "NcOkBrush", message ?? Format("{0} is installed in {1}.", name, folder));
                break;
            case InstallState.Failed:
                Status("NcBadSoftBrush", Warn, "NcBadBrush", message ?? string.Empty);
                break;
        }
    }

    private void SetPrimary(string text) => _primary.Content = Core.Localization.Localizer.T(text);

    private void Status(string background, string icon, string iconBrush, string text)
    {
        _status[!Border.BackgroundProperty] = new DynamicResourceExtension(background);
        _statusIcon.Content = Nc.Icon(icon, 16, iconBrush, 1.7);
        _statusText.Text = text;
    }

    private static void Mark(Border tile, bool selected)
    {
        tile[!Border.BackgroundProperty] = new DynamicResourceExtension(selected ? "NcAccentSoftBrush" : "NcSurface2Brush");
        tile[!Border.BorderBrushProperty] = new DynamicResourceExtension(selected ? "NcAccentBrush" : "NcSurface2Brush");
    }

    /// <summary>An app or package: its own icon, its name, what it is; it can be dragged onto Applications.</summary>
    private Border Tile(string item)
    {
        var package = MacAppInstaller.IsPackage(item);
        var name = new TextBlock
        {
            Text = package ? Path.GetFileName(item) : NameOf(item), FontWeight = FontWeight.SemiBold, FontSize = 13.5,
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis,
            Classes = { "noloc" },
        };
        var kind = new TextBlock
        {
            Text = Core.Localization.Localizer.T(package ? "Installer package" : "Application"), HorizontalAlignment = HorizontalAlignment.Center,
            Classes = { "nc-meta" },
        };
        var tile = new Border
        {
            Width = 148, Padding = new Thickness(12, 14), Margin = new Thickness(4), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.5),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new StackPanel { Spacing = 8, Children = { BigIcon(item, Nc.Icons.File), name, kind } },
        };
        Avalonia.Automation.AutomationProperties.SetName(tile, Path.GetFileName(item));
        ToolTip.SetTip(tile, Path.GetFileName(item));
        tile.PointerPressed += async (_, e) =>
        {
            if (!e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed)
            {
                return;
            }
            Select(item);
            if (e.ClickCount == 2)
            {
                await InstallAsync();
                return;
            }
            if (package || State != InstallState.Ready)
            {
                return;
            }
            _dragged = item;
            var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText("nc-install:" + item));
            try
            {
                await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                Serilog.Log.Warning(ex, "Drag and drop failed");
            }
            finally
            {
                _dragged = null;
                Highlight(false);
            }
        };
        return tile;
    }

    /// <summary>The Applications folder: the drop target.</summary>
    private Border TargetTile()
    {
        var name = new TextBlock
        {
            Text = Path.GetFileName(_request.TargetFolder.TrimEnd('/')), FontWeight = FontWeight.SemiBold, FontSize = 13.5,
            TextAlignment = TextAlignment.Center, Classes = { "noloc" },
        };
        var path = new TextBlock { Text = _request.TargetFolder, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "nc-meta", "noloc" } };
        var tile = new Border
        {
            Width = 148, Padding = new Thickness(12, 14), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1.5),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Spacing = 8, Children = { BigIcon(_request.TargetFolder, Nc.Icons.Folder), name, path } },
        };
        Avalonia.Automation.AutomationProperties.SetName(tile, "Applications folder");
        DragDrop.SetAllowDrop(tile, true);
        tile.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = _dragged is not null ? DragDropEffects.Copy : DragDropEffects.None;
            Highlight(_dragged is not null);
        });
        tile.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Highlight(false));
        tile.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            Highlight(false);
            if (_dragged is { } item)
            {
                e.DragEffects = DragDropEffects.Copy;
                Select(item);
                await InstallAsync();
            }
        });
        return tile;
    }

    private void Highlight(bool on)
    {
        _target[!Border.BackgroundProperty] = new DynamicResourceExtension(on ? "NcAccentSoftBrush" : "NcSurface2Brush");
        _target[!Border.BorderBrushProperty] = new DynamicResourceExtension(on ? "NcAccentBrush" : "NcLineBrush");
    }

    /// <summary>The system's icon of the path at 80 DIP (macOS: the app's own), else a glyph.</summary>
    private static Control BigIcon(string path, string glyph)
    {
        if (OperatingSystem.IsMacOS() && Services.Icons.SystemFolderIcons.MacIcon(path, IconPixels) is { } bitmap)
        {
            return new Image { Source = bitmap, Width = 80, Height = 80, HorizontalAlignment = HorizontalAlignment.Center };
        }
        var icon = Nc.Icon(glyph, 56, "NcMutedBrush", 1.2);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.Margin = new Thickness(12);
        return icon;
    }

    private static string NameOf(string item) => Path.GetFileNameWithoutExtension(item.TrimEnd('/'));

#pragma warning disable CA1863 // the pattern is the translation of the running language
    private static string Format(string pattern, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Core.Localization.Localizer.T(pattern), args);
#pragma warning restore CA1863
}
