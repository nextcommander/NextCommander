using System.Globalization;
using NextCommander.Core.Text;

namespace NextCommander.Core.Tests;

/// <summary>
/// Old files without a BOM on a system whose language and region differ (user's request, 6 December 2026): en_TR on a
/// Mac read them as 1252, so ş, ğ and ı came out wrong; the region's code page is used when the language gives the
/// Western one.
/// </summary>
public sealed class RegionalCodePageTests
{
    private static int Ansi(string culture) => EncodingDetector.RegionalCodePage(new CultureInfo(culture), t => t.ANSICodePage);

    private static int Oem(string culture) => EncodingDetector.RegionalCodePage(new CultureInfo(culture), t => t.OEMCodePage);

    [Fact]
    public void A_western_language_on_another_region_takes_the_region_code_page()
    {
        Assert.Equal(1254, Ansi("en-TR"));
        Assert.Equal(857, Oem("en-TR"));
        Assert.Equal(1254, Ansi("de-TR"));
        Assert.Equal(1253, Ansi("en-GR"));
        Assert.Equal(1251, Ansi("en-RU"));
    }

    [Fact]
    public void The_language_code_page_stays_otherwise()
    {
        Assert.Equal(1254, Ansi("tr-TR"));
        Assert.Equal(1251, Ansi("ru-RU"));
        Assert.Equal(1252, Ansi("en-US"));
        Assert.Equal(1252, Ansi("en-GB"));
        Assert.Equal(1252, Ansi("de-DE"));
        Assert.Equal(1252, Ansi("fr-CH")); // the region's languages are all Western
        Assert.Equal(1252, Ansi("en")); // a language without a region
        Assert.Equal(1252, EncodingDetector.RegionalCodePage(CultureInfo.InvariantCulture, t => t.ANSICodePage));
    }

    [Fact]
    public void The_ansi_choice_of_the_encoding_menus_is_the_real_code_page()
    {
        // it was built before the legacy code pages were registered: Latin-1 instead of 1254 on a Turkish system
        var ansi = EncodingDetector.Choices.Single(c => c.Name.StartsWith("ANSI", StringComparison.Ordinal));
        Assert.Equal(EncodingDetector.Ansi.CodePage, ansi.Encoding.CodePage);
        Assert.NotNull(EncodingDetector.Get(1254));
    }

    [Fact]
    public async Task Search_reads_old_turkish_files_on_an_english_system_in_turkey()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("en-TR");
        try
        {
            EncodingDetector.EnsureCodePages();
            if (!OperatingSystem.IsWindows()) // Windows takes its own system code page
            {
                Assert.Equal(1254, EncodingDetector.Ansi.CodePage);
            }
            var bytes = System.Text.Encoding.GetEncoding(1254).GetBytes("çağrı şurada");
            Assert.Equal(1254, EncodingDetector.RegionalCodePage(CultureInfo.CurrentCulture, t => t.ANSICodePage));
            Assert.Equal("çağrı şurada", System.Text.Encoding.GetEncoding(EncodingDetector.RegionalCodePage(CultureInfo.CurrentCulture, t => t.ANSICodePage)).GetString(bytes));
            await Task.CompletedTask;
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
