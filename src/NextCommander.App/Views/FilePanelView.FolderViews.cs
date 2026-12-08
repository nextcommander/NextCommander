using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace NextCommander.App.Views;

/// <summary>
/// Column widths the user drags in the full view are kept for the folder (<see cref="ViewModels.PanelViewModel.RecordColumnWidth"/>):
/// the widths are read when a header is pressed and again when the pointer is released, so widths the program sets
/// (the options, a folder's view) are never taken for the user's. The name column filling the width keeps its star
/// width while its edge is dragged (only its drawn width changes): it is kept as a fixed width for the folder when
/// it alone changed (user's report, 8 December 2026: dragging the name column's edge was not kept).
/// </summary>
public partial class FilePanelView
{
    private Dictionary<string, double>? _widthsAtPress;

    private void InitializeColumnMemory()
    {
        Grid.AddHandler(PointerPressedEvent, (_, e) =>
        {
            _widthsAtPress = e.Source is Avalonia.Visual visual && visual.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true) is not null
                ? ColumnWidths()
                : null;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Grid.AddHandler(PointerReleasedEvent, (_, _) => RecordDraggedWidths(), RoutingStrategies.Bubble, handledEventsToo: true);
        Grid.AddHandler(PointerCaptureLostEvent, (_, _) => RecordDraggedWidths(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>
    /// The widths of the visible columns by their key: the set width of a fixed column, the drawn width of one filling
    /// the width (its key with a "*" in front).
    /// </summary>
    internal Dictionary<string, double> ColumnWidths()
    {
        var widths = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var column in Grid.Columns)
        {
            if (column.Tag is string key && column.IsVisible)
            {
                if (column.Width.IsAbsolute)
                {
                    widths[key] = column.Width.Value;
                }
                else if (column.Width.IsStar)
                {
                    widths["*" + key] = column.ActualWidth;
                }
            }
        }
        return widths;
    }

    /// <summary>
    /// Keeps the widths that changed since a header was pressed (a drag of a column's edge): fixed columns whose width
    /// changed, or else the column filling the width when its own edge was dragged.
    /// </summary>
    internal void RecordDraggedWidths()
    {
        if (_widthsAtPress is not { } before || _vm is null)
        {
            return;
        }
        _widthsAtPress = null;
        var now = ColumnWidths();
        bool Changed(string key, double width) => !before.TryGetValue(key, out var old) || Math.Abs(old - width) > 0.5;
        var fixedChanged = now.Where(w => !w.Key.StartsWith('*') && Changed(w.Key, w.Value)).ToList();
        // a fixed column dragged: the filling one only took up the rest, so it keeps filling
        var changed = fixedChanged.Count > 0 ? fixedChanged : [.. now.Where(w => w.Key.StartsWith('*') && Changed(w.Key, w.Value))];
        foreach (var (key, width) in changed)
        {
            _vm.RecordColumnWidth(key.TrimStart('*'), Math.Round(width));
        }
    }

    /// <summary>Tests: a header pressed (before a drag).</summary>
    internal void BeginColumnDrag() => _widthsAtPress = ColumnWidths();
}
