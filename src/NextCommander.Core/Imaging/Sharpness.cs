namespace NextCommander.Core.Imaging;

/// <summary>
/// How sharp a picture is (<see cref="Sharpness.Measure"/>): the variance of its Laplacian and the spread of its
/// brightness. A picture with hardly any contrast (a clear sky, a blank page) is not judged at all.
/// </summary>
public readonly record struct SharpnessScore(double Laplacian, double Contrast)
{
    /// <summary>Whether the picture has enough contrast for its sharpness to mean something.</summary>
    public bool IsJudged => Contrast >= Sharpness.MinContrast;

    /// <summary>Whether the picture looks blurred (judged and under <see cref="Sharpness.BlurThreshold"/>).</summary>
    public bool IsBlurry => IsJudged && Laplacian < Sharpness.BlurThreshold;
}

/// <summary>
/// Blur detection (the gallery, user's request, 20 December 2026): the variance of the Laplacian of a gray picture.
/// Edges give the Laplacian large values of both signs, a blurred picture's soft edges small ones, so a low variance
/// means a blurred (out of focus or shaken) picture.
/// </summary>
/// <remarks>
/// The caller decodes the picture scaled down to <see cref="AnalysisSide"/> (Core has no picture library), so every
/// picture is measured at a comparable size: a larger one would score lower for the same blur, a much smaller one
/// would hide mild blur. The threshold is the usual rule of thumb for 8-bit pictures (100); flat pictures are left out
/// by <see cref="MinContrast"/>, as their Laplacian is small whether they are sharp or not.
/// </remarks>
public static class Sharpness
{
    /// <summary>The longest side a picture is measured at.</summary>
    public const int AnalysisSide = 1024;

    /// <summary>A Laplacian variance under this is blurred.</summary>
    public const double BlurThreshold = 100;

    /// <summary>The least standard deviation of the brightness for a picture to be judged.</summary>
    public const double MinContrast = 12;

    /// <summary>
    /// The sharpness of a gray picture: <paramref name="gray"/> holds <paramref name="height"/> rows of
    /// <paramref name="stride"/> bytes, the first <paramref name="width"/> of each a pixel's brightness. The Laplacian is
    /// the 4-neighbor one (center × -4 + the sides) over the inner pixels.
    /// </summary>
    /// <exception cref="ArgumentException">A buffer too short for the size.</exception>
    public static SharpnessScore Measure(ReadOnlySpan<byte> gray, int width, int height, int stride = 0)
    {
        if (stride == 0)
        {
            stride = width;
        }
        if (width <= 0 || height <= 0)
        {
            return new SharpnessScore(0, 0);
        }
        if (stride < width || gray.Length < (long)stride * (height - 1) + width)
        {
            throw new ArgumentException("The buffer is too short for the picture.", nameof(gray));
        }

        // the brightness' spread
        double sum = 0, squares = 0;
        for (var y = 0; y < height; y++)
        {
            var row = gray.Slice(y * stride, width);
            foreach (var value in row)
            {
                sum += value;
                squares += (double)value * value;
            }
        }
        var count = (double)width * height;
        var mean = sum / count;
        var contrast = Math.Sqrt(Math.Max(0, (squares / count) - (mean * mean)));
        if (width < 3 || height < 3)
        {
            return new SharpnessScore(0, contrast);
        }

        // the Laplacian's variance
        double lSum = 0, lSquares = 0;
        for (var y = 1; y < height - 1; y++)
        {
            var above = gray.Slice((y - 1) * stride, width);
            var row = gray.Slice(y * stride, width);
            var below = gray.Slice((y + 1) * stride, width);
            for (var x = 1; x < width - 1; x++)
            {
                double laplacian = above[x] + below[x] + row[x - 1] + row[x + 1] - (4 * row[x]);
                lSum += laplacian;
                lSquares += laplacian * laplacian;
            }
        }
        var inner = (double)(width - 2) * (height - 2);
        var lMean = lSum / inner;
        return new SharpnessScore(Math.Max(0, (lSquares / inner) - (lMean * lMean)), contrast);
    }
}
