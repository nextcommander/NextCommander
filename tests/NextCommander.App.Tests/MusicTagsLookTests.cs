using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.Views;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;
using NextCommander.Tests.Shared;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The music tag editor in Turkish (user's report, 20 December 2026: the window was not translated).</summary>
[Collection("Appearance")]
public sealed class MusicTagsLookTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MainWindow.MusicTagsOpened = null;
        UiLocalization.Untranslated = null;
        Localizer.Current = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task It_is_translated_in_turkish()
    {
        File.WriteAllBytes(_fx.L("01 - Queen - Innuendo.mp3"), TestSongs.Mp3("Innuendo", "Queen", "Innuendo", "1"));
        File.WriteAllBytes(_fx.L("02 - Queen - Headlong.mp3"), TestSongs.Mp3("Headlong", "Queen", "Innuendo", "2"));
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        UiLocalization.Install();
        var turkish = UiLocalization.Read("tr")!;
        Localizer.Current = turkish;
        UiLocalization.Untranslated = t => missing.Add(t);

        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        vm.Left.MarkNames(["01 - Queen - Innuendo.mp3", "02 - Queen - Headlong.mp3"]);
        MusicTagsWindow? window = null;
        MainWindow.MusicTagsOpened = w => window = w;
        await vm.ExecuteAsync("nc_EditMusicTags");
        Assert.NotNull(window);
        window.Show(); // the hook hands the window over without showing it
        await window.Loading;
        window.Select(0, 1);
        await SettleAsync(4);
        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        if (shots is { Length: > 0 })
        {
            Directory.CreateDirectory(shots);
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)!.SavePng(Path.Combine(shots, "music-tags-tr.png"));
            foreach (var scroll in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(window).OfType<Avalonia.Controls.ScrollViewer>())
            {
                scroll.ScrollToEnd();
            }
            await SettleAsync(4);
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)!.SavePng(Path.Combine(shots, "music-tags-tr-end.png"));
        }
        var texts = Texts(window).ToList();
        UiLocalization.Untranslated = null;
        window.Close();

        var english = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Languages", "en.json")))!;
        var kept = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Languages", "tr.json")))!
            .Where(p => english.TryGetValue(p.Key, out var en) && en == p.Value).Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        var words = missing.Where(t => t.Count(char.IsLetter) > 1 && !t.Contains("Queen", StringComparison.Ordinal) && !t.Contains("Innuendo", StringComparison.Ordinal)
            && !t.Contains("Headlong", StringComparison.Ordinal) && !turkish.IsTranslation(t) && !kept.Contains(t)).ToList();
        Assert.True(words.Count == 0, "Not translated:\n" + string.Join("\n", words));
        Assert.Contains("Müzik etiketlerini düzenle", texts);
        Assert.Contains("Albüm sanatçısı", texts);
        Assert.DoesNotContain("Album artist", texts);
        Assert.DoesNotContain("Number the tracks", texts);
    }

    private static IEnumerable<string> Texts(Avalonia.Visual root)
    {
        foreach (var v in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root))
        {
            if (v is Avalonia.Controls.TextBlock { Text: { Length: > 0 } t })
            {
                yield return t;
            }
        }
    }
}
