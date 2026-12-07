using NextCommander.Core.Imaging;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The picture tool's sizes, names, presets and checks, and renaming by the date taken (user's request, 6 December 2026).</summary>
public sealed class PictureOptionsTests
{
    [Fact]
    public void Sizes_keep_the_proportions_and_do_not_enlarge_unless_asked()
    {
        var longest = new PictureOptions { Resize = PictureResize.LongestSide, Pixels = 1000 };
        Assert.Equal((1000, 750, false), longest.TargetSize(4000, 3000));
        Assert.Equal((750, 1000, false), longest.TargetSize(3000, 4000));
        Assert.Equal((800, 600, true), longest.TargetSize(800, 600)); // smaller: kept, and said so
        longest.Enlarge = true;
        Assert.Equal((1000, 750, false), longest.TargetSize(800, 600));

        Assert.Equal((1333, 1000, false), new PictureOptions { Resize = PictureResize.ShortestSide, Pixels = 1000 }.TargetSize(4000, 3000));
        Assert.Equal((1000, 750, false), new PictureOptions { Resize = PictureResize.Width, Pixels = 1000 }.TargetSize(4000, 3000));
        Assert.Equal((1333, 1000, false), new PictureOptions { Resize = PictureResize.Height, Pixels = 1000 }.TargetSize(4000, 3000));
        Assert.Equal((1440, 1080, false), new PictureOptions { Resize = PictureResize.Fit, BoxWidth = 1920, BoxHeight = 1080 }.TargetSize(4000, 3000));
        Assert.Equal((2000, 1500, false), new PictureOptions { Resize = PictureResize.Percent, Percent = 50 }.TargetSize(4000, 3000));
        Assert.Equal((4000, 3000, false), new PictureOptions { Resize = PictureResize.None }.TargetSize(4000, 3000));

        // the camera's orientation and the turn swap the sides
        var o = new PictureOptions { AutoOrient = true, Rotation = PictureRotation.None };
        Assert.Equal((3024, 4032), o.Upright(4032, 3024, sideways: true));
        o.Rotation = PictureRotation.Left;
        Assert.Equal((4032, 3024), o.Upright(4032, 3024, sideways: true));
        o.AutoOrient = false;
        Assert.Equal((3024, 4032), o.Upright(4032, 3024, sideways: true));
    }

    [Fact]
    public void Any_angle_turns_within_the_box_or_cut_to_the_largest_rectangle()
    {
        // right angles stay exact
        Assert.Equal((300, 400), PictureOptions.AngleSize(400, 300, 90, crop: true));
        Assert.Equal((300, 400), PictureOptions.AngleSize(400, 300, -270, crop: false));
        Assert.Equal((400, 300), PictureOptions.AngleSize(400, 300, 360, crop: false));
        Assert.Equal(355, PictureOptions.Normalize(-5), 6);
        Assert.True(PictureOptions.IsRightAngle(-180));

        // the box around a 400 × 300 picture turned 30°: 400 cos + 300 sin, 400 sin + 300 cos
        Assert.Equal((497, 460), PictureOptions.AngleSize(400, 300, 30, crop: false));
        // the largest upright rectangle inside it is smaller than the picture and fits in the box
        var (w, h) = PictureOptions.AngleSize(400, 300, 5, crop: true);
        Assert.InRange(w, 340, 399);
        Assert.InRange(h, 240, 299);
        // a few degrees one way or the other: the same size
        Assert.Equal(PictureOptions.AngleSize(400, 300, 5, crop: true), PictureOptions.AngleSize(400, 300, -5, crop: true));

        var o = new PictureOptions { Rotation = PictureRotation.Custom, Angle = 30, CropAngle = false, AutoOrient = false };
        Assert.Equal((497, 460), o.Upright(400, 300, sideways: false));
        Assert.Equal(30, o.TurnDegrees, 6);
        Assert.Null(o.Problem);
        o.Angle = 400;
        Assert.Equal("Enter an angle from -360° to 360°.", o.Problem);
        o.Angle = double.NaN;
        Assert.NotNull(o.AngleProblem);
        o.Rotation = PictureRotation.None;
        Assert.Null(o.AngleProblem); // only a typed angle is checked
    }

    [Fact]
    public void Date_shifts_are_read_as_hours_minutes_and_days()
    {
        Assert.Equal(0, PictureOptions.ParseShift(""));
        Assert.Equal(120, PictureOptions.ParseShift("+2"));
        Assert.Equal(120, PictureOptions.ParseShift("2"));
        Assert.Equal(-90, PictureOptions.ParseShift("-1:30"));
        Assert.Equal(-45, PictureOptions.ParseShift("−0:45")); // the minus sign of some keyboards
        Assert.Equal((24 * 60) + 120, PictureOptions.ParseShift("+1d 2:00"));
        Assert.Null(PictureOptions.ParseShift("1:75"));
        Assert.Null(PictureOptions.ParseShift("abc"));
        Assert.Null(PictureOptions.ParseShift("+99999"));
        foreach (var minutes in new[] { 120, -90, 1500, -45 })
        {
            Assert.Equal(minutes, PictureOptions.ParseShift(PictureOptions.ShiftText(minutes)));
        }

        var o = new PictureOptions();
        Assert.False(o.ChangesData);
        o.Author = "  ";
        Assert.False(o.ChangesData);
        o.DateShiftMinutes = PictureOptions.InvalidShift;
        Assert.False(o.ChangesData);
        Assert.NotNull(o.Problem);
        o.DateShiftMinutes = 60;
        Assert.True(o.ChangesData);
        Assert.Null(o.Problem);
    }

    [Fact]
    public void Presets_set_the_longest_side_and_others_are_custom()
    {
        var o = new PictureOptions();
        Assert.Equal("fhd", o.PresetKey);
        o.UsePreset("4k");
        Assert.Equal((PictureResize.LongestSide, 3840, "4k"), (o.Resize, o.Pixels, o.PresetKey));
        o.UsePreset("orig");
        Assert.Equal((PictureResize.None, "orig"), (o.Resize, o.PresetKey));
        o.Resize = PictureResize.Width;
        Assert.Equal("custom", o.PresetKey);
        o.Resize = PictureResize.LongestSide;
        o.Pixels = 1500;
        Assert.Equal("custom", o.PresetKey);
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
        Assert.True(keep.IsLossy("jpg"));
        Assert.False(keep.IsLossy("png"));
    }

    [Fact]
    public void Problems_stop_the_start()
    {
        Assert.Null(new PictureOptions().Problem);
        Assert.NotNull(new PictureOptions { Resize = PictureResize.LongestSide, Pixels = 8 }.Problem);
        Assert.NotNull(new PictureOptions { Resize = PictureResize.Percent, Percent = 500 }.Problem);
        Assert.NotNull(new PictureOptions { Resize = PictureResize.Fit, BoxWidth = 1920, BoxHeight = 0 }.Problem);
        Assert.Null(new PictureOptions { Resize = PictureResize.None, Pixels = 0 }.Problem); // Original: no size to check
        Assert.NotNull(new PictureOptions { Output = PictureOutput.SameFolder, Suffix = string.Empty }.Problem);
        Assert.NotNull(new PictureOptions { Output = PictureOutput.SameFolder, Suffix = "a/b" }.Problem);
        Assert.Null(new PictureOptions { Output = PictureOutput.OtherPanel, Suffix = string.Empty }.Problem);
    }

    [Fact]
    public void The_estimate_follows_the_size_the_format_and_the_quality()
    {
        var o = new PictureOptions { Format = PictureFormat.Jpeg, Quality = 85 };
        var full = o.EstimateBytes("jpg", 5_000_000, 4032, 3024, 4032, 3024);
        var half = o.EstimateBytes("jpg", 5_000_000, 4032, 3024, 2016, 1512);
        Assert.InRange(half, full / 5, full / 3); // a quarter of the pixels
        o.Quality = 60;
        Assert.True(o.EstimateBytes("jpg", 5_000_000, 4032, 3024, 2016, 1512) < half);
        Assert.True(o.EstimateBytes("jpg", 100_000, 4032, 3024, 4032, 3024) <= 100_000); // the same format: never more than the original
        o.Format = PictureFormat.Webp;
        o.Quality = 85;
        Assert.True(o.EstimateBytes("jpg", 5_000_000, 4032, 3024, 2016, 1512) < half);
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
