using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace NextCommander.App.Views;

/// <summary>
/// Column widths the user drags in the full view are kept for the folder (<see cref="ViewModels.PanelViewModel.RecordColumnWidth"/>):
/// the widths are read when a header is pressed and again when the pointer is released, so widths the program sets
/// (the options, a folder's view, the name column filling the width) are never taken for the user's.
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

    /// <summary>The fixed widths of the visible columns by their key (a column filling the width is left out).</summary>
    internal Dictionary<string, double> ColumnWidths()
    {
        var widths = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var column in Grid.Columns)
        {
            if (column.Tag is string key && column.IsVisible && column.Width.IsAbsolute)
            {
                widths[key] = column.Width.Value;
            }
        }
        return widths;
    }

    /// <summary>Keeps the widths that changed since a header was pressed (a drag of a column's edge).</summary>
    internal void RecordDraggedWidths()
    {
        if (_widthsAtPress is not { } before || _vm is null)
        {
            return;
        }
        _widthsAtPress = null;
        foreach (var (key, width) in ColumnWidths())
        {
            if (!before.TryGetValue(key, out var old) || Math.Abs(old - width) > 0.5)
            {
                _vm.RecordColumnWidth(key, Math.Round(width));
            }
        }
    }

    /// <summary>Tests: a header pressed (before a drag).</summary>
    internal void BeginColumnDrag() => _widthsAtPress = ColumnWidths();
}
