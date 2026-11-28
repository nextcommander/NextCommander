using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Every window has the program's icon (user's report, 28 November 2026: the taskbar showed its default one).</summary>
public sealed class AppIconTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Every_window_gets_the_programs_icon()
    {
        var plain = _fx.Track(new Window());
        var tool = _fx.Track(new Views.Dialogs.ShareLinkDialog(new Views.Dialogs.ShareLinkRequest([], false, false, 0, TimeSpan.FromHours(1),
            (_, _) => Task.FromResult(new Views.Dialogs.ShareLinkOutcome([], [])), _ => Task.CompletedTask)));
        plain.Show();
        tool.Show();
        await SettleAsync();
        Assert.NotNull(plain.Icon);
        Assert.NotNull(tool.Icon); // a subclass of Window too
        Assert.NotNull(App.LoadAppIcon());
    }
}
