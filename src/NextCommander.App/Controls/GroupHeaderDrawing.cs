using Avalonia;
using Avalonia.Media;

namespace NextCommander.App.Controls;

/// <summary>What the brief and the full view share when they draw the header of a group (Show > Group by) like Explorer: a chevron, a larger title and a thin line to the right edge.</summary>
internal static class GroupHeaderDrawing
{
    /// <summary>The header's text is this much larger than the panel's font.</summary>
    public const double FontBoost = 2;

    public const double ChevronLeft = 8;

    /// <summary>The width a click on the chevron counts from the header's left edge.</summary>
    public const double ChevronZone = 24;

    public const double TextLeft = 26;

    private const double ChevronSize = 8;

    private static readonly Geometry s_open = Chevron(open: true);

    private static readonly Geometry s_folded = Chevron(open: false);

    private static Geometry Chevron(bool open)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        if (open)
        {
            context.BeginFigure(new Point(0, 1.5), false);
            context.LineTo(new Point(ChevronSize / 2, ChevronSize - 1.5));
            context.LineTo(new Point(ChevronSize, 1.5));
        }
        else
        {
            context.BeginFigure(new Point(1.5, 0), false);
            context.LineTo(new Point(ChevronSize - 1.5, ChevronSize / 2));
            context.LineTo(new Point(1.5, ChevronSize));
        }
        context.EndFigure(false);
        return geometry;
    }

    public static bool IsOnChevron(double x, double left) => x >= left && x < left + ChevronZone;

    /// <summary>The chevron, centered vertically in <paramref name="row"/>, <see cref="ChevronLeft"/> from <paramref name="left"/>.</summary>
    public static void DrawChevron(DrawingContext context, double left, Rect row, bool folded, IBrush brush)
    {
        var at = new Point(left + ChevronLeft + (folded ? 1 : 0), row.Y + ((row.Height - ChevronSize) / 2));
        using (context.PushTransform(Matrix.CreateTranslation(at.X, at.Y)))
        {
            context.DrawGeometry(null, new Pen(brush, 1.6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), folded ? s_folded : s_open);
        }
    }

    /// <summary>The thin line from the end of the title to <paramref name="right"/>.</summary>
    public static void DrawLine(DrawingContext context, double from, double right, double centerY, IBrush brush)
    {
        if (right - from > 4)
        {
            context.FillRectangle(brush, new Rect(from, Math.Round(centerY), right - from, 1));
        }
    }
}
