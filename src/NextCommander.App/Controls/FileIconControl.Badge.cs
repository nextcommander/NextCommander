using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NextCommander.App.ViewModels;
using NextCommander.Core.Plugins;

namespace NextCommander.App.Controls;

public sealed partial class FileIconControl
{
    private static readonly IBrush s_modified = new SolidColorBrush(Color.FromRgb(0xE8, 0x8A, 0x1A)).ToImmutable();
    private static readonly IBrush s_added = new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43)).ToImmutable();
    private static readonly IBrush s_untracked = new SolidColorBrush(Color.FromRgb(0x8B, 0x94, 0x9E)).ToImmutable();
    private static readonly IBrush s_conflict = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D)).ToImmutable();

    /// <summary>The fill of a badge kind (Ignored: none, a ring).</summary>
    internal static IBrush BadgeBrush(FileBadgeKind kind) => kind switch
    {
        FileBadgeKind.Added => s_added,
        FileBadgeKind.Untracked or FileBadgeKind.Ignored => s_untracked,
        FileBadgeKind.Conflict => s_conflict,
        _ => s_modified,
    };

    /// <summary>The circle a badge takes in an icon's box (bottom left; right of the link mark on a link).</summary>
    internal static Rect BadgeRect(FileItemViewModel item, Rect box, FileBadgeKind kind)
    {
        var size = Math.Max(5, Math.Round(box.Width * (kind == FileBadgeKind.ChangesInside ? 0.3 : 0.42)));
        var x = box.X - 1 + (item.IsLink ? LinkSize - 2 : 0);
        return new Rect(x, box.Bottom - size + 1, size, size);
    }

    /// <summary>
    /// A plugin's badge (Git's state, user's request 20 December 2026) at the icon's bottom left: a dot in the kind's color
    /// with a halo of the list's background, a faint ring for an ignored entry, a smaller dot for a folder with changes inside.
    /// </summary>
    internal static void DrawPluginBadge(DrawingContext context, FileItemViewModel item, Rect box, Control host, Avalonia.Styling.ThemeVariant theme)
    {
        if (item.Badge is not { } badge)
        {
            return;
        }
        var halo = Resource(host, "FmListBackgroundBrush", theme) ?? Brushes.White;
        var rect = BadgeRect(item, box, badge.Kind);
        var center = rect.Center;
        var radius = rect.Width / 2;
        var brush = BadgeBrush(badge.Kind);
        context.DrawEllipse(halo, null, center, radius + 1.5, radius + 1.5);
        if (badge.Kind == FileBadgeKind.Ignored)
        {
            using (context.PushOpacity(0.8))
            {
                context.DrawEllipse(null, new Pen(brush, 1.2), center, radius - 0.6, radius - 0.6);
            }
            return;
        }
        context.DrawEllipse(brush, null, center, radius, radius);
    }
}
