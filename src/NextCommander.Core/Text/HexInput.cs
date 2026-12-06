using System.Globalization;

namespace NextCommander.Core.Text;

/// <summary>What is typed or pasted into the hex editor: bytes as hex digits, offsets in hex or decimal.</summary>
public static class HexInput
{
    /// <summary>
    /// Bytes written as hex digits ("4D 5A", "4d5a", "0x4D, 0x5A", "4D-5A"); false when anything else is in the text or
    /// the digits are odd in number.
    /// </summary>
    public static bool TryParseBytes(string? text, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var digits = new System.Text.StringBuilder(text.Length);
        var parts = text.Split([' ', '\t', '\r', '\n', ',', '-', ':'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in parts)
        {
            var part = raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? raw[2..] : raw;
            if (part.Length == 0 || !part.All(Uri.IsHexDigit))
            {
                return false;
            }
            if (raw.Length != part.Length && part.Length % 2 != 0)
            {
                part = "0" + part; // 0xA is one byte
            }
            digits.Append(part);
        }
        if (digits.Length == 0 || digits.Length % 2 != 0)
        {
            return false;
        }
        bytes = Convert.FromHexString(digits.ToString());
        return true;
    }

    /// <summary>
    /// An offset: hex with 0x, a trailing h or a leading $ ("0x1F0", "1F0h", "$1F0"), or with a letter A-F in it;
    /// decimal otherwise. A leading + or - is relative to <paramref name="current"/>.
    /// </summary>
    public static bool TryParseOffset(string? text, long current, out long offset)
    {
        offset = 0;
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        var sign = 0;
        if (t.StartsWith('+') || t.StartsWith('-'))
        {
            sign = t[0] == '+' ? 1 : -1;
            t = t[1..];
        }
        var hex = false;
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            (hex, t) = (true, t[2..]);
        }
        else if (t.StartsWith('$'))
        {
            (hex, t) = (true, t[1..]);
        }
        else if (t.EndsWith('h') || t.EndsWith('H'))
        {
            (hex, t) = (true, t[..^1]);
        }
        else if (t.Any(c => c is >= 'a' and <= 'f' or >= 'A' and <= 'F'))
        {
            hex = true;
        }
        if (t.Length == 0 || !long.TryParse(t, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            return false;
        }
        offset = sign == 0 ? value : current + sign * value;
        return offset >= 0;
    }
}
