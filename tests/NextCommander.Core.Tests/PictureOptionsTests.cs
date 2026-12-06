using NextCommander.Core.Imaging;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The picture tool's sizes and names, and renaming by the date taken (user's request, 6 December 2026).</summary>
public sealed class PictureOptionsTests
{
    [Fact]
    public void Sizes_keep_the_proportions_and_do_not_enlarge_unless_asked()
    {
        var longest = new PictureOptions { Resize = PictureResize.LongestSide, LongestSide = 1000 };
        Assert.Equal((1000, 750), longest.TargetSize(4000, 3000));
        Assert.Equal((750, 1000), longest.TargetSize(3000, 4000));
        Assert.Equal((800, 600), longest.TargetSize(800, 600)); // smaller: kept
        longest.Enlarge = true;
        Assert.Equal((1000, 750), longest.TargetSize(800, 600));

        var fit = new PictureOptions { Resize = PictureResize.Fit, Width = 1920, Height = 1080 };
        Assert.Equal((1440, 1080), fit.TargetSize(4000, 3000));
        Assert.Equal((1920, 480), fit.TargetSize(8000, 2000));
        Assert.Equal((2000, 1500), new PictureOptions { Resize = PictureResize.Percent, Percent = 50 }.TargetSize(4000, 3000));
        Assert.Equal((4000, 3000), new PictureOptions { Resize = PictureResize.None }.TargetSize(4000, 3000));
        Assert.Equal((1, 1), new PictureOptions { Resize = PictureResize.Percent, Percent = 1 }.TargetSize(10, 10));
    }

    [Fact]
    public void Names_follow_the_format_and_the_output()
    {
        var keep = new PictureOptions { Format = PictureFormat.Keep, Output = PictureOutput.OtherPanel };
        Assert.Equal("IMG_1.JPG", keep.TargetName("IMG_1.JPG")); // the spelling of the extension stays
        Assert.Equal("anim.png", keep.TargetName("anim.gif")); // GIF / BMP are written as PNG
        Assert.Equal("scan.png", keep.TargetName("scan.bmp"));

        var webp = new PictureOptions { Format = PictureFormat.Webp, Output = PictureOutput.SameFolder, Suffix = "_small" };
        Assert.Equal("IMG_1_small.webp", webp.TargetName("IMG_1.JPG"));
        Assert.Equal("photo.jpeg", new PictureOptions { Format = PictureFormat.Jpeg, Output = PictureOutput.Replace }.TargetName("photo.jpeg"));
        Assert.Equal("photo.jpg", new PictureOptions { Format = PictureFormat.Jpeg, Output = PictureOutput.Replace }.TargetName("photo.png"));

        Assert.True(new PictureOptions { Resize = PictureResize.None, AutoOrient = true }.ChangesSomething);
        Assert.False(new PictureOptions { Resize = PictureResize.None, AutoOrient = false }.ChangesSomething);
    }

    [Fact]
    public void The_date_placeholders_can_show_the_date_taken()
    {
        var taken = new DateTime(2019, 7, 1, 9, 8, 7);
        VfsEntry Entry(string name) => new()
        {
            Name = name,
            Path = VfsPath.Create("mem", "", "/x/" + name),
            LastWriteTime = new DateTime(2024, 3, 9, 14, 5, 7),
        };
        var options = new MultiRenameOptions
        {
            NameMask = "[YMD]_[hms]",
            DateSource = RenameDateSource.Taken,
            TakenDate = e => e.Name == "with.jpg" ? taken : null,
        };
        var plan = MultiRename.Plan([Entry("with.jpg"), Entry("without.jpg")], options);
        Assert.Equal("20190701_090807.jpg", plan[0].NewName);
        Assert.Equal("20240309_140507.jpg", plan[1].NewName); // no date taken: the last change

        options.DateSource = RenameDateSource.Modified;
        Assert.Equal("20240309_140507.jpg", MultiRename.Plan([Entry("with.jpg")], options)[0].NewName);

        // kept in a preset without the reader
        var json = System.Text.Json.JsonSerializer.Serialize(options);
        Assert.DoesNotContain("TakenDate", json, StringComparison.Ordinal);
    }
}
