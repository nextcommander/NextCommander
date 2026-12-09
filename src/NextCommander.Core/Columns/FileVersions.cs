using System.Diagnostics;
using System.Xml.Linq;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Columns;

/// <summary>
/// The version of a program file (the "Version" column): Windows' version resource of any file that has one, the
/// CFBundleShortVersionString of a macOS .app bundle; null for everything else and for files that are not local.
/// </summary>
public static class FileVersions
{
    public static string? Of(VfsEntry entry)
    {
        if (!entry.Path.IsLocal)
        {
            return null;
        }
        try
        {
            if (entry.IsDirectory)
            {
                return entry.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                    ? BundleVersion(Path.Combine(entry.Path.Path, "Contents", "Info.plist"))
                    : null;
            }
            if (OperatingSystem.IsWindows())
            {
                var info = FileVersionInfo.GetVersionInfo(entry.Path.Path);
                var version = string.IsNullOrWhiteSpace(info.ProductVersion) ? info.FileVersion : info.FileVersion ?? info.ProductVersion;
                return string.IsNullOrWhiteSpace(version) ? null : version.Trim();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
        {
            // unreadable: no version
        }
        return null;
    }

    /// <summary>CFBundleShortVersionString (else CFBundleVersion) of an Info.plist, XML or binary.</summary>
    private static string? BundleVersion(string plist)
    {
        if (!File.Exists(plist) || new FileInfo(plist).Length > 4 * 1024 * 1024)
        {
            return null;
        }
        var bytes = File.ReadAllBytes(plist);
        if (bytes.AsSpan().StartsWith("bplist00"u8))
        {
            var strings = BinaryPlist.TopLevelStrings(bytes);
            return Pick(key => strings.GetValueOrDefault(key));
        }
        using var reader = System.Xml.XmlReader.Create(new MemoryStream(bytes),
            new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null });
        var dict = XDocument.Load(reader).Root?.Element("dict");
        if (dict is null)
        {
            return null;
        }
        return Pick(key =>
            dict.Elements("key").FirstOrDefault(k => k.Value == key)?.ElementsAfterSelf().FirstOrDefault() is { Name.LocalName: "string" } value
                ? value.Value
                : null);
    }

    private static readonly string[] s_versionKeys = ["CFBundleShortVersionString", "CFBundleVersion"];

    private static string? Pick(Func<string, string?> valueOf) =>
        s_versionKeys.Select(k => valueOf(k)?.Trim()).FirstOrDefault(v => !string.IsNullOrEmpty(v));
}

/// <summary>The string values of the top-level dictionary of a binary property list ("bplist00"); others left out.</summary>
internal static class BinaryPlist
{
    public static Dictionary<string, string> TopLevelStrings(byte[] data)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (data.Length < 40)
            {
                return result;
            }
            var trailer = data.AsSpan(data.Length - 32);
            int offsetSize = trailer[6], refSize = trailer[7];
            var count = (long)ReadUInt(trailer[8..16]);
            var top = (long)ReadUInt(trailer[16..24]);
            var table = (long)ReadUInt(trailer[24..32]);
            if (offsetSize is < 1 or > 8 || refSize is < 1 or > 8 || count <= 0 || top >= count || table + (count * offsetSize) > data.Length - 32)
            {
                return result;
            }
            long OffsetOf(long obj) => (long)ReadUInt(data.AsSpan((int)(table + (obj * offsetSize)), offsetSize));
            var at = (int)OffsetOf(top);
            if (data[at] >> 4 != 0xD)
            {
                return result;
            }
            var (n, start) = Length(data, at);
            for (var i = 0; i < n; i++)
            {
                var key = (long)ReadUInt(data.AsSpan(start + (i * refSize), refSize));
                var value = (long)ReadUInt(data.AsSpan(start + ((n + i) * refSize), refSize));
                if (key < count && value < count && StringAt(data, (int)OffsetOf(key)) is { } k && StringAt(data, (int)OffsetOf(value)) is { } v)
                {
                    result[k] = v;
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            // a damaged list: what was read
        }
        return result;
    }

    private static string? StringAt(byte[] data, int at)
    {
        var kind = data[at] >> 4;
        if (kind is not (0x5 or 0x6))
        {
            return null;
        }
        var (n, start) = Length(data, at);
        return kind == 0x5
            ? System.Text.Encoding.ASCII.GetString(data, start, n)
            : System.Text.Encoding.BigEndianUnicode.GetString(data, start, n * 2);
    }

    /// <summary>The length of an object (its low nibble, or the integer after it when that is 0xF) and where its data starts.</summary>
    private static (int Length, int Start) Length(byte[] data, int at)
    {
        var low = data[at] & 0xF;
        if (low != 0xF)
        {
            return (low, at + 1);
        }
        var size = 1 << (data[at + 1] & 0xF);
        return (checked((int)ReadUInt(data.AsSpan(at + 2, size))), at + 2 + size);
    }

    private static ulong ReadUInt(ReadOnlySpan<byte> bytes)
    {
        ulong value = 0;
        foreach (var b in bytes)
        {
            value = (value << 8) | b;
        }
        return value;
    }
}
