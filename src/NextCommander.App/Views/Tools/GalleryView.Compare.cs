using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// The gallery's side by side compare (user's request, 20 December 2026): C shows the shown picture and the next one
/// (or the two marked ones) next to each other; F (fit / 100%) and Ctrl+wheel zoom both, scrolling one side scrolls the
/// other; ← / → change the right side; Esc or C go back to one picture. Each side shows its name, size and pixels.
/// </summary>
public sealed partial class GalleryView
{
    private const double MinCompareZoom = 0.05;
    private const double MaxCompareZoom = 8;

    /// <summary>One side of the compare: its own decoded pictures (let go when it changes).</summary>
    private sealed class CompareSide
    {
        public Image Image { get; } = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        public ScrollViewer Scroll { get; } = new();

        public TextBlock Caption { get; } = new() { Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 4) };

        public Decoded? Picture { get; set; }

        public Decoded? Full { get; set; }

        public int Version { get; set; }

        public VfsEntry? Entry { get; set; }

        public void Release()
        {
            Version++;
            Image.Source = null;
            Picture?.Dispose();
            Picture = null;
            Full?.Dispose();
            Full = null;
            Entry = null;
        }
    }

    private readonly Grid _compareHost = new() { IsVisible = false };
    private readonly CompareSide[] _sides = [new(), new()];
    private bool _comparing;
    private int _compareLeft;
    private int _compareRight;
    private double? _compareZoom;
    private bool _syncing;

    /// <summary>Whether two pictures are shown side by side.</summary>
    public bool Comparing => _comparing;

    /// <summary>The two pictures compared (left, right; null while not comparing).</summary>
    public (VfsEntry Left, VfsEntry Right)? CompareItems =>
        _comparing && _sides[0].Entry is { } left && _sides[1].Entry is { } right ? (left, right) : null;

    /// <summary>The captions of the two sides.</summary>
    public IReadOnlyList<string> CompareCaptions => [_sides[0].Caption.Text ?? string.Empty, _sides[1].Caption.Text ?? string.Empty];

    /// <summary>The zoom of both sides (1: their own pixels; null: fitted).</summary>
    public double? CompareZoom => _compareZoom;

    /// <summary>The pictures shown on the two sides.</summary>
    public IReadOnlyList<IImage?> CompareImages => [_sides[0].Image.Source, _sides[1].Image.Source];

    private void BuildCompare()
    {
        _compareHost.ColumnDefinitions = new ColumnDefinitions("*,2,*");
        var divider = new Border { Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x40)) };
        Grid.SetColumn(divider, 1);
        _compareHost.Children.Add(divider);
        for (var i = 0; i < _sides.Length; i++)
        {
            var side = _sides[i];
            var other = _sides[1 - i];
            side.Caption.Classes.Add("noloc"); // a file name
            side.Scroll.Content = side.Image;
            side.Scroll.ScrollChanged += (_, _) =>
            {
                if (_syncing)
                {
                    return;
                }
                _syncing = true;
                other.Scroll.Offset = side.Scroll.Offset; // pan both together
                _syncing = false;
            };
            var root = new DockPanel();
            DockPanel.SetDock(side.Caption, Dock.Top);
            root.Children.AddRange([side.Caption, side.Scroll]);
            Grid.SetColumn(root, i * 2);
            _compareHost.Children.Add(root);
        }
        ApplyCompareBars();
    }

    /// <summary>C: the shown picture and the next one side by side (the two marked ones when exactly two are marked); again: back.</summary>
    private void StartCompare()
    {
        if (_comparing)
        {
            EndCompare();
            return;
        }
        var marked = _request.IsMarked is { } isMarked
            ? Enumerable.Range(0, _items.Count).Where(i => isMarked(_items[i])).ToList()
            : [];
        int left, right;
        if (marked.Count == 2)
        {
            (left, right) = (marked[0], marked[1]);
        }
        else if (_items.Count >= 2)
        {
            left = _index;
            right = NextPicture(_index, 1, left) ?? NextPicture(_index, -1, left) ?? -1;
        }
        else
        {
            left = right = -1;
        }
        if (left < 0 || right < 0 || KindOf(_items[left]) != GalleryKind.Picture || KindOf(_items[right]) != GalleryKind.Picture)
        {
            Note("Two pictures are needed to compare them side by side.");
            return;
        }
        _version++; // a picture still being read for one picture is not shown any more
        StopMedia();
        CancelAsk();
        _index = left;
        _comparing = true;
        _compareLeft = left;
        _compareRight = right;
        _compareZoom = null;
        _placeholder.IsVisible = false;
        _scroll.IsVisible = false;
        _mediaHost.IsVisible = false;
        _compareHost.IsVisible = true;
        UpdateCompareTitle();
        UpdateChips();
        UpdateStrip();
        UpdateInfo();
        ApplyCompareBars();
        Working = Task.WhenAll(LoadSideAsync(0), LoadSideAsync(1));
    }

    /// <summary>Back to one picture (the left one).</summary>
    private void EndCompare()
    {
        if (!_comparing)
        {
            return;
        }
        LeaveCompare();
        Show(_index);
    }

    /// <summary>Leaves the compare without showing anything (<see cref="Show"/> calls it).</summary>
    private void LeaveCompare()
    {
        if (!_comparing)
        {
            return;
        }
        _comparing = false;
        _compareHost.IsVisible = false;
        ReleaseCompare();
    }

    private void ReleaseCompare()
    {
        foreach (var side in _sides)
        {
            side.Release();
        }
    }

    /// <summary>The keys while comparing (every key but I is taken: Delete and the tags are not for two pictures).</summary>
    private bool HandleCompareKey(Key key, KeyModifiers modifiers)
    {
        if (!_comparing)
        {
            return false;
        }
        switch (key)
        {
            case Key.Escape or Key.C:
                EndCompare();
                return true;
            case Key.Right or Key.Down:
                MoveRightSide(1);
                return true;
            case Key.Left or Key.Up:
                MoveRightSide(-1);
                return true;
            case Key.F:
                SetCompareZoom(_compareZoom is null ? 1 : null);
                return true;
            case Key.OemPlus or Key.Add when modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta):
                ZoomCompare(1.25);
                return true;
            case Key.OemMinus or Key.Subtract when modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta):
                ZoomCompare(0.8);
                return true;
            case Key.I:
                return false;
            default:
                return true;
        }
    }

    /// <summary>The next picture from <paramref name="from"/> in the direction, never <paramref name="skip"/>.</summary>
    private int? NextPicture(int from, int direction, int skip)
    {
        for (var at = from + direction; at >= 0 && at < _items.Count; at += direction)
        {
            if (at != skip && KindOf(_items[at]) == GalleryKind.Picture)
            {
                return at;
            }
        }
        return null;
    }

    private void MoveRightSide(int direction)
    {
        if (NextPicture(_compareRight, direction, _compareLeft) is not { } next)
        {
            return;
        }
        _compareRight = next;
        UpdateCompareTitle();
        Working = LoadSideAsync(1);
    }

    private void UpdateCompareTitle()
    {
        _title.Text = _items[_compareLeft].Name + "  ↔  " + _items[_compareRight].Name;
        _position.Text = string.Format(CultureInfo.CurrentCulture, "{0} / {1}", _compareLeft + 1, _items.Count)
            + " ↔ " + string.Format(CultureInfo.CurrentCulture, "{0} / {1}", _compareRight + 1, _items.Count);
    }

    private async Task LoadSideAsync(int index)
    {
        var side = _sides[index];
        side.Release();
        var version = side.Version;
        var entry = _items[index == 0 ? _compareLeft : _compareRight];
        side.Entry = entry;
        side.Caption.Text = Caption(entry, null);
        var picture = await DecodeAsync(entry, ScreenSide(), _cts.Token).ConfigureAwait(true);
        if (version != side.Version || !_comparing)
        {
            picture.Dispose();
            return;
        }
        side.Picture = picture;
        side.Caption.Text = Caption(entry, picture);
        ApplySide(side);
        if (_compareZoom is not null)
        {
            await LoadFullAsync(side).ConfigureAwait(true);
        }
    }

    /// <summary>The side's picture at its own size, for zooming in (decoded once per side and picture).</summary>
    private async Task LoadFullAsync(CompareSide side)
    {
        if (side.Full is not null || side.Entry is not { } entry)
        {
            return;
        }
        var version = side.Version;
        var full = await DecodeAsync(entry, MaxActualSide, _cts.Token).ConfigureAwait(true);
        if (version != side.Version || !_comparing || side.Full is not null)
        {
            full.Dispose();
            return;
        }
        side.Full = full;
        ApplySide(side);
    }

    private static string Caption(VfsEntry entry, Decoded? decoded)
    {
        var parts = new List<string> { entry.Name, PictureToolView.FileSize(entry.Size) };
        if (decoded is { Problem: { } problem })
        {
            parts.Add(problem);
        }
        else if (decoded is { Width: > 0 })
        {
            parts.Add(string.Format(CultureInfo.CurrentCulture, "{0} × {1}", decoded.Width, decoded.Height));
        }
        return string.Join("  ·  ", parts);
    }

    /// <summary>Both sides to <paramref name="zoom"/> (null: fitted).</summary>
    private void SetCompareZoom(double? zoom)
    {
        _compareZoom = zoom is { } z ? Math.Clamp(z, MinCompareZoom, MaxCompareZoom) : null;
        ApplyCompareBars();
        foreach (var side in _sides)
        {
            ApplySide(side);
        }
        if (_compareZoom is not null)
        {
            Working = Task.WhenAll(_sides.Select(LoadFullAsync));
        }
    }

    /// <summary>Zooms both sides by <paramref name="factor"/> (from the fitted size when fitted).</summary>
    public void ZoomCompare(double factor)
    {
        if (_comparing)
        {
            SetCompareZoom((_compareZoom ?? FitZoom()) * factor);
        }
    }

    /// <summary>The zoom at which the left picture fits its side.</summary>
    private double FitZoom()
    {
        var side = _sides[0];
        var decoded = side.Full ?? side.Picture;
        var area = side.Scroll.Bounds.Size;
        if (decoded is not { Width: > 0, Height: > 0 } || area.Width < 1 || area.Height < 1)
        {
            return 1;
        }
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        return Math.Min(1, Math.Min(area.Width * scale / decoded.Width, area.Height * scale / decoded.Height));
    }

    private void ApplyCompareBars()
    {
        var bars = _compareZoom is null ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        foreach (var side in _sides)
        {
            side.Scroll.HorizontalScrollBarVisibility = bars;
            side.Scroll.VerticalScrollBarVisibility = bars;
        }
    }

    private void ApplySide(CompareSide side)
    {
        var decoded = side.Full ?? side.Picture;
        if (decoded?.Bitmap is not { } bitmap)
        {
            side.Image.Source = null;
            return;
        }
        side.Image.Source = bitmap;
        if (_compareZoom is { } zoom)
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            side.Image.Stretch = Stretch.Fill;
            side.Image.StretchDirection = StretchDirection.Both;
            side.Image.Width = decoded.Width * zoom / scale;
            side.Image.Height = decoded.Height * zoom / scale;
        }
        else
        {
            side.Image.Stretch = Stretch.Uniform;
            side.Image.StretchDirection = StretchDirection.DownOnly;
            side.Image.Width = double.NaN;
            side.Image.Height = double.NaN;
        }
    }

    /// <summary>The wheel while comparing: Ctrl zooms both; fitted, it changes the right side; zoomed in, it scrolls.</summary>
    private void OnCompareWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!_comparing || e.Delta.Y == 0)
        {
            return;
        }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            ZoomCompare(e.Delta.Y > 0 ? 1.25 : 0.8);
            e.Handled = true;
        }
        else if (_compareZoom is null)
        {
            MoveRightSide(e.Delta.Y < 0 ? 1 : -1);
            e.Handled = true;
        }
    }
}
