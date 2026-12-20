using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Config;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The configuration's reset buttons, Changed settings and Recently changed with undo.</summary>
[Collection("Appearance")]
public sealed class SettingsChangesTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static CheckBox Box(Window window, string text) =>
        window.GetLogicalDescendants().OfType<CheckBox>().First(c => Equals(c.Content, text));

    private static IEnumerable<Button> ResetButtons(Window window) =>
        window.GetLogicalDescendants().OfType<Button>().Where(b => b.Classes.Contains(SettingsView.ResetButtonClass) && b.IsVisible);

    [AvaloniaFact]
    public async Task A_change_is_listed_reset_recorded_and_undone()
    {
        var settings = new AppSettings();
        var applied = 0;
        var window = _fx.Track(new SettingsWindow(settings, () => applied++, []));
        window.Show();
        var view = window.View;
        window.SelectPage("Operation/Copy and delete");
        await SettleAsync(3);
        Assert.Empty(ResetButtons(window));
        await SettleAsync(30); // the pages looked at in the background
        var before = view.ChangedCount;

        // a changed row gets its reset button; Changed settings lists it with its value and default (and counts it)
        Box(window, "Verify after copying").IsChecked = true;
        await SettleAsync();
        Assert.Single(ResetButtons(window));
        Assert.Equal(before + 1, view.ChangedCount);
        view.ShowChanges();
        await SettleAsync(3);
        Assert.True(view.IsShowingChanges);
        Assert.Equal("Changed settings", view.PageTitle);
        var changed = Assert.Single(view.ChangedSettings, c => c.Label == "Verify after copying");
        Assert.Equal(("On", "Off"), (changed.Current, changed.Default));

        // its reset button there puts the default into the copy
        ResetButtons(window).First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.DoesNotContain(view.ChangedSettings, c => c.Label == "Verify after copying");
        Assert.False(settings.VerifyCopy);
        Assert.Equal(before, view.ChangedCount);

        // changed on its page again and applied: recorded with the values before and after
        window.SelectPage("Operation/Copy and delete");
        await SettleAsync(3);
        Assert.False(view.IsShowingChanges);
        Assert.False(Box(window, "Verify after copying").IsChecked);
        Box(window, "Verify after copying").IsChecked = true;
        await SettleAsync();
        window.Apply();
        Assert.True(settings.VerifyCopy);
        Assert.Equal(1, applied);
        var record = Assert.Single(view.RecentChanges);
        Assert.Equal(("Operation/Copy and delete", "Verify after copying", "Off", "On"), (record.Page, record.Label, record.OldText, record.NewText));

        // undone from the view: the old value in the copy, Apply writes it (and records that too)
        view.ShowChanges();
        await SettleAsync(3);
        var undo = window.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Undo this change"));
        undo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.True(window.IsDirty);
        Assert.DoesNotContain(view.ChangedSettings, c => c.Label == "Verify after copying");
        window.Apply();
        Assert.False(settings.VerifyCopy);
        Assert.Equal(2, view.RecentChanges.Count);
        Assert.Equal(("On", "Off"), (view.RecentChanges[0].OldText, view.RecentChanges[0].NewText));
    }

    [AvaloniaFact]
    public async Task Reset_page_asks_inline_first()
    {
        var settings = new AppSettings { VerifyCopy = true };
        var window = _fx.Track(new SettingsWindow(settings, () => { }, []));
        window.Show();
        window.SelectPage("Operation/Copy and delete");
        await SettleAsync(3);
        Assert.Contains("Verify after copying", window.ChangedLabels);
        var reset = window.GetLogicalDescendants().OfType<Button>().First(b => Equals(b.Content, "Reset page") && !b.Classes.Contains("danger"));
        reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        // nothing reset yet: the question is shown
        Assert.True(Box(window, "Verify after copying").IsChecked);
        var yes = window.GetLogicalDescendants().OfType<Button>().First(b => b.Classes.Contains("danger"));
        yes.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await SettleAsync(3);
        Assert.Empty(window.ChangedLabels);
        Assert.False(Box(window, "Verify after copying").IsChecked);
    }

    [Fact]
    public void Values_are_described_and_restored()
    {
        var changed = new AppSettings { VerifyCopy = true, FolderHistoryLength = 5 };
        var json = SettingValues.ToJson(changed);
        var differences = SettingValues.Differences(SettingValues.Defaults(), json);
        Assert.Equal(2, differences.Count);
        var restored = SettingValues.Restore(SettingValues.ChangedFromDefault(json));
        Assert.True(restored.VerifyCopy);
        Assert.Equal(5, restored.FolderHistoryLength);
        Assert.Equal("(empty)", SettingValues.Describe(new System.Text.Json.Nodes.JsonArray()));

        var list = new List<SettingChangeRecord>();
        for (var i = 0; i < 40; i++)
        {
            SettingValues.AddRecent(list, new SettingChangeRecord { Label = i.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }
        Assert.Equal(SettingValues.MaxRecent, list.Count);
        Assert.Equal("39", list[0].Label);
    }
}
