using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

public sealed class ClipboardHistoryTests
{
    private static readonly DateTime s_now = new(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_latest_comes_first_the_same_content_once_and_the_list_is_cut()
    {
        var history = new List<ClipboardHistoryEntry>();
        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForText("one", s_now), 3);
        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForFiles(["/a", "/b"], cut: false, s_now), 3);
        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForFiles(["/a", "/b"], cut: true, s_now), 3); // cut is another entry
        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForText("one", s_now), 3);
        Assert.Equal(["one", "/a", "/a"], history.Select(e => e.Items[0]));
        Assert.True(history[1].Cut);

        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForText("two", s_now), 3);
        Assert.Equal(3, history.Count);
        Assert.Equal("two", history[0].Text);

        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForText(string.Empty, s_now), 3); // nothing to keep
        Assert.Equal("two", history[0].Text);

        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForText("two", s_now), 0); // none kept: taken out
        Assert.DoesNotContain(history, e => e.Text == "two");
    }

    [Fact]
    public void Long_texts_are_cut_and_entries_round_trip_through_the_settings()
    {
        var history = new List<ClipboardHistoryEntry>();
        ClipboardHistory.Add(history, ClipboardHistoryEntry.ForText(new string('x', ClipboardHistory.MaxTextLength + 10), s_now), 5);
        Assert.Equal(ClipboardHistory.MaxTextLength, history[0].Text.Length);

        var settings = new AppSettings { ClipboardHistory = [ClipboardHistoryEntry.ForFiles(["/x/y"], cut: true, s_now)] };
        var json = System.Text.Json.JsonSerializer.Serialize(settings, SettingsStore.JsonOptions);
        Assert.DoesNotContain("\"Text\"", json, StringComparison.Ordinal);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.JsonOptions)!;
        Assert.Equal(["/x/y"], back.ClipboardHistory[0].Items);
        Assert.True(back.ClipboardHistory[0].Cut);
        Assert.Equal(s_now, back.ClipboardHistory[0].Time);
    }
    [Fact]
    public void Concealed_copies_are_told_by_their_formats()
    {
        Assert.False(ClipboardPrivacy.IsConcealed(["Text", "UnicodeText"]));
        Assert.True(ClipboardPrivacy.IsConcealed(["public.utf8-plain-text", "org.nspasteboard.ConcealedType"]));
        Assert.True(ClipboardPrivacy.IsConcealed(["text/plain", "x-kde-passwordManagerHint"]));
        Assert.True(ClipboardPrivacy.IsConcealed(["ExcludeClipboardContentFromMonitorProcessing"]));
        Assert.True(ClipboardPrivacy.IsConcealed(["Text", ClipboardPrivacy.WindowsHistoryFormat], [0, 0, 0, 0]));
        Assert.False(ClipboardPrivacy.IsConcealed(["Text", ClipboardPrivacy.WindowsHistoryFormat], [1, 0, 0, 0]));
    }
}
