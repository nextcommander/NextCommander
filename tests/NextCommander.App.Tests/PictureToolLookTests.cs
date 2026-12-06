using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Imaging;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The picture tool after the user's template, in Turkish and the dark theme: every text shown is translated (FM_SCREENSHOT_DIR: pictures).</summary>
[Collection("Appearance")]
public sealed class PictureToolLookTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        Localizer.Current = null;
        UiLocalization.Untranslated = null;
        App.ApplyColorTheme(null);
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task The_window_is_translated_in_both_themes()
    {
        var folder = Path.Combine(_fx.Root, "Tatil");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "20260826_111402.jpg"), PictureToolTests.Photo(width: 400, height: 300, orientation: 6));
        File.WriteAllBytes(Path.Combine(folder, "kapadokya.jpg"), PhotoMapTests.PhotoAt(38.64, 34.83));
        File.WriteAllBytes(Path.Combine(folder, "logo.png"), PictureToolTests.Photo(format: SkiaSharp.SKEncodedImageFormat.Png));
        Directory.CreateDirectory(Path.Combine(_fx.Root, "other"));
        File.WriteAllBytes(Path.Combine(_fx.Root, "other", "logo.png"), [1]);
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var entries = await registry.Resolve(VfsPath.Local(folder)).ListAsync(VfsPath.Local(folder), CancellationToken.None);

        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        UiLocalization.Install();
        var turkish = UiLocalization.Read("tr")!;
        foreach (var (theme, language, output) in new[] { ((string?)null, "en", PictureOutput.OtherPanel), ("dark", "tr", PictureOutput.OtherPanel), ("dark", "tr", PictureOutput.SameFolder), ((string?)null, "tr", PictureOutput.Replace) })
        {
            App.ApplyColorTheme(theme);
            Localizer.Current = language == "tr" ? turkish : null;
            UiLocalization.Untranslated = language == "tr" ? t => missing.Add(t) : null;
            var window = new PictureToolView(new PictureToolRequest(entries, 1, new PictureOptions { Output = output, Format = PictureFormat.Keep }, VfsPath.Local(Path.Combine(_fx.Root, "other")), registry)
            {
                Undo = () => Task.CompletedTask,
                OpenFolder = _ => Task.CompletedTask,
            });
            var host = PictureToolTests.Host(window, _fx);
            await window.PicturesRead;
            await SettleAsync();
            if (shots is { Length: > 0 })
            {
                Directory.CreateDirectory(shots);
                host.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, $"picture-tool-{theme ?? "light"}-{language}-{output}.png"));
            }
            UiLocalization.Untranslated = null;
            host.Close();
        }
        Localizer.Current = null;

        // file names, sizes, numbers and the formats' names are not translated
        string[] data = ["20260826_111402", "kapadokya", "logo", ".jpg", ".png", "KB", "px", "JPEG", "PNG", "WebP", "4K", "HD", "_edited", "Tatil", "other"];
        // a text the Turkish file keeps as it is ("Web") is translated too
        var languages = Path.Combine(AppContext.BaseDirectory, "Languages");
        var english = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(languages, "en.json")))!;
        var kept = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(languages, "tr.json")))!
            .Where(p => english.TryGetValue(p.Key, out var en) && en == p.Value).Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        var words = missing.Where(t => t.Count(char.IsLetter) > 1 && !data.Any(d => t.Contains(d, StringComparison.Ordinal))
            && !turkish.IsTranslation(t) && !kept.Contains(t)).ToList();
        Assert.True(words.Count == 0, "Not translated:\n" + string.Join("\n", words));
    }
}
