using Avalonia.Headless.XUnit;

namespace NextCommander.App.Tests;

/// <summary>The assistant's panel is widened and narrowed at its left edge, and keeps its width (user's request, 12 December 2026).</summary>
public sealed class AssistantResizeTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task The_panel_is_dragged_wider_and_keeps_its_width()
    {
        _fx.Configure = s =>
        {
            s.AiEnabled = true;
            s.AiAssistantEnabled = true;
            s.AiAssistantWidth = 420;
        };
        var (w, vm) = await _fx.OpenAsync();
        vm.AssistantOpen = true;
        await UiFixture.SettleAsync(2);
        Assert.NotNull(w.Assistant);
        Assert.Equal(420, w.AssistantPanelWidth);

        w.DragAssistantEdge(-100); // the edge dragged to the left
        await UiFixture.SettleAsync(2);
        Assert.Equal(520, w.AssistantPanelWidth);
        Assert.Equal(520, vm.Settings.AiAssistantWidth);

        w.DragAssistantEdge(1000); // never narrower than its least
        Assert.Equal(300, w.AssistantPanelWidth);
    }
}
