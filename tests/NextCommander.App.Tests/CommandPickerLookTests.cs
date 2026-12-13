using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Localization;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The command picker after the user's template, in both themes and in Turkish (FM_SCREENSHOT_DIR keeps the pictures).</summary>
[Collection("Appearance")]
public sealed class CommandPickerLookTests : IDisposable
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
    public async Task The_picker_is_drawn_and_translated_in_both_themes()
    {
        await _fx.OpenAsync();
        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        UiLocalization.Install();
        var turkish = UiLocalization.Read("tr")!;
        foreach (var (theme, language) in new[] { ((string?)null, "en"), ("dark", "en"), ("dark", "tr"), ((string?)null, "tr") })
        {
            App.ApplyColorTheme(theme);
            Localizer.Current = language == "tr" ? turkish : null;
            UiLocalization.Untranslated = language == "tr" ? t => missing.Add(t) : null;
            foreach (var (name, search) in new[] { ("browse", ""), ("search", "copy"), ("empty", "zzzz") })
            {
                var picker = _fx.Track(new CommandPickerDialog("nc_Copy"));
                picker.Show();
                if (search.Length > 0)
                {
                    picker.SearchText = search;
                }
                await SettleAsync(4);
                if (shots is { Length: > 0 })
                {
                    Directory.CreateDirectory(shots);
                    picker.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, $"command-picker-{name}-{theme ?? "light"}-{language}.png"));
                }
                picker.Close();
            }
            UiLocalization.Untranslated = null;
        }
        Localizer.Current = null;
        Assert.True(missing.Count == 0, "Untranslated: " + string.Join(" | ", missing));
    }
}
