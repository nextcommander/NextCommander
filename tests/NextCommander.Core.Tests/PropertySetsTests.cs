using NextCommander.Core.Documents;

namespace NextCommander.Core.Tests;

/// <summary>Old binary Office files' titles read from their summary information.</summary>
public sealed class PropertySetsTests
{
    private static readonly Guid Summary = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9");

    [Fact]
    public void An_old_document_gives_the_title_of_its_summary_information()
    {
        var summary = PersonalDataTests.PropertySet(Summary, (2, "Quarterly budget"), (4, "Jane Doe"));
        var file = NextCommander.Tests.Shared.TestDocuments.CompoundFile(("\u0005SummaryInformation", summary));
        using var stream = new MemoryStream(file);
        Assert.Equal("Quarterly budget", DocumentTitle.Read("doc", stream));

        Assert.Equal("Jane Doe", PropertySets.Text(summary, Summary, 4));
        Assert.Null(PropertySets.Text(summary, Summary, 3));
        Assert.Null(PropertySets.Text([1, 2, 3], Summary, 2));
    }
}

/// <summary>A PDF title in a Flate-compressed XMP metadata stream.</summary>
public sealed class CompressedXmpTitleTests
{
    [Fact]
    public void A_compressed_metadata_stream_gives_its_title()
    {
        var xmp = System.Text.Encoding.UTF8.GetBytes(
            "<x:xmpmeta><rdf:RDF><rdf:Description><dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">Packed &amp; small</rdf:li></rdf:Alt></dc:title></rdf:Description></rdf:RDF></x:xmpmeta>");
        var packed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(xmp);
        }
        var pdf = new MemoryStream();
        void Text(string s) => pdf.Write(System.Text.Encoding.ASCII.GetBytes(s));
        Text("%PDF-1.5\n1 0 obj\n<< /Type /Catalog /Metadata 2 0 R >>\nendobj\n");
        Text($"2 0 obj\n<< /Type /Metadata /Subtype /XML /Filter /FlateDecode /Length {packed.Length} >>\nstream\r\n");
        packed.WriteTo(pdf);
        Text("\nendstream\nendobj\n%%EOF\n");

        Assert.Null(DocumentTitle.XmpTitle(pdf.ToArray()));
        Assert.Equal("Packed & small", DocumentTitle.CompressedXmpTitle(pdf.ToArray()));
    }
}
