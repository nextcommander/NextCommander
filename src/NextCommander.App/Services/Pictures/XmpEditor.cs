using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using NextCommander.Core.Imaging;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// Changes a picture's XMP packet as the picture tool's options say (user's request, 7 December 2026), so programs
/// that read XMP before EXIF (Lightroom, Bridge, digiKam) show the same values: dc:creator, dc:rights and
/// dc:description set (wherever the packet had them: as elements or attributes, in any rdf:Description), and the dates
/// of the photo shifted (exif:DateTimeOriginal, exif:DateTimeDigitized, xmp:CreateDate, xmp:ModifyDate,
/// xmp:MetadataDate, photoshop:DateCreated) keeping how each was written. A packet it cannot read stays as it was.
/// </summary>
public static partial class XmpEditor
{
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Xml = XNamespace.Xml;

    private static readonly XName[] s_dates =
    [
        XNamespace.Get("http://ns.adobe.com/exif/1.0/") + "DateTimeOriginal",
        XNamespace.Get("http://ns.adobe.com/exif/1.0/") + "DateTimeDigitized",
        XNamespace.Get("http://ns.adobe.com/xap/1.0/") + "CreateDate",
        XNamespace.Get("http://ns.adobe.com/xap/1.0/") + "ModifyDate",
        XNamespace.Get("http://ns.adobe.com/xap/1.0/") + "MetadataDate",
        XNamespace.Get("http://ns.adobe.com/photoshop/1.0/") + "DateCreated",
    ];

    /// <summary><paramref name="xmp"/> (UTF-8; null: none) changed as <paramref name="options"/> say; the packet as it was when nothing changes.</summary>
    public static byte[]? Apply(byte[]? xmp, PictureOptions options)
    {
        if (xmp is null || !options.ChangesData)
        {
            return xmp;
        }
        XDocument document;
        try
        {
            var text = Encoding.UTF8.GetString(xmp).TrimStart('﻿').TrimEnd('\0');
            document = NextCommander.Core.Text.SafeXml.Parse(text, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return xmp;
        }
        var descriptions = document.Descendants(Rdf + "Description").ToList();
        if (descriptions.Count == 0)
        {
            return xmp;
        }
        var changed = false;
        if (options.Author.Trim() is { Length: > 0 } author)
        {
            changed |= Set(descriptions, "creator", Array(Rdf + "Seq", author, language: false));
        }
        if (options.Copyright.Trim() is { Length: > 0 } copyright)
        {
            changed |= Set(descriptions, "rights", Array(Rdf + "Alt", copyright, language: true));
        }
        if (options.Description.Trim() is { Length: > 0 } description)
        {
            changed |= Set(descriptions, "description", Array(Rdf + "Alt", description, language: true));
        }
        if (options.DateShiftMinutes is not 0 and not PictureOptions.InvalidShift)
        {
            changed |= ShiftDates(document, options.DateShiftMinutes);
        }
        if (!changed)
        {
            return xmp;
        }
        var result = new StringBuilder();
        foreach (var node in document.Nodes())
        {
            result.Append(node.ToString(SaveOptions.DisableFormatting));
        }
        return Encoding.UTF8.GetBytes(result.ToString());
    }

    /// <summary>An rdf:Seq / rdf:Alt with one item (in the Alt the default language).</summary>
    private static XElement Array(XName kind, string value, bool language)
    {
        var item = new XElement(Rdf + "li", value);
        if (language)
        {
            item.SetAttributeValue(Xml + "lang", "x-default");
        }
        return new XElement(kind, item);
    }

    /// <summary>
    /// dc:<paramref name="name"/> holds <paramref name="value"/>: the one the packet had is replaced where it was (other
    /// copies taken out), or the first rdf:Description gets it (the dc prefix declared when it is not yet).
    /// </summary>
    private static bool Set(List<XElement> descriptions, string name, XElement value)
    {
        var qualified = Dc + name;
        XElement? place = null;
        foreach (var description in descriptions)
        {
            if (description.Attribute(qualified) is { } attribute)
            {
                attribute.Remove();
                place ??= description;
            }
            foreach (var element in description.Elements(qualified).ToList())
            {
                if (place is null)
                {
                    place = description;
                    element.ReplaceNodes(value);
                    element.RemoveAttributes();
                    continue;
                }
                element.Remove();
            }
        }
        if (place is not null && place.Element(qualified) is not null)
        {
            return true;
        }
        place ??= descriptions.FirstOrDefault(d => d.GetPrefixOfNamespace(Dc) is not null) ?? descriptions[0];
        if (place.GetPrefixOfNamespace(Dc) is null)
        {
            place.SetAttributeValue(XNamespace.Xmlns + "dc", Dc.NamespaceName);
        }
        place.Add(new XElement(qualified, value));
        return true;
    }

    /// <summary>The photo's dates moved by <paramref name="minutes"/>, as attributes or elements.</summary>
    private static bool ShiftDates(XDocument document, int minutes)
    {
        var changed = false;
        foreach (var name in s_dates)
        {
            foreach (var attribute in document.Descendants().Attributes(name).ToList())
            {
                if (Shift(attribute.Value, minutes) is { } moved)
                {
                    attribute.Value = moved;
                    changed = true;
                }
            }
            foreach (var element in document.Descendants(name).Where(e => !e.HasElements).ToList())
            {
                if (Shift(element.Value, minutes) is { } moved)
                {
                    element.Value = moved;
                    changed = true;
                }
            }
        }
        return changed;
    }

    /// <summary>
    /// An XMP date (ISO 8601: a date with a time, seconds, a fraction and a zone each optional) moved by
    /// <paramref name="minutes"/>, written the way it was; null when it is not one or has no time.
    /// </summary>
    internal static string? Shift(string value, int minutes)
    {
        var match = IsoDate().Match(value.Trim());
        if (!match.Success || !match.Groups["time"].Success)
        {
            return null;
        }
        var seconds = match.Groups["sec"].Success ? int.Parse(match.Groups["sec"].Value, CultureInfo.InvariantCulture) : 0;
        var date = new DateTime(
            int.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["mo"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["d"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["mi"].Value, CultureInfo.InvariantCulture),
            Math.Min(seconds, 59),
            DateTimeKind.Unspecified).AddMinutes(minutes);
        var text = new StringBuilder(date.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture));
        if (match.Groups["sec"].Success)
        {
            text.Append(':').Append(date.Second.ToString("00", CultureInfo.InvariantCulture));
            if (match.Groups["frac"].Success)
            {
                text.Append(match.Groups["frac"].Value);
            }
        }
        if (match.Groups["zone"].Success)
        {
            text.Append(match.Groups["zone"].Value);
        }
        return text.ToString();
    }

    [GeneratedRegex(@"^(?<y>\d{4})-(?<mo>\d{2})-(?<d>\d{2})(?<time>T(?<h>\d{2}):(?<mi>\d{2})(:(?<sec>\d{2})(?<frac>\.\d+)?)?)?(?<zone>Z|[+-]\d{2}:?\d{2})?$")]
    private static partial Regex IsoDate();
}
