using System.Globalization;
using System.Text.RegularExpressions;

namespace NextCommander.Vfs.Archive;

/// <summary>
/// The names of a multi-volume RAR archive (user's request, 7 December 2026): the new ones, <c>name.part1.rar</c>,
/// <c>name.part2.rar</c> … (any number of digits, <c>part01</c> …), and the old ones, <c>name.rar</c>, <c>name.r00</c>,
/// <c>name.r01</c> … <c>name.r99</c>, then <c>name.s00</c> …. Unlike <c>name.7z.001</c> pieces, each volume has headers
/// of its own: SharpCompress reads them as a list, they are not joined byte by byte.
/// </summary>
public static partial class RarVolumes
{
    [GeneratedRegex(@"^(?<base>.+)\.part(?<number>\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PartName();

    [GeneratedRegex(@"^(?<base>.+)\.(?<letter>[r-z])(?<number>\d\d)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OldName();

    /// <summary>Whether <paramref name="fileName"/> is a later volume of the old naming (<c>.r00</c> … <c>.z99</c>).</summary>
    public static bool IsOldVolume(string fileName) => OldName().IsMatch(fileName);

    /// <summary>
    /// The name of the set's first volume: <c>x.part3.rar</c> → <c>x.part1.rar</c> (the same number of digits),
    /// <c>x.r04</c> → <c>x.rar</c>; other names as they are.
    /// </summary>
    public static string FirstName(string fileName)
    {
        if (PartName().Match(fileName) is { Success: true } part)
        {
            var digits = part.Groups["number"].Value.Length;
            return $"{part.Groups["base"].Value}.part{1.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0')}.rar";
        }
        if (OldName().Match(fileName) is { Success: true } old)
        {
            return old.Groups["base"].Value + "." + (char.IsUpper(old.Groups["letter"].Value[0]) ? "RAR" : "rar");
        }
        return fileName;
    }

    /// <summary>
    /// The volumes of the set that starts with <paramref name="firstName"/>, in order, while the next one exists
    /// (<paramref name="exists"/> is asked for names in the same folder); a single name when the archive is one file.
    /// </summary>
    public static IReadOnlyList<string> Names(string firstName, Func<string, bool> exists)
    {
        var names = new List<string> { firstName };
        if (PartName().Match(firstName) is { Success: true } part)
        {
            var digits = part.Groups["number"].Value.Length;
            if (int.Parse(part.Groups["number"].Value, CultureInfo.InvariantCulture) != 1)
            {
                return names;
            }
            for (var number = 2; number < 100_000; number++)
            {
                var next = $"{part.Groups["base"].Value}.part{number.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0')}.rar";
                if (!exists(next))
                {
                    break;
                }
                names.Add(next);
            }
            return names;
        }
        if (!firstName.EndsWith(".rar", StringComparison.OrdinalIgnoreCase))
        {
            return names;
        }
        var baseName = firstName[..^4];
        var upper = char.IsUpper(firstName[^3]);
        for (var index = 0; index < 900; index++)
        {
            // r00 … r99, then s00 … s99, t00 …
            var letter = (char)((upper ? 'R' : 'r') + (index / 100));
            var next = $"{baseName}.{letter}{(index % 100).ToString("D2", CultureInfo.InvariantCulture)}";
            if (!exists(next))
            {
                break;
            }
            names.Add(next);
        }
        return names;
    }
}
