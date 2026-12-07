using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The disk cleanup in Turkish and both themes: every text shown is translated (FM_SCREENSHOT_DIR: pictures).</summary>
[Collection("Appearance")]
public sealed class DiskCleanupLookTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        Localizer.Current = null;
        UiLocalization.Untranslated = null;
        App.ApplyColorTheme(null);
        _fx.Dispose();
    }

    private void Write(string relative, int bytes)
    {
        var path = Path.Combine(_fx.Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTime(path, DateTime.Now.AddDays(-40));
    }

    [AvaloniaFact]
    public async Task The_view_is_translated_in_both_themes()
    {
        var home = Path.Combine(_fx.Root, "home");
        Write("home/Library/Caches/com.example.editor/blob", 120_000);
        Write("home/Library/Caches/Google/Chrome/Default/Cache/data", 800_000);
        Write("home/Library/Logs/DiagnosticReports/app.ips", 9_000);
        Write("settings/thumbs/a.png", 40_000);
        Write("settings/logs/old.log", 3_000);
        Write("temp/nc-preview-1/x.pdf", 70_000);
        var environment = new CleanupEnvironment
        {
            Os = CleanupOs.MacOS,
            Home = home,
            Temp = Path.Combine(_fx.Root, "temp"),
            SettingsFolder = Path.Combine(_fx.Root, "settings"),
            Protected = [home],
            IsRunning = name => name == "Google Chrome",
            TrashContents = () => (5_000_000, 12),
        };
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);

        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        UiLocalization.Install();
        var turkish = UiLocalization.Read("tr")!;
        foreach (var (theme, language) in new[] { ((string?)null, "en"), ("dark", "tr"), ((string?)null, "tr") })
        {
            App.ApplyColorTheme(theme);
            Localizer.Current = language == "tr" ? turkish : null;
            UiLocalization.Untranslated = language == "tr" ? t => missing.Add(t) : null;
            var view = new DiskCleanupView(new DiskCleanupRequest(registry, environment, new CleanupOptions(), _ => Task.CompletedTask));
            var host = _fx.Track(new Window { Content = view, Width = 900, Height = 760 });
            host.Closed += (_, _) => view.Release();
            host.Show();
            await WaitUntilAsync(() => view.Findings.Count > 0 && !view.Busy);
            await SettleAsync();
            if (shots is { Length: > 0 })
            {
                Directory.CreateDirectory(shots);
                host.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, $"disk-cleanup-{theme ?? "light"}-{language}.png"));
            }
            UiLocalization.Untranslated = null;
            host.Close();
        }
        Localizer.Current = null;

        // sizes and the browsers' names are not translated
        string[] data = ["KB", "MB", "GB", "Google Chrome", "Safari", "Firefox", "NextCommander"];
        var languages = Path.Combine(AppContext.BaseDirectory, "Languages");
        var english = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(languages, "en.json")))!;
        var kept = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(languages, "tr.json")))!
            .Where(p => english.TryGetValue(p.Key, out var en) && en == p.Value).Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        var words = missing.Where(t => t.Count(char.IsLetter) > 1 && !data.Any(d => t.Contains(d, StringComparison.Ordinal))
            && !turkish.IsTranslation(t) && !kept.Contains(t)).ToList();
        Assert.True(words.Count == 0, "Not translated:\n" + string.Join("\n", words));
    }
}
