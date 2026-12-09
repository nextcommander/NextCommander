using NextCommander.App.ViewModels;
using NextCommander.Core.Columns;

namespace NextCommander.App.Controls;

/// <summary>One column of the drawn detail list.</summary>
public sealed record DetailColumn(string Key, string Header, double Width, bool IsStar, double MinWidth, bool RightAligned, bool Monospaced,
    Func<FileItemViewModel, string> Text);

/// <summary>
/// The columns of the full view as the drawn list shows them, from the same settings the grid reads (Data formats, the
/// folder's own widths, the active column set): Name (filling the width unless the folder keeps a width), Extension,
/// the custom columns, then Size, Date and Attributes.
/// </summary>
public static class DetailColumns
{
    public const string CustomPrefix = "custom:";

    public const double NameMinWidth = 120;

    public const double CustomMinWidth = 30;

    private const string Mono = "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace";

    public static string MonoFamily => Mono;

    public static IReadOnlyList<DetailColumn> For(PanelViewModel vm)
    {
        var layout = vm.ColumnLayout;
        var kept = vm.FolderColumnWidths;
        var set = vm.ActiveColumnSet;
        double Width(string key, double fallback) => kept.TryGetValue(key, out var width) ? width : fallback;
        var standard = set?.KeepStandardColumns != false;
        var columns = new List<DetailColumn>
        {
            layout.Fit && !kept.ContainsKey("Name")
                ? new DetailColumn("Name", "Name", NameMinWidth, true, NameMinWidth, false, false, i => i.ShownName)
                : new DetailColumn("Name", "Name", Width("Name", layout.Name), false, NameMinWidth, false, false, i => i.ShownName),
        };
        if (layout.ExtensionColumn)
        {
            columns.Add(new DetailColumn("Extension", "Extension", Width("Extension", layout.Extension), false, 0, false, false, i => i.Extension));
        }
        if (set is not null)
        {
            for (var n = 0; n < set.Columns.Count; n++)
            {
                var spec = set.Columns[n];
                var index = n;
                var field = vm.ColumnValues?.Columns.Find(spec.Field);
                var numeric = field?.Kind is ColumnKind.Number or ColumnKind.Size;
                var key = CustomPrefix + spec.Field;
                var header = string.IsNullOrWhiteSpace(spec.Header) ? field?.DisplayName ?? spec.Field : spec.Header;
                columns.Add(new DetailColumn(key, header, Math.Max(CustomMinWidth, kept.TryGetValue(key, out var custom) ? custom : spec.Width), false,
                    CustomMinWidth, numeric, false, i => index < i.Custom.Length ? i.Custom[index] : string.Empty));
            }
        }
        if (standard)
        {
            columns.Add(new DetailColumn("Size", "Size", Width("Size", layout.Size), false, 0, true, false, i => i.SizeText));
            columns.Add(new DetailColumn("Date", "Date", Width("Date", layout.Date), false, 0, false, false, i => i.DateText));
            columns.Add(new DetailColumn("Attributes", "Attribute", Width("Attributes", layout.Attributes), false, 0, false, true, i => i.AttrText));
        }
        return columns;
    }

    /// <summary>The key of the column the list is sorted by (the built-in column's name, or the custom field's).</summary>
    public static string SortKeyOf(PanelViewModel vm) => vm.SortField is { } field ? CustomPrefix + field : vm.SortColumn.ToString();
}
