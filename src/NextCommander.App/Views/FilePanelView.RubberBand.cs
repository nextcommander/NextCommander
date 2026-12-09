using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Views;

/// <summary>Rubber band selection: drag on empty space in the full view marks the rows it touches.</summary>
public partial class FilePanelView
{
    private Point? _bandOrigin;
    private Dictionary<FileItemViewModel, bool>? _bandSnapshot;
    private HashSet<FileItemViewModel> _bandTouched = [];

    private void BeginRubberBand(PointerPressedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }
        var list = ActiveList;
        list.Focus();
        _bandOrigin = e.GetPosition(ContentHost);
        _bandSnapshot = _vm.Items.ToDictionary(i => i, i => i.IsMarked);
        _bandTouched = [];
        e.Pointer.Capture(list);
        e.Handled = true;
    }

    /// <summary>Returns true while a rubber band is active.</summary>
    private bool UpdateRubberBand(PointerEventArgs e)
    {
        if (_bandOrigin is not { } origin || _vm is null || _bandSnapshot is null)
        {
            return false;
        }
        var current = e.GetPosition(ContentHost);
        var rect = new Rect(origin, current).Normalize();
        Canvas.SetLeft(Band, rect.X);
        Canvas.SetTop(Band, rect.Y);
        Band.Width = rect.Width;
        Band.Height = rect.Height;
        Band.IsVisible = rect.Width > 2 || rect.Height > 2;

        var top = ContentHost.TranslatePoint(new Point(0, rect.Top), Detail)?.Y ?? double.NaN;
        var bottom = ContentHost.TranslatePoint(new Point(0, rect.Bottom), Detail)?.Y ?? double.NaN;
        if (!double.IsNaN(top) && !double.IsNaN(bottom))
        {
            var touched = new HashSet<FileItemViewModel>(Detail.RowsBetween(top, bottom));
            foreach (var gone in _bandTouched.Where(i => !touched.Contains(i)))
            {
                _vm.SetMark(gone, _bandSnapshot.TryGetValue(gone, out var was) && was);
            }
            foreach (var item in touched)
            {
                _vm.SetMark(item, true);
            }
            _bandTouched = touched;
        }
        _vm.NotifyMarksChanged();
        e.Handled = true;
        return true;
    }

    private void EndRubberBand(PointerReleasedEventArgs e)
    {
        if (_bandOrigin is null)
        {
            return;
        }
        _bandOrigin = null;
        _bandSnapshot = null;
        _bandTouched = [];
        Band.IsVisible = false;
        e.Pointer.Capture(null);
    }
}
