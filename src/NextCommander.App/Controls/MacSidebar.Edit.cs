using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Platform;

namespace NextCommander.App.Controls;

/// <summary>
/// Editing the sidebar as in Finder (user's request, 20 December 2026): a right click on a row (Open in New Tab, Send
/// the selected files with AirDrop, Remove from Sidebar, Sidebar Settings...), the favorites put in order by dragging
/// them, and drops from the panels or other programs: folders between the favorites become favorites at that place,
/// items over a folder, disk or favorite are copied there (Shift: moved), files over AirDrop are sent with it.
/// </summary>
public sealed partial class MacSidebar
{
    /// <summary>
    /// What a row stands for: the id it is left out by (<see cref="MacSidebarItems"/>), the place a drop goes to, its
    /// hotlist entry (a favorite of the user), whether it is AirDrop, whether it is in the Favorites section.
    /// </summary>
    internal sealed record RowInfo(string? HideId, VfsPath? Target = null, HotlistEntry? Favorite = null, bool IsAirDrop = false, bool InFavorites = false,
        bool IsTrash = false);

    private readonly Dictionary<Border, RowInfo> _rows = [];
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _marker = new() { Height = 2, CornerRadius = new CornerRadius(1), IsVisible = false };

    // the index in _list after the last Favorites row (0: no Favorites section)
    private int _favoritesEnd;

    // a favorite pressed with the left button: where, and whether it has been dragged far enough to move
    private Border? _pressed;
    private Point _pressedAt;
    private bool _dragged;

    // the row lit by a drop going on
    private Border? _dropRow;

    private bool Shows(string id) => MacSidebarItems.Shows(_vm.Settings, id);

    /// <summary>The sidebar item a drive belongs to, as Finder's Settings > Sidebar groups them.</summary>
    internal static string DriveItemId(DriveItem drive, bool ejectable) => drive.Kind switch
    {
        DriveKind.Network => MacSidebarItems.Servers,
        DriveKind.CloudFolder => MacSidebarItems.CloudStorage,
        DriveKind.Phone => MacSidebarItems.Devices,
        DriveKind.Fixed when !ejectable => MacSidebarItems.HardDisks,
        _ => MacSidebarItems.ExternalDisks,
    };

    private void InitializeEditing()
    {
        _overlay.Children.Add(_marker);
        _marker[!Border.BackgroundProperty] = _marker.GetResourceObservable("SystemControlHighlightAccentBrush").ToBinding();
        DragDrop.SetAllowDrop(this, true);
        // moving between a row's parts (icon, text) leaves one element and enters another: the leave clears the
        // feedback and the enter, not only the next move, puts it back (user's report, 20 December 2026: it flickered)
        AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => EndDropFeedback());
    }

    private void AttachEditing(Border row, RowInfo info)
    {
        _rows[row] = info;
        row.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Right)
            {
                e.Handled = true;
                MenuFor(row, info).Open(row);
            }
        };
        if (info.Favorite is null)
        {
            return;
        }
        // a favorite of the user is put in order by dragging it (Finder's own folders stay at the top)
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
            {
                _pressed = row;
                _pressedAt = e.GetPosition(_list);
                _dragged = false;
            }
        };
        row.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(_pressed, row))
            {
                return;
            }
            var at = e.GetPosition(_list);
            if (!_dragged && Math.Abs(at.Y - _pressedAt.Y) > 4)
            {
                _dragged = true;
                e.Pointer.Capture(row);
                row.Opacity = 0.5;
            }
            if (_dragged)
            {
                ShowMarker(FavoriteGap(at.Y).MarkerY);
            }
        };
        row.PointerReleased += (_, e) =>
        {
            if (!ReferenceEquals(_pressed, row))
            {
                return;
            }
            _pressed = null;
            row.Opacity = 1;
            HideMarker();
            if (_dragged)
            {
                e.Pointer.Capture(null);
                MoveFavoriteTo(info.Favorite, FavoriteGap(e.GetPosition(_list).Y).Before);
            }
        };
        row.PointerCaptureLost += (_, _) =>
        {
            if (ReferenceEquals(_pressed, row) && !_dragged)
            {
                _pressed = null;
            }
        };
    }

    /// <summary>
    /// Whether the release on <paramref name="row"/> ends a drag of it (the row's click is not an opening then). Asked by
    /// the opening handler, which was added before the drag's own and so runs first.
    /// </summary>
    private bool EndsDrag(Border row) => ReferenceEquals(_pressed, row) && _dragged;

    /// <summary>Moves a favorite before another one (tests call it as a drag would).</summary>
    internal void MoveFavoriteTo(HotlistEntry entry, HotlistEntry? before) => _vm.MoveFavorite(entry, before);

    private ContextMenu MenuFor(Border row, RowInfo info)
    {
        var menu = new ContextMenu();
        var icons = _vm.Settings.ShowMenuIcons;
        MenuItem Item(string header, string icon, Func<Task> run)
        {
            var item = new MenuItem { Header = header, Icon = icons ? MenuIcons.Create(icon) : null };
            item.Click += async (_, _) => await run();
            menu.Items.Add(item);
            return item;
        }
        if (info.Target is { } target)
        {
            Item("Open in New Tab", "nc_OpenNewTab", () => _vm.ActiveSide.OpenTabAsync(target, activate: true));
        }
        if (info.IsAirDrop)
        {
            Item("Send the selected files", "nc_AirDrop", () => _vm.SendWithAirDropAsync(MainWindowViewModel.LocalSelection(_vm.ActivePanel)))
                .IsEnabled = MainWindowViewModel.LocalSelection(_vm.ActivePanel).Count > 0;
        }
        if (menu.Items.Count > 0)
        {
            menu.Items.Add(new Separator());
        }
        if (info.Favorite is not null || info.HideId is not null)
        {
            Item("Remove from Sidebar", "sidebar.remove", () =>
            {
                RemoveRow(info);
                return Task.CompletedTask;
            });
        }
        Item("Sidebar Settings...", "nc_Config", () => _vm.ExecuteAsync("nc_Config Sidebar"));
        return menu;
    }

    /// <summary>A favorite leaves the hotlist; another item is left out of the sidebar (tests call it as the menu would).</summary>
    internal void RemoveRow(RowInfo info)
    {
        if (info.Favorite is { } favorite)
        {
            _vm.RemoveFavorite(favorite);
        }
        else if (info.HideId is { } id)
        {
            _vm.HideSidebarItem(id);
        }
    }

    /// <summary>The info of the row with this text (tests).</summary>
    internal Border? RowOf(string text) => _rows.Keys.FirstOrDefault(r => r.Tag as string == text);

    internal RowInfo? InfoOf(string text) => _rows.FirstOrDefault(r => r.Key.Tag as string == text).Value;

    /// <summary>The texts of a row's right-click menu (tests).</summary>
    internal IEnumerable<string> MenuTexts(string text) => _rows.Where(r => r.Key.Tag as string == text)
        .SelectMany(r => MenuFor(r.Key, r.Value).Items.OfType<MenuItem>()).Select(i => i.Header as string ?? string.Empty);

    /// <summary>
    /// The place between the favorites nearest to <paramref name="y"/> (in the list's coordinates): the favorite it is
    /// before (null: after the last one) and where its marker goes. Finder's own folders stay above the user's.
    /// </summary>
    private (HotlistEntry? Before, double MarkerY) FavoriteGap(double y)
    {
        var favorites = _list.Children.Take(_favoritesEnd).OfType<Border>()
            .Where(b => _rows.TryGetValue(b, out var i) && i.Favorite is not null).ToList();
        var firstFavorite = favorites.FirstOrDefault();
        var userRows = _list.Children.Take(_favoritesEnd).OfType<Border>().Where(b => _rows.TryGetValue(b, out var i) && i.InFavorites).ToList();
        foreach (var row in favorites)
        {
            if (y < row.Bounds.Top + row.Bounds.Height / 2)
            {
                return (_rows[row].Favorite, row.Bounds.Top);
            }
        }
        var last = favorites.LastOrDefault() ?? userRows.LastOrDefault();
        return (null, last is null ? 0 : last.Bounds.Bottom);
    }

    private void ShowMarker(double y)
    {
        _marker.Width = Math.Max(0, _list.Bounds.Width - 16);
        Canvas.SetLeft(_marker, _list.Margin.Left + 8);
        Canvas.SetTop(_marker, _list.Margin.Top + y - 1);
        _marker.IsVisible = true;
    }

    private void HideMarker() => _marker.IsVisible = false;

    // ---- drops from the panels and other programs ----

    /// <summary>What a drop at a point would do.</summary>
    internal enum DropKind
    {
        None,
        AddFavorite,
        CopyInto,
        AirDrop,
        Trash,
    }

    private (DropKind Kind, Border? Row, HotlistEntry? Before) DropAt(Point inList, bool allFolders, bool anyLocal)
    {
        Border? over = null;
        foreach (var row in _rows.Keys)
        {
            if (row.Bounds.Contains(inList))
            {
                over = row;
                break;
            }
        }
        var inFavorites = _favoritesEnd > 0 && _list.Children.Count > 0
            && inList.Y <= (_list.Children[Math.Min(_favoritesEnd, _list.Children.Count) - 1].Bounds.Bottom + 6)
            && inList.Y >= _list.Children.Take(_favoritesEnd).OfType<DockPanel>().FirstOrDefault(d => d.Tag as string == "header:Favorites")?.Bounds.Top;
        if (over is not null && _rows[over] is var info)
        {
            if (info.IsAirDrop)
            {
                return anyLocal ? (DropKind.AirDrop, over, null) : (DropKind.None, null, null);
            }
            if (info.IsTrash)
            {
                // as Finder: items of this computer dropped on the Trash go into it
                return anyLocal ? (DropKind.Trash, over, null) : (DropKind.None, null, null);
            }
            // the middle of a place: into it; its edges in Favorites: a new favorite at that place
            var edge = Math.Min(inList.Y - over.Bounds.Top, over.Bounds.Bottom - inList.Y) < over.Bounds.Height * 0.25;
            if (info.Target is not null && !(edge && info.InFavorites && allFolders))
            {
                return (DropKind.CopyInto, over, null);
            }
        }
        if (inFavorites == true && allFolders)
        {
            return (DropKind.AddFavorite, null, FavoriteGap(inList.Y).Before);
        }
        return (DropKind.None, null, null);
    }

    private static IReadOnlyList<string> LocalPathsOf(DragEventArgs e)
    {
        if (FilePanelView.ActiveDrag is { } drag)
        {
            return [.. drag.Entries.Where(x => x.Path.IsLocal).Select(x => x.Path.Path)];
        }
        try
        {
            return [.. (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()];
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }

    private static bool AllFolders(DragEventArgs e, IReadOnlyList<string> local) => FilePanelView.ActiveDrag is { } drag
        ? drag.Entries.Count > 0 && drag.Entries.All(x => x.IsDirectory)
        : local.Count > 0 && local.All(Directory.Exists);

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var local = LocalPathsOf(e);
        var any = FilePanelView.ActiveDrag is { Entries.Count: > 0 } || local.Count > 0;
        var (kind, row, _) = any ? DropAt(e.GetPosition(_list), AllFolders(e, local), local.Count > 0) : (DropKind.None, null, null);
        LightRow(row);
        if (kind == DropKind.AddFavorite)
        {
            ShowMarker(FavoriteGap(e.GetPosition(_list).Y).MarkerY);
        }
        else
        {
            HideMarker();
        }
        e.DragEffects = kind switch
        {
            DropKind.None => DragDropEffects.None,
            DropKind.AddFavorite => DragDropEffects.Link,
            DropKind.Trash => DragDropEffects.Move,
            DropKind.CopyInto when e.KeyModifiers.HasFlag(KeyModifiers.Shift) => DragDropEffects.Move,
            _ => DragDropEffects.Copy,
        };
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var local = LocalPathsOf(e);
        var drag = FilePanelView.ActiveDrag;
        var (kind, row, before) = DropAt(e.GetPosition(_list), AllFolders(e, local), local.Count > 0);
        EndDropFeedback();
        e.Handled = true;
        e.DragEffects = DragDropEffects.Copy; // we copy ourselves: the source never deletes anything
        switch (kind)
        {
            case DropKind.AirDrop:
                await _vm.SendWithAirDropAsync(local);
                break;
            case DropKind.Trash:
                if (drag is { } dragged)
                {
                    await _vm.MoveDroppedToTrashAsync(dragged.Entries, dragged.Source);
                }
                else
                {
                    var dropped = new List<VfsEntry>();
                    foreach (var path in local)
                    {
                        if (await _vm.ActivePanel.GetEntryAsync(VfsPath.Local(path)) is { } entry)
                        {
                            dropped.Add(entry);
                        }
                    }
                    await _vm.MoveDroppedToTrashAsync(dropped, null);
                }
                break;
            case DropKind.AddFavorite:
                IEnumerable<VfsPath> folders = drag is { } d ? d.Entries.Select(x => x.Path) : local.Select(VfsPath.Local);
                foreach (var folder in folders)
                {
                    _vm.AddFavorite(folder, before);
                }
                break;
            case DropKind.CopyInto when row is not null && _rows[row].Target is { } target:
                var entries = new List<VfsEntry>();
                if (drag is { } inner)
                {
                    entries.AddRange(inner.Entries);
                }
                else
                {
                    foreach (var path in local)
                    {
                        if (await _vm.ActivePanel.GetEntryAsync(VfsPath.Local(path)) is { } entry)
                        {
                            entries.Add(entry);
                        }
                    }
                }
                if (entries.Count > 0)
                {
                    await _vm.DropAsync(new DropRequest(entries, target, e.KeyModifiers.HasFlag(KeyModifiers.Shift), drag?.Source));
                }
                break;
        }
    }

    /// <summary>What a drop of these items at a row would do (tests: the drop's decision without a real drag).</summary>
    internal DropKind DropKindAt(string text, double share, bool allFolders, bool anyLocal = true)
    {
        var row = _rows.Keys.First(r => r.Tag as string == text);
        return DropAt(new Point(row.Bounds.X + 4, row.Bounds.Top + row.Bounds.Height * share), allFolders, anyLocal).Kind;
    }

    private void LightRow(Border? row)
    {
        if (ReferenceEquals(row, _dropRow))
        {
            return;
        }
        _dropRow?.Classes.Set("drop", false);
        _dropRow = row;
        _dropRow?.Classes.Set("drop", true);
    }

    private void EndDropFeedback()
    {
        LightRow(null);
        HideMarker();
    }
}
