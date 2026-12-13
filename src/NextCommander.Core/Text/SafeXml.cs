using System.Xml;
using System.Xml.Linq;

namespace NextCommander.Core.Text;

/// <summary>
/// XML from a file, an archive or a server is data: a DOCTYPE (entities that grow without bound) is refused, and no
/// external resource is ever fetched. <see cref="XDocument.Load(Stream)"/> and <c>Parse</c> accept a DTD by default.
/// </summary>
public static class SafeXml
{
    private static XmlReaderSettings Settings(bool ignoreDtd) => new()
    {
        DtdProcessing = ignoreDtd ? DtdProcessing.Ignore : DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersFromEntities = 1024,
    };

    public static XDocument Load(Stream stream, LoadOptions options = LoadOptions.None)
    {
        using var reader = XmlReader.Create(stream, Settings(false));
        return XDocument.Load(reader, options);
    }

    public static XDocument Parse(string xml, LoadOptions options = LoadOptions.None)
    {
        using var reader = XmlReader.Create(new StringReader(xml), Settings(false));
        return XDocument.Load(reader, options);
    }
}
