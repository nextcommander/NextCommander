using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.VisualTree;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Every check box is drawn as a switch (the user's request, 2 December 2026).</summary>
[Collection("Appearance")]
public sealed class SwitchLookTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task A_check_box_is_a_switch_with_its_text_beside_it()
    {
        var (w, _) = await _fx.OpenAsync();
        var off = new CheckBox { Content = "Show hidden files" };
        var on = new CheckBox { Content = "Delete to Recycle Bin", IsChecked = true };
        var mixed = new CheckBox { Content = "Read-only", IsThreeState = true, IsChecked = null };
        var bare = new CheckBox { IsChecked = true };
        var window = _fx.Track(new Window
        {
            Width = 360,
            Height = 200,
            Content = new StackPanel { Margin = new Thickness(16), Spacing = 8, Children = { off, on, mixed, bare } },
        });
        window.Show();
        await SettleAsync(4);

        foreach (var box in new[] { off, on, mixed, bare })
        {
            var track = box.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "SwitchTrack");
            Assert.Equal((40d, 20d), (track.Bounds.Width, track.Bounds.Height));
        }
        double KnobX(CheckBox box)
        {
            var knob = box.GetVisualDescendants().OfType<Ellipse>().Single(e => e.Name == "SwitchKnob");
            return knob.TranslatePoint(default, box)!.Value.X;
        }
        Assert.True(KnobX(on) > KnobX(mixed) && KnobX(mixed) > KnobX(off), $"{KnobX(off)} {KnobX(mixed)} {KnobX(on)}");
        // the text to the right of the track; a box without text has none
        var text = off.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter");
        Assert.True(text.IsVisible && text.TranslatePoint(default, off)!.Value.X >= 40);
        Assert.False(bare.GetVisualDescendants().OfType<ContentPresenter>().Single(p => p.Name == "PART_ContentPresenter").IsVisible);

        // clicking turns it on and off as before
        off.IsChecked = !off.IsChecked;
        await SettleAsync();
        Assert.True(off.IsChecked);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            window.CaptureRenderedFrame()!.SavePng(System.IO.Path.Combine(dir, "switches.png"));
            w.CaptureRenderedFrame()!.SavePng(System.IO.Path.Combine(dir, "switches-main.png"));
        }
    }
}
