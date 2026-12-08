using System.Buffers.Binary;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using NextCommander.App.Services.Design;
using NextCommander.App.Services.Pictures;
using NextCommander.App.Views;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Imaging;
using NextCommander.Core.Operations;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using SkiaSharp;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The picture tool and renaming by the date taken (user's request, 6 December 2026).</summary>
public sealed class PictureToolTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A JPEG of <paramref name="width"/> × <paramref name="height"/>: blue with a red 10 × 10 block at the top left; EXIF with the orientation and the date taken when given.</summary>
    internal static byte[] Photo(int width = 40, int height = 20, int orientation = 0, DateTime? taken = null, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, 10, 10, red);
        }
        using var image = SKImage.FromBitmap(bitmap);
        var data = image.Encode(format, 95).ToArray();
        if (format != SKEncodedImageFormat.Jpeg || (orientation == 0 && taken is null))
        {
            return data;
        }
        var segment = ExifSegment(orientation == 0 ? 1 : orientation, taken ?? new DateTime(2000, 1, 1));
        return [.. data[..2], .. segment, .. data[2..]];
    }

    /// <summary>An EXIF APP1 segment (little-endian TIFF): IFD0 with the orientation and the Exif IFD with DateTimeOriginal.</summary>
    private static byte[] ExifSegment(int orientation, DateTime taken)
    {
        var tiff = new byte[76];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 2);
        void Entry(int at, ushort tag, ushort type, uint count, uint value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at + 2), type);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + 4), count);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + 8), value);
        }
        Entry(10, 0x0112, 3, 1, (uint)orientation);
        Entry(22, 0x8769, 4, 1, 38);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(38), 1);
        Entry(40, 0x9003, 2, 20, 56);
        System.Text.Encoding.ASCII.GetBytes(taken.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(tiff, 56);
        var segment = new byte[4 + 6 + tiff.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(2 + 6 + tiff.Length));
        "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
        tiff.CopyTo(segment, 10);
        return segment;
    }

    private static SKBitmap Decode(byte[] data) => SKBitmap.Decode(data);

    private static bool IsRed(SKColor c) => c.Red > 180 && c.Blue < 90;

    private static bool IsBlue(SKColor c) => c.Blue > 180 && c.Red < 90;

    [AvaloniaFact]
    public void Pictures_are_turned_by_the_camera_resized_and_converted()
    {
        // EXIF 6: the camera was turned; shown upright the picture is 20 × 40 and the red block at the top right
        var photo = Photo(orientation: 6);
        var upright = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Png });
        Assert.Equal((20, 40), (upright.Width, upright.Height));
        using (var bitmap = Decode(upright.Data))
        {
            Assert.True(IsRed(bitmap.GetPixel(15, 5)));
            Assert.True(IsBlue(bitmap.GetPixel(5, 5)));
            Assert.True(IsBlue(bitmap.GetPixel(15, 35)));
        }

        // without straightening: as stored
        var asStored = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, AutoOrient = false, Format = PictureFormat.Png });
        Assert.Equal((40, 20), (asStored.Width, asStored.Height));

        // turned as asked
        var plain = Photo();
        using (var left = Decode(PictureProcessor.Process(plain, "jpg", new PictureOptions { Resize = PictureResize.None, Rotation = PictureRotation.Left, Format = PictureFormat.Png }).Data))
        {
            Assert.Equal((20, 40), (left.Width, left.Height));
            Assert.True(IsRed(left.GetPixel(5, 35))); // 90° counterclockwise: the top left goes to the bottom left
        }
        using (var half = Decode(PictureProcessor.Process(plain, "jpg", new PictureOptions { Resize = PictureResize.None, Rotation = PictureRotation.Half, Format = PictureFormat.Png }).Data))
        {
            Assert.True(IsRed(half.GetPixel(35, 15)));
            Assert.True(IsBlue(half.GetPixel(5, 5)));
        }

        // the window's small pictures: as stored, or turned
        using (var stored = PictureProcessor.Preview(photo, 20, new PictureOptions(), applied: false))
        {
            Assert.Equal(20, Math.Max(stored.Width, stored.Height));
            Assert.True(stored.Width > stored.Height);
            using var turned = PictureProcessor.Turned(stored, SKEncodedOrigin.RightTop, new PictureOptions());
            Assert.True(turned.Height > turned.Width);
        }
        Assert.Equal(new PictureInfo(40, 20, SKEncodedOrigin.RightTop), PictureProcessor.Info(photo));

        // resized and written as WebP
        var small = PictureProcessor.Process(plain, "jpg", new PictureOptions { Resize = PictureResize.Percent, Percent = 50, Format = PictureFormat.Webp });
        Assert.Equal((20, 10), (small.Width, small.Height));
        using (var codec = SKCodec.Create(new SKMemoryStream(small.Data)))
        {
            Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        }

        // a PNG with transparency as JPEG: on white
        using var clear = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul));
        clear.Erase(SKColors.Transparent);
        var png = SKImage.FromBitmap(clear).Encode(SKEncodedImageFormat.Png, 100).ToArray();
        using var white = Decode(PictureProcessor.Process(png, "png", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Jpeg }).Data);
        Assert.True(white.GetPixel(4, 4).Red > 240 && white.GetPixel(4, 4).Blue > 240);

        Assert.Throws<InvalidDataException>(() => PictureProcessor.Process("not a picture"u8.ToArray(), "jpg", new PictureOptions()));
    }

    [AvaloniaFact]
    public void A_jpeg_keeps_its_exif_with_the_orientation_set_upright()
    {
        var taken = new DateTime(2021, 8, 15, 10, 20, 30);
        var photo = Photo(orientation: 6, taken: taken);
        var result = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.LongestSide, Pixels = 20 });
        var segment = Assert.Single(JpegMetadata.App1Segments(result.Data));
        Assert.Equal(1, JpegMetadata.OrientationOf(segment)); // the pixels were turned: upright now
        using (var stream = new MemoryStream(result.Data))
        {
            Assert.Equal(taken, NextCommander.Columns.PhotoDates.Read(stream));
        }
        using (var codec = SKCodec.Create(new SKMemoryStream(result.Data)))
        {
            Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
            Assert.Equal((10, 20), (codec.Info.Width, codec.Info.Height));
        }

        // not straightened: the orientation stays for the viewer to apply
        var kept = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, AutoOrient = false });
        Assert.Equal(6, JpegMetadata.OrientationOf(Assert.Single(JpegMetadata.App1Segments(kept.Data))));

        // without keeping it: none
        var none = PictureProcessor.Process(photo, "jpg", new PictureOptions { KeepMetadata = false });
        Assert.Empty(JpegMetadata.App1Segments(none.Data));

        // as WebP: the EXIF goes along in its EXIF chunk
        var webp = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Webp });
        Assert.NotNull(WebpMetadata.ExifOf(webp.Data));
        using (var stream = new MemoryStream(webp.Data))
        {
            Assert.Equal(taken, NextCommander.Columns.PhotoDates.Read(stream));
        }
        using (var codec = SKCodec.Create(new SKMemoryStream(webp.Data)))
        {
            Assert.Equal((20, 40), (codec.Info.Width, codec.Info.Height)); // still a WebP SkiaSharp reads, upright
        }
    }

    [AvaloniaFact]
    public void The_location_is_taken_out_when_asked()
    {
        var photo = PhotoMapTests.PhotoAt(41.0256, 28.9741);
        using (var stream = new MemoryStream(photo))
        {
            Assert.NotNull(NextCommander.Columns.PhotoLocations.Read(stream)?.Location);
        }
        foreach (var format in new[] { PictureFormat.Jpeg, PictureFormat.Webp })
        {
            var removed = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, Format = format, RemoveLocation = true });
            using var stream = new MemoryStream(removed.Data);
            Assert.Null(NextCommander.Columns.PhotoLocations.Read(stream)?.Location);
        }
        var kept = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, RemoveLocation = false });
        using (var stream = new MemoryStream(kept.Data))
        {
            Assert.Equal(41.0256, NextCommander.Columns.PhotoLocations.Read(stream)!.Location!.Value.Latitude, 3);
        }
        Assert.True(JpegMetadata.HasGps(Assert.Single(JpegMetadata.App1Segments(kept.Data))));
        Assert.False(JpegMetadata.HasGps(Assert.Single(JpegMetadata.App1Segments(PictureProcessor.Process(photo, "jpg", new PictureOptions { RemoveLocation = true }).Data))));
    }

    [AvaloniaFact]
    public void Any_angle_turns_the_picture_and_fills_or_cuts_the_corners()
    {
        var photo = Photo(width: 200, height: 100);
        var options = new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Png, Rotation = PictureRotation.Custom, Angle = 20, CropAngle = false };
        var whole = PictureProcessor.Process(photo, "jpg", options);
        Assert.Equal(PictureOptions.AngleSize(200, 100, 20, crop: false), (whole.Width, whole.Height));
        using (var bitmap = Decode(whole.Data))
        {
            Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha); // a corner outside the picture: transparent in a PNG
            Assert.True(IsBlue(bitmap.GetPixel(whole.Width / 2, whole.Height / 2)));
        }

        // cut to the rectangle inside: no empty corners
        options.CropAngle = true;
        var cut = PictureProcessor.Process(photo, "jpg", options);
        Assert.Equal(PictureOptions.AngleSize(200, 100, 20, crop: true), (cut.Width, cut.Height));
        using (var bitmap = Decode(cut.Data))
        {
            foreach (var (x, y) in new[] { (1, 1), (cut.Width - 2, 1), (1, cut.Height - 2), (cut.Width - 2, cut.Height - 2) })
            {
                Assert.Equal(255, bitmap.GetPixel(x, y).Alpha);
            }
        }

        // a JPEG of the whole picture: white corners
        options.CropAngle = false;
        options.Format = PictureFormat.Jpeg;
        using (var bitmap = Decode(PictureProcessor.Process(photo, "jpg", options).Data))
        {
            var corner = bitmap.GetPixel(0, 0);
            Assert.True(corner.Red > 230 && corner.Green > 230 && corner.Blue > 230);
        }
    }

    [AvaloniaFact]
    public void The_photo_data_goes_into_png_and_webp_and_back_with_the_new_size()
    {
        var taken = new DateTime(2022, 3, 4, 5, 6, 7);
        var photo = Photo(width: 40, height: 20, orientation: 1, taken: taken);
        DateTime? TakenOf(byte[] data)
        {
            using var stream = new MemoryStream(data);
            return NextCommander.Columns.PhotoDates.Read(stream);
        }

        // JPEG → PNG: the EXIF goes into an eXIf chunk the PNG readers find
        var png = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Png });
        Assert.NotNull(PngMetadata.ExifOf(png.Data));
        Assert.Equal(taken, TakenOf(png.Data));
        using (var codec = SKCodec.Create(new SKMemoryStream(png.Data)))
        {
            Assert.Equal((40, 20), (codec.Info.Width, codec.Info.Height)); // still a PNG SkiaSharp reads (chunk CRCs right)
        }

        // PNG → JPEG and → WebP: carried on
        var back = PictureProcessor.Process(png.Data, "png", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Jpeg });
        Assert.Equal(taken, TakenOf(back.Data));
        var webp = PictureProcessor.Process(png.Data, "png", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Webp });
        Assert.Equal(taken, TakenOf(webp.Data));
        // WebP → PNG
        Assert.Equal(taken, TakenOf(PictureProcessor.Process(webp.Data, "webp", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Png }).Data));
        // not asked: nothing goes along
        Assert.Null(PngMetadata.ExifOf(PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Png, KeepMetadata = false }).Data));

        // an XMP packet goes along too, its orientation upright and its size the new one
        var xmp = "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:Description tiff:Orientation=\"6\" exif:PixelXDimension=\"40\" exif:PixelYDimension=\"20\"/></x:xmpmeta>";
        var withXmp = new PhotoMetadata(null, System.Text.Encoding.UTF8.GetBytes(xmp)).WriteInto(png.Data, PictureFormat.Png);
        Assert.Equal(xmp, System.Text.Encoding.UTF8.GetString(PngMetadata.XmpOf(withXmp)!));
        var prepared = PhotoMetadata.Read(withXmp)!.Prepared(resetOrientation: true, removeLocation: false, 10, 5);
        var text = System.Text.Encoding.UTF8.GetString(prepared.Xmp!);
        Assert.Contains("tiff:Orientation=\"1\"", text);
        Assert.Contains("exif:PixelXDimension=\"10\"", text);
        Assert.Contains("exif:PixelYDimension=\"5\"", text);
        var jpegWithXmp = prepared.WriteInto(PictureProcessor.Process(photo, "jpg", new PictureOptions { KeepMetadata = false }).Data, PictureFormat.Jpeg);
        Assert.Contains(JpegMetadata.App1Segments(jpegWithXmp), s => System.Text.Encoding.UTF8.GetString(s).Contains("tiff:Orientation=\"1\"", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void The_photo_data_is_changed_in_the_new_pictures()
    {
        var taken = new DateTime(2021, 8, 15, 10, 20, 30);
        var photo = PhotoMapTests.PhotoAt(41.0256, 28.9741);
        var dated = Photo(orientation: 6, taken: taken);
        NextCommander.Columns.PhotoDetails Details(byte[] data)
        {
            using var stream = new MemoryStream(data);
            return NextCommander.Columns.PhotoDetails.Read(stream);
        }
        string? Fact(byte[] data, string label) => Details(data).Summary.FirstOrDefault(f => f.Label == label)?.Value;

        var options = new PictureOptions { Resize = PictureResize.None, Author = "Ayşe Yılmaz", Copyright = "© 2026 Ayşe", Description = "Kapadokya, balonlar", RemoveLocation = false };
        foreach (var format in new[] { PictureFormat.Jpeg, PictureFormat.Png, PictureFormat.Webp })
        {
            options.Format = format;
            var result = PictureProcessor.Process(photo, "jpg", options).Data;
            Assert.Equal("Ayşe Yılmaz", Fact(result, "Author"));
            Assert.Equal("© 2026 Ayşe", Fact(result, "Copyright"));
            Assert.Equal("Kapadokya, balonlar", Fact(result, "Description"));
            Assert.StartsWith("41.02560", Fact(result, "Location"), StringComparison.Ordinal); // the rest of the data stays
        }

        // the date taken shifted, the orientation still set upright after the pixels were turned
        var shifted = PictureProcessor.Process(dated, "jpg", new PictureOptions { Resize = PictureResize.None, DateShiftMinutes = -90 }).Data;
        using (var stream = new MemoryStream(shifted))
        {
            Assert.Equal(taken.AddMinutes(-90), NextCommander.Columns.PhotoDates.Read(stream));
        }
        Assert.Equal(1, JpegMetadata.OrientationOf(Assert.Single(JpegMetadata.App1Segments(shifted))));

        // without carrying the picture's own data: only the new values
        var only = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, KeepMetadata = false, Author = "Ali" }).Data;
        Assert.Equal("Ali", Fact(only, "Author"));
        Assert.Null(Fact(only, "Location"));
        // nothing asked: nothing written
        Assert.Empty(JpegMetadata.App1Segments(PictureProcessor.Process(Photo(), "jpg", new PictureOptions { Resize = PictureResize.None }).Data));
    }

    [AvaloniaFact]
    public void The_xmp_data_follows_the_changes()
    {
        // as Lightroom writes it: the dates as attributes, the creator as a list, the rights in a second rdf:Description
        var packet = "<?xpacket begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?>\n"
            + "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">\n"
            + "<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\" xmlns:exif=\"http://ns.adobe.com/exif/1.0/\""
            + " xmp:CreateDate=\"2021-08-15T10:20:30.12+03:00\" exif:DateTimeOriginal=\"2021-08-15T10:20:30\">\n"
            + "<dc:creator xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><rdf:Seq><rdf:li>Old Name</rdf:li></rdf:Seq></dc:creator>\n"
            + "</rdf:Description>\n"
            + "<rdf:Description rdf:about=\"\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:rights><rdf:Alt><rdf:li xml:lang=\"x-default\">Old rights</rdf:li></rdf:Alt></dc:rights></rdf:Description>\n"
            + "</rdf:RDF></x:xmpmeta>\n<?xpacket end=\"w\"?>";
        var options = new PictureOptions { Author = "Ayşe Yılmaz", Copyright = "© 2026 Ayşe", Description = "Balonlar", DateShiftMinutes = -90 };
        var changed = System.Text.Encoding.UTF8.GetString(XmpEditor.Apply(System.Text.Encoding.UTF8.GetBytes(packet), options)!);
        var document = System.Xml.Linq.XDocument.Parse(changed);
        System.Xml.Linq.XNamespace dc = "http://purl.org/dc/elements/1.1/";
        Assert.Equal("Ayşe Yılmaz", Assert.Single(document.Descendants(dc + "creator")).Value);
        Assert.Equal("© 2026 Ayşe", Assert.Single(document.Descendants(dc + "rights")).Value);
        Assert.Equal("Balonlar", Assert.Single(document.Descendants(dc + "description")).Value);
        Assert.DoesNotContain("Old", changed, StringComparison.Ordinal);
        Assert.Contains("xmp:CreateDate=\"2021-08-15T08:50:30.12+03:00\"", changed, StringComparison.Ordinal); // the way it was written
        Assert.Contains("exif:DateTimeOriginal=\"2021-08-15T08:50:30\"", changed, StringComparison.Ordinal);
        Assert.StartsWith("<?xpacket begin=", changed, StringComparison.Ordinal);
        Assert.EndsWith("<?xpacket end=\"w\"?>", changed, StringComparison.Ordinal);

        // read through MetadataExtractor from a picture made with it
        var jpeg = PictureProcessor.Process(Photo(), "jpg", new PictureOptions { Resize = PictureResize.None, KeepMetadata = false });
        var withXmp = new PhotoMetadata(null, System.Text.Encoding.UTF8.GetBytes(packet)).WriteInto(jpeg.Data, PictureFormat.Jpeg);
        var result = PictureProcessor.Process(withXmp, "jpg", new PictureOptions { Resize = PictureResize.None, Author = "Ali" });
        using (var stream = new MemoryStream(result.Data))
        {
            var tags = NextCommander.Columns.PhotoDetails.Read(stream).Tags;
            Assert.Contains(tags, t => t.Group == "XMP" && t.Value.Contains("Ali", StringComparison.Ordinal));
            Assert.DoesNotContain(tags, t => t.Value.Contains("Old Name", StringComparison.Ordinal));
        }

        // a packet without these gets them in its first description; one it cannot read, or no change, stays as it was
        var bare = "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"><rdf:Description rdf:about=\"\"/></rdf:RDF></x:xmpmeta>";
        Assert.Contains("Ali</rdf:li>", System.Text.Encoding.UTF8.GetString(XmpEditor.Apply(System.Text.Encoding.UTF8.GetBytes(bare), new PictureOptions { Author = "Ali" })!), StringComparison.Ordinal);
        var broken = System.Text.Encoding.UTF8.GetBytes("<x:xmpmeta");
        Assert.Same(broken, XmpEditor.Apply(broken, options));
        var same = System.Text.Encoding.UTF8.GetBytes(packet);
        Assert.Same(same, XmpEditor.Apply(same, new PictureOptions()));
        Assert.Null(XmpEditor.Shift("2021-08-15", 60)); // a date without a time is left
        Assert.Equal("2021-08-16T00:30Z", XmpEditor.Shift("2021-08-15T23:30Z", 60));
    }

    [AvaloniaFact]
    public void The_photo_data_is_changed_in_place_without_touching_the_picture()
    {
        var taken = new DateTime(2021, 8, 15, 10, 20, 30);
        var jpeg = Photo(orientation: 6, taken: taken);
        var options = new PictureOptions { Author = "Ayşe", Copyright = "© Ayşe", DateShiftMinutes = 60 };
        foreach (var format in new[] { PictureFormat.Jpeg, PictureFormat.Png, PictureFormat.Webp })
        {
            var original = format == PictureFormat.Jpeg ? jpeg
                : PictureProcessor.Process(jpeg, "jpg", new PictureOptions { Resize = PictureResize.None, Format = format, Rotation = PictureRotation.None }).Data;
            var changed = PhotoMetadata.ChangeInPlace(original, options)!;
            byte[] Bare(byte[] data) => format switch
            {
                PictureFormat.Jpeg => JpegMetadata.WithoutPhotoData(data),
                PictureFormat.Png => PngMetadata.WithoutPhotoData(data),
                _ => WebpMetadata.WithoutPhotoData(data),
            };
            Assert.Equal(Bare(original), Bare(changed)); // the picture itself is byte for byte the same
            using var stream = new MemoryStream(changed);
            var details = NextCommander.Columns.PhotoDetails.Read(stream);
            Assert.Equal("Ayşe", details.Summary.FirstOrDefault(f => f.Label == "Author")?.Value);
            using var dates = new MemoryStream(changed);
            Assert.Equal(taken.AddHours(1), NextCommander.Columns.PhotoDates.Read(dates));
            if (format == PictureFormat.Jpeg)
            {
                Assert.Equal(6, JpegMetadata.OrientationOf(JpegMetadata.App1Segments(changed).First(JpegMetadata.IsExif))); // not turned
            }
        }
        Assert.Null(PhotoMetadata.ChangeInPlace(jpeg, new PictureOptions())); // nothing to change
        Assert.Null(PhotoMetadata.ChangeInPlace([1, 2, 3], options)); // not a picture it knows
    }

    [AvaloniaFact]
    public async Task Heic_pictures_are_read_through_a_jpeg_and_kept_as_jpeg()
    {
        var options = new PictureOptions();
        Assert.Equal(PictureFormat.Jpeg, options.FormatFor("HEIC"));
        Assert.Equal("IMG_0001.jpg", options.TargetName("IMG_0001.heic"));
        Assert.Equal(PictureFormat.Png, options.FormatFor("gif"));

        var taken = new DateTime(2023, 5, 6, 7, 8, 9);
        var jpeg = Photo(orientation: 6, taken: taken);
        try
        {
            // the converter the system has is replaced: the tool reads what it writes
            SystemPictureConverter.Override = async (input, output, ct) => await File.WriteAllBytesAsync(output, jpeg, ct);
            Assert.True(PictureProcessor.CanRead("heic"));
            // camera RAW the same way, kept as JPEG
            Assert.True(PictureProcessor.CanRead("NEF"));
            Assert.Equal("DSC_0001.jpg", options.TargetName("DSC_0001.NEF"));
            Assert.Equal(PictureFormat.Jpeg, options.FormatFor("dng"));
            Assert.Equal(jpeg, await SystemPictureConverter.ToJpegAsync([0, 1, 2], "cr3", CancellationToken.None));
            Assert.Equal(jpeg, await SystemPictureConverter.ToJpegAsync([0, 1, 2], "heic", CancellationToken.None));
            SystemPictureConverter.Override = (_, _, _) => Task.CompletedTask; // writes nothing
            await Assert.ThrowsAsync<InvalidDataException>(() => SystemPictureConverter.ToJpegAsync([0], "heic", CancellationToken.None));
        }
        finally
        {
            SystemPictureConverter.Override = null;
        }

        // a real camera RAW file through the system's converter (FM_TEST_RAW=<file>; none is made here)
        if (Environment.GetEnvironmentVariable("FM_TEST_RAW") is { Length: > 0 } rawFile && File.Exists(rawFile))
        {
            var fromRaw = await SystemPictureConverter.ToJpegAsync(File.ReadAllBytes(rawFile), Path.GetExtension(rawFile).TrimStart('.'), CancellationToken.None);
            Assert.NotNull(PictureProcessor.Info(fromRaw));
            var madeFromRaw = PictureProcessor.Process(fromRaw, Path.GetExtension(rawFile).TrimStart('.'), new PictureOptions { Resize = PictureResize.LongestSide, Pixels = 800 });
            Assert.Equal(PictureFormat.Jpeg, madeFromRaw.Format);
            Assert.Equal(800, Math.Max(madeFromRaw.Width, madeFromRaw.Height));
        }

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        // macOS's own sips: the orientation and the date taken go along
        var folder = Path.Combine(_fx.Root, "heic");
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "photo.jpg");
        var heic = Path.Combine(folder, "photo.heic");
        File.WriteAllBytes(source, jpeg);
        using (var sips = System.Diagnostics.Process.Start("/usr/bin/sips", ["-s", "format", "heic", source, "--out", heic]))
        {
            await sips.WaitForExitAsync();
        }
        var converted = await SystemPictureConverter.ToJpegAsync(File.ReadAllBytes(heic), "heic", CancellationToken.None);
        var info = PictureProcessor.Info(converted)!;
        Assert.True(info.Sideways);
        using (var stream = new MemoryStream(converted))
        {
            Assert.Equal(taken, NextCommander.Columns.PhotoDates.Read(stream));
        }
        var made = PictureProcessor.Process(converted, "heic", new PictureOptions { Resize = PictureResize.None });
        Assert.Equal(PictureFormat.Jpeg, made.Format);
        Assert.Equal((20, 40), (made.Width, made.Height)); // turned upright
    }

    [AvaloniaFact]
    public async Task Avif_is_written_through_the_systems_program_with_the_photo_data()
    {
        var options = new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Avif, Quality = 60, Author = "Ayşe", RemoveLocation = false };
        Assert.Equal("photo.avif", options.TargetName("photo.jpg"));
        Assert.True(options.IsLossy("jpg"));
        var photo = PhotoMapTests.PhotoAt(41.0256, 28.9741);
        try
        {
            // the writer gets a PNG holding the photo data and the quality
            byte[]? given = null;
            var quality = 0;
            SystemPictureConverter.AvifOverride = async (input, output, q, ct) =>
            {
                given = await File.ReadAllBytesAsync(input, ct);
                quality = q;
                await File.WriteAllBytesAsync(output, [1, 2, 3], ct);
            };
            Assert.True(SystemPictureConverter.CanWriteAvif);
            var result = await PictureProcessor.ProcessAsync(photo, "jpg", options, CancellationToken.None);
            Assert.Equal(PictureFormat.Avif, result.Format);
            Assert.Equal([1, 2, 3], result.Data);
            Assert.Equal(60, quality);
            Assert.True(PngMetadata.IsPng(given!));
            using var stream = new MemoryStream(given!);
            Assert.Equal("Ayşe", NextCommander.Columns.PhotoDetails.Read(stream).Summary.FirstOrDefault(f => f.Label == "Author")?.Value);
        }
        finally
        {
            SystemPictureConverter.AvifOverride = null;
        }

        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        // macOS's own sips: a real AVIF that keeps the place and the author, smaller at a lower quality
        var avif = await PictureProcessor.ProcessAsync(photo, "jpg", options, CancellationToken.None);
        Assert.Equal("ftypavif", System.Text.Encoding.ASCII.GetString(avif.Data, 4, 8));
        using (var stream = new MemoryStream(avif.Data))
        {
            var details = NextCommander.Columns.PhotoDetails.Read(stream);
            Assert.StartsWith("41.02560", details.Summary.FirstOrDefault(f => f.Label == "Location")?.Value, StringComparison.Ordinal);
            Assert.Equal("Ayşe", details.Summary.FirstOrDefault(f => f.Label == "Author")?.Value);
        }
    }

    [AvaloniaFact]
    public async Task The_window_writes_the_data_into_the_originals_and_puts_it_back()
    {
        var folder = Path.Combine(_fx.Root, "inplace");
        Directory.CreateDirectory(folder);
        var jpegPath = Path.Combine(folder, "a.jpg");
        var gifPath = Path.Combine(folder, "b.gif");
        File.WriteAllBytes(jpegPath, Photo(taken: new DateTime(2020, 1, 2, 3, 4, 5)));
        File.WriteAllBytes(gifPath, PictureProcessor.Process(Photo(), "jpg", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Png }).Data);
        var before = File.ReadAllBytes(jpegPath);
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var entries = await registry.Resolve(VfsPath.Local(folder)).ListAsync(VfsPath.Local(folder), CancellationToken.None);
        var window = new PictureToolView(new PictureToolRequest(entries, 0, new PictureOptions { Resize = PictureResize.None }, null, registry));
        var host = Host(window);
        await window.PicturesRead;
        await SettleAsync();
        Button ButtonOf(string text) => window.GetLogicalDescendants().OfType<Button>().Single(b => Nc.TextOf(b) == text);
        string[] Texts() => [.. window.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty)];

        var write = ButtonOf("Write into the originals…");
        Assert.False(write.IsEnabled); // nothing to change yet
        window.GetLogicalDescendants().OfType<TextBox>().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Author").Text = "Ali";
        await SettleAsync();
        Assert.True(write.IsEnabled);
        write.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.Contains(Texts(), t => t.StartsWith("Change the data of 1 original?", StringComparison.Ordinal) && t.Contains("1 picture of another format is left.", StringComparison.Ordinal));
        Assert.Equal(before, File.ReadAllBytes(jpegPath)); // asked first

        ButtonOf("Write").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntilAsync(() => Texts().Contains("The data of 1 original was changed."));
        var after = File.ReadAllBytes(jpegPath);
        Assert.NotEqual(before, after);
        Assert.Equal(JpegMetadata.WithoutPhotoData(before), JpegMetadata.WithoutPhotoData(after));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp")); // no temp file left
        using (var stream = new MemoryStream(after))
        {
            Assert.Equal("Ali", NextCommander.Columns.PhotoDetails.Read(stream).Summary.FirstOrDefault(f => f.Label == "Author")?.Value);
        }

        ButtonOf("Undo").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntilAsync(() => Texts().Contains("The data of 1 original was put back."));
        Assert.Equal(before, File.ReadAllBytes(jpegPath));
        host.Close();
    }

    [AvaloniaFact]
    public void The_photo_data_is_read_for_the_window()
    {
        using var stream = new MemoryStream(PhotoMapTests.PhotoAt(41.0256, 28.9741));
        var details = NextCommander.Columns.PhotoDetails.Read(stream);
        Assert.True(details.HasExif);
        Assert.Contains(details.Summary, f => f.Label == "Location" && f.Value.StartsWith("41.02560", StringComparison.Ordinal));
        using var dated = new MemoryStream(Photo(taken: new DateTime(2022, 3, 4, 5, 6, 7)));
        Assert.Contains(NextCommander.Columns.PhotoDetails.Read(dated).Summary, f => f.Label == "Date taken");
        Assert.NotEmpty(details.Tags);
        Assert.DoesNotContain(details.Tags, t => t.Group == "File"); // the file's own name and size are not the picture's data
        using var plain = new MemoryStream(Photo());
        Assert.Empty(NextCommander.Columns.PhotoDetails.Read(plain).Summary);
    }

    private sealed class FolderTrash(string folder) : ITrashService
    {
        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Path.GetFileName(nativePath)));
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task The_job_writes_next_to_the_original_asks_about_taken_names_and_replaces_in_place()
    {
        var folder = Path.Combine(_fx.Root, "pictures");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "a.jpg"), Photo());
        File.WriteAllBytes(Path.Combine(folder, "b.png"), Photo(format: SKEncodedImageFormat.Png));
        File.WriteAllBytes(Path.Combine(folder, "broken.jpg"), "no picture"u8.ToArray());
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        async Task<IReadOnlyList<VfsEntry>> Entries(params string[] names)
        {
            var all = await registry.Resolve(VfsPath.Local(folder)).ListAsync(VfsPath.Local(folder), CancellationToken.None);
            return [.. names.Select(n => all.Single(e => e.Name == n))];
        }

        // next to the original with a suffix, as WebP; a picture that cannot be read is an error of its own
        var options = new PictureOptions { Resize = PictureResize.Percent, Percent = 50, Format = PictureFormat.Webp, Output = PictureOutput.SameFolder, Suffix = "_small" };
        var job = new PictureJob(registry, await Entries("a.jpg", "b.png", "broken.jpg"), options, null, null);
        await job.RunAsync();
        Assert.True(File.Exists(Path.Combine(folder, "a_small.webp")));
        Assert.True(File.Exists(Path.Combine(folder, "b_small.webp")));
        Assert.Equal(2, job.Created.Count);
        Assert.Contains(job.Errors, e => e.Item.EndsWith("broken.jpg", StringComparison.Ordinal));

        // again: the names are taken; as chosen in the window, a new name, skipped or written over
        var again = new PictureJob(registry, await Entries("a.jpg"), options, null, null);
        var finished = new List<(string, bool)>();
        again.ItemFinished += (_, done) => finished.Add((done.Entry.Name, done.Written));
        await again.RunAsync();
        Assert.True(File.Exists(Path.Combine(folder, "a_small (2).webp")));
        Assert.Equal([("a.jpg", true)], finished);
        Assert.True(again.WrittenBytes > 0);
        options.Conflict = PictureConflict.Skip;
        var skip = new PictureJob(registry, await Entries("a.jpg"), options, null, null);
        await skip.RunAsync();
        Assert.Empty(skip.Created);
        options.Conflict = PictureConflict.Overwrite;
        var over = new PictureJob(registry, await Entries("a.jpg"), options, null, null);
        await over.RunAsync();
        Assert.Equal([VfsPath.Local(Path.Combine(folder, "a_small.webp"))], over.Overwritten);

        // in place, as JPEG: the PNG original goes to the trash, the new file has the JPEG name
        var trash = Path.Combine(_fx.Root, "trash");
        var replace = new PictureJob(registry, await Entries("b.png"), new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Jpeg, Output = PictureOutput.Replace }, null, new FolderTrash(trash));
        await replace.RunAsync();
        Assert.Empty(replace.Errors);
        Assert.False(File.Exists(Path.Combine(folder, "b.png")));
        Assert.True(File.Exists(Path.Combine(trash, "b.png")));
        Assert.True(File.Exists(Path.Combine(folder, "b.jpg")));
        Assert.Equal([VfsPath.Local(Path.Combine(folder, "b.png"))], replace.Trashed);
        Assert.Empty(Directory.GetFiles(folder, "*.nc~*")); // no temporary file left

        // undone: the new picture removed (no store here to bring the original back: said in the plan)
        var undo = NextCommander.App.Services.FileUndo.ForPictures(registry, replace, null, null);
        Assert.NotNull(undo);
        await undo.RunAsync(CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(folder, "b.jpg")));
    }

    /// <summary>The view in a window of its own, at the size of a maximized page (the tests that do not need the main window).</summary>
    internal static Window Host(PictureToolView view, UiFixture fx)
    {
        var host = fx.Track(new Window { Content = view, Width = 1120, Height = 760 });
        host.Closed += (_, _) => view.Release();
        host.Show();
        return host;
    }

    private Window Host(PictureToolView view) => Host(view, _fx);

    [AvaloniaFact]
    public async Task The_tool_opens_in_the_other_panel_saves_there_and_ctrl_z_takes_it_back()
    {
        var (w, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("photo.jpg"), Photo(orientation: 6));
        File.WriteAllBytes(_fx.L("second.jpg"), Photo());
        await vm.Left.RefreshAsync();
        foreach (var item in vm.Left.Items.Where(i => i.FullName is "photo.jpg" or "second.jpg" or "a.txt"))
        {
            item.IsMarked = true;
        }
        vm.Settings.PictureTool = new PictureOptions { Resize = PictureResize.LongestSide, Pixels = 20, Output = PictureOutput.OtherPanel };
        await vm.ExecuteAsync("nc_PictureTool");
        var request = vm.PanelTool as PictureToolRequest;
        Assert.NotNull(request);
        Assert.Equal(2, request.Pictures.Count);
        Assert.Equal(1, request.LeftOut); // a.txt
        Assert.Equal(_fx.R(), request.OtherFolder?.Path.TrimEnd(Path.DirectorySeparatorChar));
        Assert.Same(vm.RightSide, vm.PanelToolSide); // in place of the other panel

        var window = w.PanelTool as PictureToolView;
        Assert.NotNull(window);
        Assert.True(w.PanelToolHost.IsVisible);
        await window.PicturesRead;
        await SettleAsync();
        Assert.All(window.Items, i => Assert.NotNull(i.Info));
        Assert.StartsWith("2 pictures · ", window.SummaryText, StringComparison.Ordinal);
        Assert.Contains(window.TagTexts, t => t.StartsWith("Taken sideways", StringComparison.Ordinal));
        Assert.Equal(window.Bounds.Width < 760 && window.Bounds.Height >= 640, window.IsStacked); // narrow and tall: the settings under the picture
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "picture-tool-panel.png"));
        }

        // Maximize: the same view, its pictures read, on a page of its own; Back into the panel puts it there again
        w.MaximizeTool();
        Assert.Null(w.PanelTool);
        Assert.Null(vm.PanelTool);
        Assert.Same(window, w.ToolPage);
        Assert.Equal(WorkspacePage.Tool, w.CurrentPage);
        Assert.Contains(WorkspacePage.Tool, w.OpenPages);
        await SettleAsync();
        Assert.False(window.IsStacked); // the whole width: side by side
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } page)
        {
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(page, "picture-tool-page.png"));
        }
        w.RestoreTool();
        Assert.Null(w.ToolPage);
        Assert.Same(window, w.PanelTool);
        Assert.Equal(WorkspacePage.Files, w.CurrentPage);
        Assert.Equal(2, window.Items.Count(i => i.Info is not null));

        // a tall window: over the narrow panel the settings go under the picture
        w.Height = 1000;
        await SettleAsync();
        Assert.True(window.IsStacked);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } tall)
        {
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(tall, "picture-tool-panel-tall.png"));
        }

        await window.StartAsync();
        await SettleAsync();
        Assert.True(File.Exists(_fx.R("photo.jpg")));
        Assert.True(File.Exists(_fx.R("second.jpg")));
        using (var codec = SKCodec.Create(_fx.R("photo.jpg")))
        {
            Assert.Equal((10, 20), (codec.Info.Width, codec.Info.Height)); // straightened, then 20 on the longest side
        }
        Assert.Equal(20, vm.Settings.PictureTool.Pixels); // kept for the next time
        Assert.All(window.Items, i => Assert.Equal("ok", i.Status));
        Assert.StartsWith("✓ 2 pictures saved", window.SummaryText, StringComparison.Ordinal);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } done)
        {
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(done, "picture-tool-done.png"));
        }

        // Close puts the panel back
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = window });
        Assert.Null(vm.PanelTool);
        Assert.Null(w.PanelTool);
        Assert.False(w.PanelToolHost.IsVisible);

        await WaitUntilAsync(() => vm.Undo.Count > 0);
        await vm.ExecuteAsync("nc_Undo");
        Assert.Contains("The 2 pictures made are", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.False(File.Exists(_fx.R("photo.jpg")));
        Assert.True(File.Exists(_fx.L("photo.jpg")));

        // nothing but other files: said, no window
        foreach (var item in vm.Left.Items)
        {
            item.IsMarked = false;
        }
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
        await vm.ExecuteAsync("nc_PictureTool");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Select pictures first", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task The_window_follows_the_settings_and_refuses_what_cannot_be_used()
    {
        var folder = Path.Combine(_fx.Root, "pics");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "big.jpg"), Photo(width: 400, height: 300));
        File.WriteAllBytes(Path.Combine(folder, "small.jpg"), Photo());
        File.WriteAllBytes(Path.Combine(folder, "gps.jpg"), PhotoMapTests.PhotoAt(41, 29));
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var entries = await registry.Resolve(VfsPath.Local(folder)).ListAsync(VfsPath.Local(folder), CancellationToken.None);
        var window = new PictureToolView(new PictureToolRequest(entries, 0, new PictureOptions { Resize = PictureResize.LongestSide, Pixels = 200, Output = PictureOutput.SameFolder }, null, registry));
        var host = Host(window);
        await window.PicturesRead;
        await SettleAsync();
        string[] Texts() => [.. window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];
        Assert.Contains(Texts(), t => t.StartsWith("2 pictures are already smaller", StringComparison.Ordinal));
        Assert.Contains(Texts(), t => t.StartsWith("1 photo holds the coordinates", StringComparison.Ordinal));
        Assert.True(window.StartButton.IsEnabled);

        // several pictures: the photo data of all of them in one file
        var allData = Path.Combine(_fx.Root, "all-data.json");
        window.AskExportPath = _ => Task.FromResult<string?>(allData);
        var exportAll = window.GetLogicalDescendants().OfType<Button>().Single(b => Nc.TextOf(b) == "Export all…");
        Assert.True(exportAll.IsVisible);
        exportAll.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntilAsync(() => IsWritten(allData));
        using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(allData)))
        {
            Assert.Equal(3, json.RootElement.GetArrayLength());
        }

        // a chip: Original
        var original = window.GetLogicalDescendants().OfType<ToggleButton>().First(b => b.Content is StackPanel p && p.Children.OfType<TextBlock>().Any(t => t.Text == "Original"));
        original.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.Equal(PictureResize.None, window.Options.Resize);

        // an empty suffix next to the original: Start waits, the note says why
        var suffix = window.GetLogicalDescendants().OfType<TextBox>().Single(t => t.Text == "_edited");
        suffix.Text = string.Empty;
        await SettleAsync();
        Assert.False(window.StartButton.IsEnabled);
        Assert.Contains("Write a suffix, or the originals are written over.", Texts());
        suffix.Text = "_web";
        await SettleAsync();
        Assert.True(window.StartButton.IsEnabled);

        // × takes a picture out of the list
        Assert.Equal(3, window.Items.Count);
        var remove = window.GetLogicalDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "Take out of the list");
        remove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.Equal(2, window.Items.Count);

        // the arrow keys go through the pictures, Space shows the picture before
        var first = window.Current;
        window.Focus();
        host.KeyPressQwerty(Avalonia.Input.PhysicalKey.ArrowRight, Avalonia.Input.RawInputModifiers.None);
        await SettleAsync();
        Assert.NotSame(first, window.Current);
        host.KeyPressQwerty(Avalonia.Input.PhysicalKey.Space, Avalonia.Input.RawInputModifiers.None);
        await SettleAsync();
        Assert.DoesNotContain("→", window.DimsText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_window_takes_any_angle_and_shows_the_photo_data()
    {
        var folder = Path.Combine(_fx.Root, "angle");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "gps.jpg"), PhotoMapTests.PhotoAt(41.0256, 28.9741));
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var entries = await registry.Resolve(VfsPath.Local(folder)).ListAsync(VfsPath.Local(folder), CancellationToken.None);
        var window = new PictureToolView(new PictureToolRequest(entries, 0, new PictureOptions { Resize = PictureResize.None, Output = PictureOutput.SameFolder }, null, registry));
        var host = Host(window);
        await window.PicturesRead;
        await SettleAsync();
        string[] Texts() => [.. window.GetLogicalDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty)];

        // the photo data of the picture on the stage
        Assert.Contains("41.02560, 28.97410", Texts());
        var all = window.GetLogicalDescendants().OfType<Expander>().Single();
        Assert.StartsWith("All data (", all.Header as string, StringComparison.Ordinal);
        all.IsExpanded = true;
        await SettleAsync();
        Assert.Contains(window.GetLogicalDescendants().OfType<SelectableTextBlock>(), t => !string.IsNullOrEmpty(t.Text));

        // any angle: the box shows up, a typed angle is used, one out of range stops Save
        var angle = window.GetLogicalDescendants().OfType<TextBox>().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == "Angle");
        Assert.False(angle.IsEffectivelyVisible);
        var any = window.GetLogicalDescendants().OfType<ToggleButton>().Single(b => ToolTip.GetTip(b) as string == "Any angle");
        any.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.Equal(PictureRotation.Custom, window.Options.Rotation);
        Assert.True(angle.IsEffectivelyVisible);
        angle.Text = "-7.5";
        await SettleAsync();
        Assert.Equal(-7.5, window.Options.Angle, 6);
        Assert.Contains(Texts(), t => t.StartsWith("All -7", StringComparison.Ordinal));
        Assert.True(window.StartButton.IsEnabled);
        angle.Text = "500";
        await SettleAsync();
        Assert.False(window.StartButton.IsEnabled);
        Assert.Contains("Enter an angle from -360° to 360°.", Texts());
        angle.Text = "12";
        await SettleAsync();
        Assert.True(window.StartButton.IsEnabled);

        // the photo data changed in the new pictures: the fields go into the options, a wrong shift stops Save
        TextBox Field(string name) => window.GetLogicalDescendants().OfType<TextBox>().Single(t => Avalonia.Automation.AutomationProperties.GetName(t) == name);
        Field("Author").Text = "Ayşe";
        Field("Shift the date taken").Text = "-1:30";
        await SettleAsync();
        Assert.Equal("Ayşe", window.Options.Author);
        Assert.Equal(-90, window.Options.DateShiftMinutes);
        Assert.Contains("The photo data will be changed", Texts());
        Field("Shift the date taken").Text = "1:99";
        await SettleAsync();
        Assert.False(window.StartButton.IsEnabled);
        Field("Shift the date taken").Text = string.Empty;
        await SettleAsync();
        Assert.True(window.StartButton.IsEnabled);

        // the photo data copied as text and exported as text, CSV and JSON
        string? copied = null;
        window.CopyText = text =>
        {
            copied = text;
            return Task.CompletedTask;
        };
        Button ButtonOf(string text) => window.GetLogicalDescendants().OfType<Button>().Single(b => Nc.TextOf(b) == text);
        ButtonOf("Copy").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.Contains("Location: 41.02560, 28.97410", copied, StringComparison.Ordinal);
        Assert.Contains("[GPS]", copied, StringComparison.Ordinal);
        Assert.False(ButtonOf("Export all…").IsVisible); // one picture: no "all"
        foreach (var extension in new[] { "csv", "json", "txt" })
        {
            var target = Path.Combine(_fx.Root, "data." + extension);
            string? suggested = null;
            window.AskExportPath = name =>
            {
                suggested = name;
                return Task.FromResult<string?>(target);
            };
            ButtonOf("Export…").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await WaitUntilAsync(() => IsWritten(target));
            Assert.Equal("gps-data.txt", suggested);
            var written = File.ReadAllText(target);
            switch (extension)
            {
                case "csv":
                    Assert.StartsWith("File,Group,Name,Value", written, StringComparison.Ordinal);
                    Assert.Contains("gps.jpg,GPS,", written, StringComparison.Ordinal);
                    break;
                case "json":
                    using (var json = System.Text.Json.JsonDocument.Parse(written))
                    {
                        var first = json.RootElement[0];
                        Assert.Equal("gps.jpg", first.GetProperty("file").GetString());
                        Assert.Equal("41.02560, 28.97410", first.GetProperty("summary").GetProperty("Location").GetString());
                        Assert.True(first.GetProperty("tags").TryGetProperty("GPS", out _));
                    }
                    break;
                default:
                    Assert.Contains("Location: 41.02560, 28.97410", written, StringComparison.Ordinal);
                    break;
            }
        }
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            host.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "picture-tool-angle-data.png"));
            all.IsExpanded = false;
            await SettleAsync();
            var cards = window.GetLogicalDescendants().OfType<ScrollViewer>().First(v => v.Content is StackPanel p && p.Children.Count > 3);
            cards.Offset = new Avalonia.Vector(0, cards.Extent.Height);
            await SettleAsync();
            host.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "picture-tool-data-edit.png"));
        }
        host.Close();
    }

    [AvaloniaFact]
    public async Task Multi_rename_names_photos_by_the_date_taken()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("IMG_1.jpg"), Photo(taken: new DateTime(2019, 7, 1, 9, 8, 7)));
        await vm.Left.RefreshAsync();
        var entries = vm.Left.Items.Where(i => i.FullName is "IMG_1.jpg" or "a.txt").Select(i => i.Entry!).ToList();
        var window = _fx.Track(new MultiRenameWindow(entries, vm.Tools, () => Task.CompletedTask));
        window.Show();
        await SettleAsync();
        window.Apply(new MultiRenameOptions { NameMask = "[YMD]_[hms]", DateSource = RenameDateSource.Taken });
        await window.DatesRead;
        await SettleAsync();
        var a = File.GetLastWriteTime(_fx.L("a.txt"));
        Assert.Equal("20190701_090807.jpg", window.Plan.Single(p => p.Source.Name == "IMG_1.jpg").NewName);
        Assert.Equal(a.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".txt", window.Plan.Single(p => p.Source.Name == "a.txt").NewName);
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "1 of 2 files have a date taken; the others use their last change.");
        Assert.Equal(RenameDateSource.Taken, window.Options.DateSource);
    }

    /// <summary>The file is there and its writer has closed it (on Windows a file being written cannot be read).</summary>
    private static bool IsWritten(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
