using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.App.Services.Pictures;
using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// The gallery's bursts and blur (user's request, 20 December 2026): every picture is measured once in the background
/// (<see cref="PictureQualityReader"/>: perceptual hash and sharpness), neighbors that look alike are drawn as a group
/// under the strip (<see cref="PictureBursts"/>), G keeps the best of the group and moves the others to the trash
/// (asked inline, one Ctrl+Z step), blurry pictures get a mark in the strip, B goes to the next one, Shift+B marks them
/// in the panel.
/// </summary>
public sealed partial class GalleryView
{
    /// <summary>Pictures measured at the same time.</summary>
    private const int MeasuredAtOnce = 2;

    private static readonly IBrush s_burstBrush = new SolidColorBrush(Color.FromRgb(0x60, 0xA5, 0xFA));
    private static readonly IBrush s_blurBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));

    private readonly Dictionary<string, PictureQuality> _quality = new(StringComparer.Ordinal);
    private readonly TextBlock _askText = new() { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _ask = new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x30, 0x30, 0x36)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(14, 10),
        Margin = new Thickness(0, 12, 0, 0),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Top,
        IsVisible = false,
        MaxWidth = 760,
    };

    private IReadOnlyList<PictureRun> _runs = [];
    private Task _analysis = Task.CompletedTask;
    private int _toMeasure;
    private int _measured;
    private (IReadOnlyList<VfsEntry> Group, VfsEntry Keep)? _keepAsk;

    /// <summary>The background measuring of the pictures (tests wait for it).</summary>
    public Task Analysis => _analysis;

    /// <summary>The groups of similar neighbors in <see cref="Items"/>.</summary>
    public IReadOnlyList<PictureRun> Bursts => _runs;

    /// <summary>The picture "Keep the best of this group" would keep while it asks (null: not asking).</summary>
    public VfsEntry? KeepChoice => _keepAsk?.Keep;

    /// <summary>The picture's sharpness (null: not measured yet, or not a picture).</summary>
    public SharpnessScore? SharpnessOf(VfsEntry entry) =>
        _quality.TryGetValue(CacheKey(entry), out var quality) && quality.Fingerprint.IsReadable ? quality.Sharpness : null;

    /// <summary>Whether the picture was measured as blurry.</summary>
    public bool IsBlurry(VfsEntry entry) => SharpnessOf(entry) is { IsBlurry: true };

    // ---------------------------------------------------------------- measuring

    /// <summary>Measures every picture in the background, the ones near the shown one first.</summary>
    private void StartAnalysis()
    {
        var start = _index;
        var pictures = Enumerable.Range(0, _items.Count)
            .OrderBy(i => Math.Abs(i - start))
            .Select(i => _items[i])
            .Where(e => KindOf(e) == GalleryKind.Picture)
            .ToList();
        _toMeasure = pictures.Count;
        _measured = 0;
        _analysis = AnalyzeAsync(pictures, _cts.Token);
    }

    private async Task AnalyzeAsync(List<VfsEntry> pictures, CancellationToken cancellationToken)
    {
        var registry = _request.Registry;
        try
        {
            var options = new ParallelOptions { MaxDegreeOfParallelism = MeasuredAtOnce, CancellationToken = cancellationToken, TaskScheduler = TaskScheduler.Default };
            await Parallel.ForEachAsync(pictures, options, async (entry, token) =>
            {
                var quality = await PictureQualityReader.ReadAsync(registry, entry, token).ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() => Measured(entry, quality));
            }).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Measured(VfsEntry entry, PictureQuality quality)
    {
        if (_closed)
        {
            return;
        }
        _quality[CacheKey(entry)] = quality;
        _measured++;
        if (_measured % SaveEvery == 0)
        {
            _ = Task.Run(PictureQualityReader.Save); // a long measuring is not lost when the program ends meanwhile
        }
        RefreshStripLater();
        if (Current is { } current && CacheKey(current) == CacheKey(entry))
        {
            UpdateInfo();
        }
    }

    /// <summary>Measurements written to the disk after this many (and when the gallery closes).</summary>
    private const int SaveEvery = 200;

    /// <summary>A picture changed (turned): measured again, its group and the strip with it.</summary>
    private async Task MeasureAgainAsync(VfsEntry entry)
    {
        _quality.Remove(CacheKey(entry));
        RefreshStripLater();
        try
        {
            var quality = await Task.Run(() => PictureQualityReader.ReadAsync(_request.Registry, entry, _cts.Token)).ConfigureAwait(true);
            if (!_closed)
            {
                _quality[CacheKey(entry)] = quality;
                RecomputeRuns();
                RefreshStripLater();
                UpdateInfo();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void RecomputeRuns() =>
        _runs = PictureBursts.Find([.. _items.Select(GroupHash)]);

    private PictureRun? RunOf(int index)
    {
        foreach (var run in _runs)
        {
            if (run.Contains(index))
            {
                return run;
            }
        }
        return null;
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    /// <summary>A translated pattern filled in (for lines put together from several texts).</summary>
    private static string T(string pattern, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Core.Localization.Localizer.T(pattern), args);
#pragma warning restore CA1863

    /// <summary>The info strip's line of the picture's sharpness and group (null: nothing known).</summary>
    private string? QualityLine(VfsEntry entry)
    {
        if (!_quality.TryGetValue(CacheKey(entry), out var quality) || !quality.Fingerprint.IsReadable)
        {
            return null;
        }
        var parts = new List<string>();
        if (quality.Sharpness.IsJudged)
        {
            var score = quality.Sharpness.Laplacian.ToString("N0", CultureInfo.CurrentCulture);
            parts.Add(quality.Sharpness.IsBlurry ? T("Sharpness {0} (blurry)", score) : T("Sharpness {0}", score));
        }
        if (RunOf(_items.IndexOf(entry)) is { } run)
        {
            parts.Add(T("{0} similar pictures in a row (G keeps the best)", run.Count));
        }
        return parts.Count == 0 ? null : string.Join("  ·  ", parts);
    }

    // ---------------------------------------------------------------- the strip

    /// <summary>A strip tile with the group line under it (continued between the tiles of a group).</summary>
    private Control StripCell(int at, Border tile)
    {
        var run = RunOf(at);
        var bar = new Border
        {
            Height = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = run is null ? Brushes.Transparent : s_burstBrush,
            Margin = run is { } r ? new Thickness(r.Start == at ? 4 : -3, 0, r.End == at ? 4 : -3, 0) : default,
        };
        var cell = new StackPanel { Spacing = 3 };
        cell.Children.AddRange([tile, bar]);
        return cell;
    }

    /// <summary>The blurry mark at a tile's top left (an empty panel for others).</summary>
    private Control BlurBadge(VfsEntry entry)
    {
        if (!IsBlurry(entry))
        {
            return new Panel { IsHitTestVisible = false };
        }
        var glyph = new TextBlock { Text = "≈", Foreground = Brushes.Black, FontSize = 11, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        glyph.Classes.Add("noloc");
        return new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(8),
            Background = s_blurBrush,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(3),
            Child = glyph,
            IsHitTestVisible = false,
        };
    }

    /// <summary>While "Keep the best" asks: the kept tile framed green, the others of its group red and faint.</summary>
    private void MarkKeepChoice(Border tile, int at)
    {
        if (_keepAsk is not { } ask || !ask.Group.Contains(_items[at]))
        {
            return;
        }
        var kept = ReferenceEquals(_items[at], ask.Keep);
        tile.BorderThickness = new Thickness(kept ? 3 : 2);
        tile.BorderBrush = kept ? Brushes.LimeGreen : Brushes.OrangeRed;
        tile.Opacity = kept ? 1 : 0.45;
    }

    // ---------------------------------------------------------------- the title row's actions

    private StackPanel ToolButtons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(ToolButton("Compare", "Compare side by side (C)", StartCompare));
        row.Children.Add(ToolButton("Group similar", "Put similar pictures next to each other, or back in their own order (S)", ToggleGroupAlike));
        row.Children.Add(ToolButton("Keep the best", "Keep the best picture of this group of similar pictures, the others to the trash (G)", AskKeepBest));
        row.Children.Add(ToolButton("Mark the blurry ones", "Mark the blurry pictures in the panel (Shift+B)", () => Working = MarkBlurryAsync()));
        return row;
    }

    private static Button ToolButton(string text, string tip, Action action)
    {
        var button = new Button
        {
            Content = text,
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            Foreground = Brushes.White,
            Padding = new Thickness(10, 4),
            Focusable = false, // the keys stay with the gallery
        };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    // ---------------------------------------------------------------- blurry pictures

    /// <summary>B: the next blurry picture after the shown one (round to the start).</summary>
    private void NextBlurry()
    {
        for (var step = 1; step < _items.Count; step++)
        {
            var at = (_index + step) % _items.Count;
            if (IsBlurry(_items[at]))
            {
                Move(at);
                return;
            }
        }
        Note(_measured < _toMeasure
            ? string.Format(CultureInfo.CurrentCulture, "Still measuring the sharpness: {0} of {1} pictures.", _measured, _toMeasure)
            : "There is no other blurry picture here.");
    }

    /// <summary>Shift+B: every blurry picture marked in the panel (once all are measured).</summary>
    private async Task MarkBlurryAsync()
    {
        if (_request.ToggleMark is not { } toggle || _request.IsMarked is not { } isMarked)
        {
            return;
        }
        if (!_analysis.IsCompleted)
        {
            Note("Measuring the sharpness of the pictures...");
            await _analysis.ConfigureAwait(true);
        }
        if (_closed)
        {
            return;
        }
        var blurry = _items.Where(IsBlurry).ToList();
        foreach (var entry in blurry.Where(e => !isMarked(e)))
        {
            toggle(entry);
        }
        UpdateChips();
        UpdateStrip();
        Note(blurry.Count == 0
            ? "There are no blurry pictures here."
            : string.Format(CultureInfo.CurrentCulture, "{0} blurry pictures are marked in the panel.", blurry.Count));
    }

    // ---------------------------------------------------------------- keeping the best of a group

    private void BuildAsk()
    {
        var trash = new Button { Content = "Move to the trash", Focusable = false };
        trash.Classes.Add("danger");
        trash.Click += (_, _) => Working = KeepBestAsync();
        var cancel = new Button { Content = "Cancel", Focusable = false };
        cancel.Click += (_, _) => CancelAskAndRedraw();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.AddRange([trash, cancel]);
        var hint = new TextBlock { Text = "Enter: move to the trash · Esc: cancel", Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        var bottom = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.AddRange([buttons, hint]);
        var content = new StackPanel();
        content.Children.AddRange([_askText, bottom]);
        _ask.Child = content;
    }

    /// <summary>G: shows the picture of the shown one's group that would stay and asks before the others go to the trash.</summary>
    private void AskKeepBest()
    {
        if (Current is null || _request.Trash is null)
        {
            return;
        }
        if (_comparing)
        {
            EndCompare();
        }
        if (RunOf(_index) is not { } run)
        {
            Note(_measured < _toMeasure
                ? string.Format(CultureInfo.CurrentCulture, "Still looking for similar pictures: {0} of {1} pictures.", _measured, _toMeasure)
                : "This picture is not in a group of similar pictures.");
            return;
        }
        var group = _items.GetRange(run.Start, run.Count);
        var keep = PictureBursts.Keep(group,
            e => _quality.TryGetValue(CacheKey(e), out var q) ? q.Fingerprint.Pixels : 0,
            e => _quality.TryGetValue(CacheKey(e), out var q) && q.Sharpness.IsJudged ? q.Sharpness.Laplacian : null);
        Show(_items.IndexOf(keep));
        _keepAsk = (group, keep);
        _askText.Text = string.Format(CultureInfo.CurrentCulture, "Keep “{0}” and move the other {1} pictures of this group to the trash?", keep.Name, group.Count - 1);
        _ask.IsVisible = true;
        UpdateStrip();
    }

    /// <summary>The question's keys: Enter / Y moves, Esc / N cancels, any other key cancels and goes on.</summary>
    private bool HandleAskKey(Avalonia.Input.Key key)
    {
        if (_keepAsk is null)
        {
            return false;
        }
        switch (key)
        {
            case Avalonia.Input.Key.Enter or Avalonia.Input.Key.Y:
                Working = KeepBestAsync();
                return true;
            case Avalonia.Input.Key.Escape or Avalonia.Input.Key.N:
                CancelAskAndRedraw();
                return true;
            default:
                CancelAskAndRedraw();
                return false;
        }
    }

    private void CancelAsk()
    {
        if (_keepAsk is null)
        {
            return;
        }
        _keepAsk = null;
        _ask.IsVisible = false;
    }

    private void CancelAskAndRedraw()
    {
        CancelAsk();
        UpdateStrip();
    }

    /// <summary>The group's other pictures to the trash one by one; their undo steps as one (Ctrl+Z brings them all back).</summary>
    private async Task KeepBestAsync()
    {
        if (_keepAsk is not { } ask || _request.Trash is not { } trash)
        {
            return;
        }
        CancelAsk();
        var others = ask.Group.Where(e => !ReferenceEquals(e, ask.Keep))
            .Select(e => (Entry: e, Index: _items.IndexOf(e)))
            .Where(e => e.Index >= 0)
            .ToList();
        var removed = new List<(VfsEntry Entry, int Index)>();
        var steps = new List<UndoStep>();
        var undoable = true;
        string? problem = null;
        foreach (var (entry, index) in others)
        {
            var result = await trash(entry).ConfigureAwait(true);
            if (!result.Moved)
            {
                problem = result.Problem ?? "The file was not moved to the trash.";
                break;
            }
            _changed = true;
            removed.Add((entry, index));
            if (result.Undo is { } step)
            {
                steps.Add(step);
            }
            else
            {
                undoable = false;
            }
            _items.Remove(entry);
            Forget(CacheKey(entry));
        }
        if (removed.Count > 0)
        {
            if (undoable && steps.Count > 0)
            {
                var step = steps.Count == 1 ? steps[0] : _request.CombineUndo?.Invoke(steps) ?? FileUndo.ForTrashedFiles(steps);
                _undo.Push((step, removed));
            }
            Note(problem ?? (undoable
                ? string.Format(CultureInfo.CurrentCulture, "{0} pictures are in the trash, “{1}” stays. Ctrl+Z brings them back.", removed.Count, ask.Keep.Name)
                : string.Format(CultureInfo.CurrentCulture, "{0} pictures are in the trash, “{1}” stays.", removed.Count, ask.Keep.Name)));
        }
        else if (problem is not null)
        {
            Note(problem);
        }
        Show(Math.Max(0, _items.IndexOf(ask.Keep)));
        var showing = Working;
        await showing.ConfigureAwait(true);
    }
}
