using System.Numerics;

namespace NextCommander.Core.Imaging;

/// <summary>How alike two pictures must look to be grouped (the most bits of their hashes that may differ).</summary>
public enum PictureLikeness
{
    /// <summary>The same picture resized or saved again.</summary>
    VerySimilar = 4,
    /// <summary>Also small edits and most shots of a burst.</summary>
    Similar = 8,
    /// <summary>Pictures of the same scene.</summary>
    Loosely = 12,
}

/// <summary>
/// A perceptual hash of a picture: 64 bits that stay (nearly) the same when the picture is resized, saved again with
/// another quality or slightly edited, so the number of differing bits (<see cref="Distance"/>) tells how alike two
/// pictures look.
/// </summary>
/// <remarks>
/// dHash (the "difference hash"): the grayscale picture averaged down to 9 × 8 cells, one bit per pair of neighbors in
/// a row (is the left one brighter?). Chosen over pHash (a 32 × 32 DCT keeping the lowest 8 × 8 frequencies) because
/// the cases asked for (resized, recompressed, bursts, small edits) are what dHash handles well: it compares
/// neighbors only, so brightness, contrast and gamma changes do not move it, and the box average hides compression
/// noise; it needs no floating-point transform, so 50,000 pictures cost only their decoding. pHash is better at crops
/// and strong filters, which are not "the same photo" here. The caller decodes the picture (Core has no picture
/// library): any size of 8-bit gray pixels, best a small one (the decoder's own scaling, e.g. a JPEG at 1/8).
/// </remarks>
public static class PerceptualHash
{
    /// <summary>The bits of a hash.</summary>
    public const int Bits = 64;

    /// <summary>
    /// The dHash of a grayscale picture: <paramref name="gray"/> holds <paramref name="height"/> rows of
    /// <paramref name="stride"/> bytes, the first <paramref name="width"/> of each a pixel's brightness.
    /// </summary>
    /// <exception cref="ArgumentException">An empty picture or a buffer too short for its size.</exception>
    public static ulong DHash(ReadOnlySpan<byte> gray, int width, int height, int stride = 0)
    {
        if (stride == 0)
        {
            stride = width;
        }
        if (width <= 0 || height <= 0 || stride < width || gray.Length < (long)stride * (height - 1) + width)
        {
            throw new ArgumentException("The picture has no pixels or the buffer is too short.", nameof(gray));
        }
        Span<double> cells = stackalloc double[9 * 8];
        Downscale(gray, width, height, stride, cells, 9, 8);
        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                if (cells[y * 9 + x] > cells[y * 9 + x + 1])
                {
                    hash |= 1UL << bit;
                }
                bit++;
            }
        }
        return hash;
    }

    /// <summary>How many bits of two hashes differ (0: look the same, around 32: unrelated).</summary>
    public static int Distance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    /// <summary>
    /// The average brightness of each of <paramref name="columns"/> × <paramref name="rows"/> cells (area-weighted, so
    /// a picture smaller than the grid still gives every cell a value).
    /// </summary>
    internal static void Downscale(ReadOnlySpan<byte> gray, int width, int height, int stride, Span<double> cells, int columns, int rows)
    {
        // the share of each pixel column in each cell column (a pixel on a border counts in both)
        var cellWidth = (double)width / columns;
        var cellHeight = (double)height / rows;
        for (var cy = 0; cy < rows; cy++)
        {
            var y0 = cy * cellHeight;
            var y1 = y0 + cellHeight;
            for (var cx = 0; cx < columns; cx++)
            {
                var x0 = cx * cellWidth;
                var x1 = x0 + cellWidth;
                double sum = 0, weight = 0;
                for (var py = (int)y0; py < Math.Min(height, (int)Math.Ceiling(y1)); py++)
                {
                    var wy = Math.Min(py + 1, y1) - Math.Max(py, y0);
                    if (wy <= 0)
                    {
                        continue;
                    }
                    var row = gray.Slice(py * stride, width);
                    for (var px = (int)x0; px < Math.Min(width, (int)Math.Ceiling(x1)); px++)
                    {
                        var wx = Math.Min(px + 1, x1) - Math.Max(px, x0);
                        if (wx <= 0)
                        {
                            continue;
                        }
                        sum += row[px] * wx * wy;
                        weight += wx * wy;
                    }
                }
                cells[cy * columns + cx] = weight > 0 ? sum / weight : 0;
            }
        }
    }
}
