using NextCommander.App.ViewModels;
using NextCommander.Core.Columns;
using NextCommander.Core.Config;

namespace NextCommander.App.Controls;

/// <summary>One column of the drawn detail list.</summary>
public sealed record DetailColumn(string Key, string Header, double Width, bool IsStar, double MinWidth, bool RightAligned, bool Monospaced,
    Func<FileItemViewModel, string> Text);

/// <summary>
/// The columns of the full view as the drawn list shows them, from the same settings the grid reads (Data formats, the
/// folder's own widths, the active column set): Name (filling the width unless the folder keeps a width), Extension,
/// the column set's columns and the folder's extra ones, then Size, Date and Attributes.
/// </summary>
public static class DetailColumns
{
    public const string CustomPrefix = "custom:";

    public const double NameMinWidth = 120;

    public const double CustomMinWidth = 30;

    /// <summary>The width of a column the folder shows by choice (not from a column set) until it is dragged.</summary>
    public const double DefaultCustomWidth = 120;

    private const string Mono = "Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace";

    public static string MonoFamily => Mono;

    /// <summary>The macOS look's Kind column (not sortable: no sort field of its own).</summary>
    public const string KindKey = "MacKind";

    private const double MacDateWidth = 150;

    private const double MacKindWidth = 130;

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
        if (layout.ExtensionColumn && !Services.MacLook.On) // Finder: the extension stays in the name
        {
            columns.Add(new DetailColumn("Extension", "Extension", Width("Extension", layout.Extension), false, 0, false, false, i => i.Extension));
        }
        var fields = vm.ShownFields;
        for (var n = 0; n < fields.Count; n++)
        {
            var index = n;
            var spec = set?.Columns.FirstOrDefault(c => string.Equals(c.Field, fields[n], StringComparison.OrdinalIgnoreCase));
            var field = vm.ColumnValues?.Columns.Find(fields[n]);
            var numeric = field?.Kind is ColumnKind.Number or ColumnKind.Size;
            var key = CustomPrefix + fields[n];
            var header = string.IsNullOrWhiteSpace(spec?.Header) ? field?.DisplayName ?? fields[n] : spec.Header;
            columns.Add(new DetailColumn(key, header, Math.Max(CustomMinWidth, kept.TryGetValue(key, out var custom) ? custom : spec?.Width ?? DefaultCustomWidth), false,
                CustomMinWidth, numeric, false, i => index < i.Custom.Length ? i.Custom[index] : string.Empty));
        }
        if (standard && Services.MacLook.On)
        {
            // Finder's list: Date Modified, Size, Kind
            columns.Add(new DetailColumn("Date", "Date Modified", Width("Date", Math.Max(layout.Date, MacDateWidth)), false, 0, false, false, i => i.DateText));
            columns.Add(new DetailColumn("Size", "Size", Width("Size", layout.Size), false, 0, true, false, i => i.SizeText));
            columns.Add(new DetailColumn(KindKey, "Kind", Width(KindKey, MacKindWidth), false, 0, false, false, i => i.KindText));
        }
        else if (standard)
        {
            columns.Add(new DetailColumn("Size", "Size", Width("Size", layout.Size), false, 0, true, false, i => i.SizeText));
            columns.Add(new DetailColumn("Date", "Date", Width("Date", layout.Date), false, 0, false, false, i => i.DateText));
            columns.Add(new DetailColumn("Attributes", "Attribute", Width("Attributes", layout.Attributes), false, 0, false, true, i => i.AttrText));
        }
        return columns;
    }

    /// <summary>The key of the column the list is sorted by (the built-in column's name, or the custom field's).</summary>
    public static string SortKeyOf(PanelViewModel vm) => vm.SortField is { } field ? CustomPrefix + field
        : vm.SortColumn == SortColumn.Extension && Services.MacLook.On ? KindKey
        : vm.SortColumn.ToString();
}
