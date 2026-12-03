using System.Globalization;

namespace NextCommander.Core.Text;

/// <summary>
/// A whole stream read into memory, but no more than a limit: a bigger one is refused with an <see cref="IOException"/>
/// that says so, instead of filling the memory (memory audit, 3 December 2026).
/// </summary>
public static class LimitedRead
{
    /// <summary>The limit of texts read whole (compare, merge, patches: the compare window's own limit).</summary>
    public const long TextLimit = 64L * 1024 * 1024;

    /// <summary>The bytes of <paramref name="stream"/>; an <see cref="IOException"/> when there are more than <paramref name="limit"/>.</summary>
    public static async Task<byte[]> ReadAllAsync(Stream stream, long limit, string name, CancellationToken cancellationToken = default)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > limit)
            {
                throw TooLarge(name, limit);
            }
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }

    /// <summary>The error of a file too big to be read whole for what was asked.</summary>
    public static IOException TooLarge(string name, long limit) =>
        new(Localization.Localizer.T("{0} is too large for this (more than {1} MB).")
            .Replace("{0}", name, StringComparison.Ordinal)
            .Replace("{1}", (limit / (1024 * 1024)).ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal));
}
