using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Controls;

/// <summary>
/// The icon part of a row of the full view in one control: the type icon or the system icon, the link mark and the
/// hidden "!" (Icons > Show '!' on hidden/system). It replaces a Panel with a Path, an Image, a PathIcon (a template of
/// its own) and a TextBlock, about a sixth of the controls of a row the grid makes when it shows a folder.
/// </summary>
public sealed partial class FileIconControl : Control
{
    public static readonly StyledProperty<FileItemViewModel?> ItemProperty =
        AvaloniaProperty.Register<FileIconControl, FileItemViewModel?>(nameof(Item));

    private const double LinkSize = 8;

    private static readonly Typeface s_markFace = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    private FormattedText? _mark;

    private IBrush? _markBrush;

    static FileIconControl()
    {
        AffectsRender<FileIconControl>(ItemProperty);
    }

    public FileIconControl()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ResourcesChanged += (_, _) => InvalidateVisual();
    }

    public FileItemViewModel? Item
    {
        get => GetValue(ItemProperty);
        set => SetValue(ItemProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemProperty)
        {
            if (change.OldValue is FileItemViewModel old)
            {
                old.PropertyChanged -= OnItemPropertyChanged;
            }
            if (change.NewValue is FileItemViewModel item && this.IsAttachedToVisualTree())
            {
                item.PropertyChanged += OnItemPropertyChanged;
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Item is { } item)
        {
            item.PropertyChanged += OnItemPropertyChanged;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Item is { } item)
        {
            item.PropertyChanged -= OnItemPropertyChanged;
        }
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FileItemViewModel.SystemIcon) or nameof(FileItemViewModel.HasSystemIcon) or nameof(FileItemViewModel.Icon)
            or nameof(FileItemViewModel.IconBrush) or nameof(FileItemViewModel.IconStroke) or nameof(FileItemViewModel.Kind) or nameof(FileItemViewModel.Badge) or nameof(FileItemViewModel.DownloadProgress) or null or "")
        {
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        // hit testing on the whole box (Operation > select by clicking the icon), as the panel's transparent background did
        var box = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Transparent, box);
        if (Item is { } item)
        {
            Draw(context, item, box, this, ActualThemeVariant, ref _mark, ref _markBrush);
        }
    }

    /// <summary>
    /// The icon of an item in a box: the type or system icon, the link mark and the hidden "!". The full view's cells and
    /// the drawn detail list both use it; <paramref name="mark"/> keeps the "!" text between calls.
    /// </summary>
    internal static void Draw(DrawingContext context, FileItemViewModel item, Rect box, Control host, Avalonia.Styling.ThemeVariant theme,
        ref FormattedText? mark, ref IBrush? markBrush)
    {
        if (item.SystemIcon is { } image)
        {
            DrawUniform(context, image, box);
        }
        else if (item.Icon is { } geometry)
        {
            DrawUniform(context, geometry, item.IconBrush, item.IconStroke is { } stroke ? new Pen(stroke, 1) : null, box);
        }
        if (item.IsLink && host.TryFindResource("FmLinkIcon", out var link) && link is Geometry linkGeometry)
        {
            var accent = Resource(host, "FmActiveAccentBrush", theme) ?? Brushes.SteelBlue;
            DrawUniform(context, linkGeometry, accent, null, new Rect(box.X, box.Bottom - LinkSize, LinkSize, LinkSize));
        }
        DrawCloudBadge(context, item, box, host, theme);
        DrawPluginBadge(context, item, box, host, theme);
        if (item.ShowHiddenMark)
        {
            var brush = Resource(host, "FmMarkedBrush", theme) ?? Brushes.Red;
            if (mark is null || !ReferenceEquals(markBrush, brush))
            {
                markBrush = brush;
                mark = new FormattedText("!", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, s_markFace, 11, brush);
            }
            // bottom right, a little outside the box (as the TextBlock with a margin of -3 was; its width rounded up to
            // a whole pixel by the layout)
            context.DrawText(mark, new Point(box.Right - Math.Ceiling(mark.WidthIncludingTrailingWhitespace) + 3, box.Bottom - mark.Height + 3));
        }
    }

    /// <summary>
    /// A cloud at the top right of the icon of an item only in the cloud (user's request, 19 December 2026: iCloud
    /// Drive's status), with a halo of the list's background so it shows over the icon and on the cursor's row alike
    /// (the fill drawn after it covers the lines where the cloud's circles overlap).
    /// </summary>
    internal static void DrawCloudBadge(DrawingContext context, FileItemViewModel item, Rect box, Control host, Avalonia.Styling.ThemeVariant theme)
    {
        if (!item.IsCloudOnly)
        {
            return;
        }
        var accent = Resource(host, "FmActiveAccentBrush", theme) ?? Brushes.SteelBlue;
        var halo = Resource(host, "FmListBackgroundBrush", theme) ?? Brushes.White;
        var size = Math.Max(LinkSize, Math.Round(box.Width * 0.55));
        var badge = new Rect(box.Right - size + 2, box.Y - 1, size, size);
        if (item.DownloadProgress is { } progress)
        {
            DrawDownloadRing(context, badge, progress, accent, halo);
            return;
        }
        if (!host.TryFindResource("MiCloud", out var cloud) || cloud is not Geometry geometry)
        {
            return;
        }
        DrawUniform(context, geometry, halo, new Pen(halo, 3), badge);
        DrawUniform(context, geometry, accent, null, badge);
    }

    /// <summary>
    /// Finder's download ring (user's request, 20 December 2026): a faint full circle and the part downloaded in the accent
    /// color from the top, clockwise; a negative <paramref name="progress"/> (share not known) a quarter turned by its step.
    /// </summary>
    internal static void DrawDownloadRing(DrawingContext context, Rect badge, double progress, IBrush accent, IBrush halo)
    {
        var center = badge.Center;
        var radius = (Math.Min(badge.Width, badge.Height) / 2) - 1.5;
        var thickness = Math.Max(1.5, radius * 0.32);
        context.DrawEllipse(halo, null, center, radius + 1.5, radius + 1.5);
        var track = new Pen(new SolidColorBrush(Colors.Gray, 0.35), thickness);
        context.DrawEllipse(null, track, center, radius, radius);
        double start, sweep;
        if (progress < 0)
        {
            start = (-progress - 1) * 45;
            sweep = 90;
        }
        else
        {
            start = 0;
            sweep = Math.Clamp(progress, 0.02, 0.999) * 360;
        }
        context.DrawGeometry(null, new Pen(accent, thickness, lineCap: PenLineCap.Round), Arc(center, radius, start, sweep));
    }

    /// <summary>An arc from <paramref name="startDegrees"/> (0 = the top) clockwise over <paramref name="sweepDegrees"/>.</summary>
    private static StreamGeometry Arc(Point center, double radius, double startDegrees, double sweepDegrees)
    {
        static Point At(Point c, double r, double degrees)
        {
            var radians = (degrees - 90) * Math.PI / 180;
            return new Point(c.X + (r * Math.Cos(radians)), c.Y + (r * Math.Sin(radians)));
        }
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(center, radius, startDegrees), false);
            g.ArcTo(At(center, radius, startDegrees + sweepDegrees), new Size(radius, radius), 0, sweepDegrees > 180, SweepDirection.Clockwise);
            g.EndFigure(false);
        }
        return geometry;
    }

    /// <summary>A geometry scaled to fit, as a Path with Stretch="Uniform" draws it: its bounds moved to the corner.</summary>
    private static void DrawUniform(DrawingContext context, Geometry geometry, IBrush? fill, IPen? pen, Rect box)
    {
        var bounds = geometry.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }
        var scale = Math.Min(box.Width / bounds.Width, box.Height / bounds.Height);
        var matrix = Matrix.CreateTranslation(-bounds.X, -bounds.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(box.X, box.Y);
        var transformed = geometry.Clone();
        transformed.Transform = new MatrixTransform(matrix);
        context.DrawGeometry(fill, pen, transformed);
    }

    /// <summary>A picture scaled to fit and centered, as an Image draws it.</summary>
    private static void DrawUniform(DrawingContext context, IImage image, Rect box)
    {
        var size = image.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }
        var scale = Math.Min(box.Width / size.Width, box.Height / size.Height);
        var drawn = new Size(size.Width * scale, size.Height * scale);
        context.DrawImage(image, new Rect(size), new Rect(box.X + ((box.Width - drawn.Width) / 2), box.Y + ((box.Height - drawn.Height) / 2), drawn.Width, drawn.Height));
    }

    private static IBrush? Resource(Control host, string key, Avalonia.Styling.ThemeVariant theme) => host.TryFindResource(key, theme, out var value) ? value as IBrush : null;
}
