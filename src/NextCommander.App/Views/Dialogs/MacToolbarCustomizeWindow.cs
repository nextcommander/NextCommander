using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.Core.Config;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// Customize toolbar (user's request, 20 December 2026), as Finder's: the bar's items at the top and the items that can
/// be added below; items are dragged into the bar, within it and out of it, or chosen and moved with the buttons and
/// keys (← / → with ⌥, Delete, Enter adds). Default set, and Show: icon and text / icon only. Every change goes to the
/// toolbar at once (<c>apply</c>); Done (or Esc) closes.
/// </summary>
public sealed class MacToolbarCustomizeWindow : Window
{
    private const double DragDistance = 4;

    private readonly List<string> _items;
    private readonly Action<IReadOnlyList<string>, bool> _apply;
    private readonly WrapPanel _bar = new() { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
    private readonly WrapPanel _palette = new() { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6 };
    private readonly Border _barHost;
    private readonly Border _marker = new() { Width = 3, Height = 34, CornerRadius = new CornerRadius(1.5), IsHitTestVisible = false };
    private readonly ComboBox _show = new() { MinWidth = 160, ItemsSource = new[] { "Icon and text", "Icon only" } };
    private readonly Button _left = new() { Content = "Move left" };
    private readonly Button _right = new() { Content = "Move right" };
    private readonly Button _remove = new() { Content = "Remove" };
    private readonly Button _add = new() { Content = "Add" };

    /// <summary>The chosen item: in the bar (its index) or in the list below (its id).</summary>
    private int _selectedInBar = -1;
    private string? _selectedToAdd;

    private (Border Chip, string Id, int From, Point Start)? _press;
    private bool _dragging;

    public MacToolbarCustomizeWindow(IReadOnlyList<string> items, bool iconAndText, Action<IReadOnlyList<string>, bool> apply)
    {
        _items = [.. items];
        _apply = apply;
        Title = "Customize toolbar";
        Width = 760;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        _marker[!Border.BackgroundProperty] = _marker.GetResourceObservable("SystemControlHighlightAccentBrush").ToBinding();
        _show.SelectedIndex = iconAndText ? 0 : 1;
        _show.SelectionChanged += (_, _) => Changed();

        _barHost = new Border
        {
            Padding = new Thickness(10),
            MinHeight = 58,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Child = _bar,
        };
        _barHost[!Border.BorderBrushProperty] = _barHost.GetResourceObservable("NcMwStrokeBrush").ToBinding();
        _barHost[!Border.BackgroundProperty] = _barHost.GetResourceObservable("FmToolBarBrush").ToBinding();

        _left.Click += (_, _) => MoveSelected(-1);
        _right.Click += (_, _) => MoveSelected(1);
        _remove.Click += (_, _) => RemoveSelected();
        _add.Click += (_, _) => AddSelected();
        var defaults = new Button { Content = "Default set" };
        defaults.Click += (_, _) =>
        {
            _items.Clear();
            _items.AddRange(MacToolbarLayout.Default);
            _selectedInBar = -1;
            Changed();
        };
        var done = new Button { Content = "Done", IsDefault = true, IsCancel = true, MinWidth = 90 };
        done.Click += (_, _) => Close();

        var barButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _left, _right, _remove } };
        var footer = new DockPanel { LastChildFill = false };
        var show = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { new TextBlock { Text = "Show:", VerticalAlignment = VerticalAlignment.Center }, _show },
        };
        DockPanel.SetDock(show, Dock.Left);
        DockPanel.SetDock(done, Dock.Right);
        DockPanel.SetDock(defaults, Dock.Right);
        defaults.Margin = new Thickness(0, 0, 8, 0);
        footer.Children.AddRange([show, done, defaults]);

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = "Drag items into the toolbar, within it to change their order, or out of it to remove them.",
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock { Text = "In the toolbar", FontWeight = FontWeight.SemiBold },
                _barHost,
                barButtons,
                new TextBlock { Text = "Items you can add", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) },
                new Border { Padding = new Thickness(10, 0), Child = _palette },
                new StackPanel { Orientation = Orientation.Horizontal, Children = { _add } },
                Line(),
                footer,
            },
        };
        KeyDown += OnKeyDown;
        Fill();
    }

    private static Border Line()
    {
        var line = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 0) };
        line[!Border.BackgroundProperty] = line.GetResourceObservable("NcMwStrokeBrush").ToBinding();
        return line;
    }

    /// <summary>The items in the bar now (tests).</summary>
    internal IReadOnlyList<string> Items => _items;

    /// <summary>The chips of the bar and of the list below (tests: where to press).</summary>
    internal IReadOnlyList<Border> BarChips => [.. _bar.Children.OfType<Border>().Where(b => b != _marker)];

    internal IReadOnlyList<Border> PaletteChips => [.. _palette.Children.OfType<Border>()];

    private void Changed()
    {
        Fill();
        _apply(_items, _show.SelectedIndex == 0);
    }

    private void Fill()
    {
        _bar.Children.Clear();
        for (var i = 0; i < _items.Count; i++)
        {
            _bar.Children.Add(Chip(_items[i], i));
        }
        _palette.Children.Clear();
        foreach (var id in MacToolbarLayout.Available(_items))
        {
            _palette.Children.Add(Chip(id, -1));
        }
        if (_selectedInBar >= _items.Count)
        {
            _selectedInBar = _items.Count - 1;
        }
        if (_selectedToAdd is not null && !MacToolbarLayout.Available(_items).Contains(_selectedToAdd))
        {
            _selectedToAdd = null;
        }
        ShowSelection();
    }

    private Border Chip(string id, int index)
    {
        var chip = new Border
        {
            Padding = new Thickness(10, 6),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Cursor = new Cursor(StandardCursorType.Hand),
            Tag = (id, index),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    MacToolbar.ItemGlyph(id, 16),
                    new TextBlock { Text = MacToolbar.ItemLabel(id), VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        chip[!Border.BorderBrushProperty] = chip.GetResourceObservable("NcMwStrokeBrush").ToBinding();
        Avalonia.Automation.AutomationProperties.SetName(chip, MacToolbar.ItemLabel(id));
        chip.PointerPressed += OnChipPressed;
        chip.PointerMoved += OnChipMoved;
        chip.PointerReleased += OnChipReleased;
        chip.PointerCaptureLost += (_, _) => EndDrag();
        return chip;
    }

    private void ShowSelection()
    {
        foreach (var chip in BarChips.Concat(PaletteChips))
        {
            var (id, index) = ((string, int))chip.Tag!;
            var selected = index >= 0 ? index == _selectedInBar : _selectedInBar < 0 && id == _selectedToAdd;
            if (selected)
            {
                chip[!Border.BackgroundProperty] = chip.GetResourceObservable("NcMwAccentSoftBrush").ToBinding();
            }
            else
            {
                chip.Background = Brushes.Transparent;
            }
        }
        _left.IsEnabled = _selectedInBar > 0;
        _right.IsEnabled = _selectedInBar >= 0 && _selectedInBar < _items.Count - 1;
        _remove.IsEnabled = _selectedInBar >= 0;
        _add.IsEnabled = _selectedToAdd is not null;
    }

    private void OnChipPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: (string id, int index) } chip || !e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed)
        {
            return;
        }
        e.Handled = true;
        if (index >= 0)
        {
            _selectedInBar = index;
            _selectedToAdd = null;
        }
        else
        {
            _selectedInBar = -1;
            _selectedToAdd = id;
            if (e.ClickCount == 2)
            {
                AddSelected();
                return;
            }
        }
        ShowSelection();
        _press = (chip, id, index, e.GetPosition(this));
        _dragging = false;
        e.Pointer.Capture(chip);
    }

    private void OnChipMoved(object? sender, PointerEventArgs e)
    {
        if (_press is not { } press)
        {
            return;
        }
        var point = e.GetPosition(this);
        if (!_dragging && Math.Abs(point.X - press.Start.X) + Math.Abs(point.Y - press.Start.Y) < DragDistance)
        {
            return;
        }
        _dragging = true;
        press.Chip.Opacity = 0.5;
        _bar.Children.Remove(_marker);
        if (OverBar(point))
        {
            var at = InsertIndex(point);
            var chips = BarChips;
            _bar.Children.Insert(at < chips.Count ? _bar.Children.IndexOf(chips[at]) : _bar.Children.Count, _marker);
        }
    }

    private void OnChipReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_press is not { } press)
        {
            return;
        }
        var point = e.GetPosition(this);
        var dragged = _dragging;
        EndDrag();
        e.Pointer.Capture(null);
        if (dragged)
        {
            Drop(press.Id, press.From, point);
        }
    }

    private void EndDrag()
    {
        if (_press is { } press)
        {
            press.Chip.Opacity = 1;
        }
        _press = null;
        _dragging = false;
        _bar.Children.Remove(_marker);
    }

    /// <summary>A dragged item let go at <paramref name="point"/> (window coordinates): into the bar at that place, or out of it.</summary>
    internal void Drop(string id, int from, Point point)
    {
        if (OverBar(point))
        {
            var to = InsertIndex(point);
            if (from >= 0)
            {
                _items.RemoveAt(from);
                if (to > from)
                {
                    to--;
                }
            }
            _items.Insert(to, id);
            _selectedInBar = to;
            _selectedToAdd = null;
        }
        else if (from >= 0)
        {
            _items.RemoveAt(from);
            _selectedInBar = -1;
        }
        else
        {
            return;
        }
        Changed();
    }

    private bool OverBar(Point point) =>
        _barHost.TranslatePoint(default, this) is { } origin && new Rect(origin, _barHost.Bounds.Size).Contains(point);

    /// <summary>The place in the bar before the first chip the point is before (rows from the top, then left to right).</summary>
    private int InsertIndex(Point point)
    {
        var chips = BarChips;
        for (var i = 0; i < chips.Count; i++)
        {
            if (chips[i].TranslatePoint(default, this) is not { } origin)
            {
                continue;
            }
            var bounds = new Rect(origin, chips[i].Bounds.Size);
            if (point.Y < bounds.Top || (point.Y < bounds.Bottom && point.X < bounds.Center.X))
            {
                return i;
            }
        }
        return chips.Count;
    }

    private void MoveSelected(int step)
    {
        var to = _selectedInBar + step;
        if (_selectedInBar < 0 || to < 0 || to >= _items.Count)
        {
            return;
        }
        (_items[_selectedInBar], _items[to]) = (_items[to], _items[_selectedInBar]);
        _selectedInBar = to;
        Changed();
    }

    private void RemoveSelected()
    {
        if (_selectedInBar < 0)
        {
            return;
        }
        _items.RemoveAt(_selectedInBar);
        _selectedInBar = Math.Min(_selectedInBar, _items.Count - 1);
        Changed();
    }

    private void AddSelected()
    {
        if (_selectedToAdd is not { } id)
        {
            return;
        }
        _items.Add(id);
        _selectedToAdd = null;
        _selectedInBar = _items.Count - 1;
        Changed();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is ComboBox || (e.Source as Visual)?.FindAncestorOfType<ComboBox>() is not null)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Left when e.KeyModifiers.HasFlag(KeyModifiers.Alt):
                MoveSelected(-1);
                e.Handled = true;
                break;
            case Key.Right when e.KeyModifiers.HasFlag(KeyModifiers.Alt):
                MoveSelected(1);
                e.Handled = true;
                break;
            case Key.Left or Key.Right when _selectedInBar >= 0:
                _selectedInBar = Math.Clamp(_selectedInBar + (e.Key == Key.Left ? -1 : 1), 0, _items.Count - 1);
                ShowSelection();
                e.Handled = true;
                break;
            case Key.Delete or Key.Back when _selectedInBar >= 0:
                RemoveSelected();
                e.Handled = true;
                break;
            case Key.Enter when _selectedToAdd is not null:
                AddSelected();
                e.Handled = true;
                break;
        }
    }
}
