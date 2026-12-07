using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Config;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The welcome tour (user's request, 6 December 2026): the main keys at the first start and from Help.</summary>
public sealed class WelcomeTourTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Help_shows_the_tour_with_the_keys_the_commands_have_now()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.ExecuteAsync("nc_WelcomeTour");
        var steps = Assert.Single(_fx.Dialogs.Tours);
        Assert.Equal(6, steps.Count);
        Assert.Contains(steps.SelectMany(s => s.Keys), k => k.Gesture == "F5" && k.Text == "Copy to the other panel");
        Assert.Contains(steps.SelectMany(s => s.Keys), k => k.Gesture == "Ctrl+`"); // the terminal: Ctrl+OemTilde as written on the key
        Assert.All(steps, s => Assert.NotEmpty(s.Keys));

        // a key the user changed is the one shown; a command left without a key is left out
        vm.Settings.Hotkeys["Ctrl+Alt+F5"] = "nc_Copy";
        vm.Settings.Hotkeys["F5"] = string.Empty;
        vm.Hotkeys.Rebuild();
        await vm.ExecuteAsync("nc_WelcomeTour");
        var keys = _fx.Dialogs.Tours[1].SelectMany(s => s.Keys).ToList();
        Assert.Contains(keys, k => k.Gesture == "Ctrl+Alt+F5" && k.Text == "Copy to the other panel");
        Assert.DoesNotContain(keys, k => k.Gesture == "F5");
    }

    [AvaloniaFact]
    public void Keys_are_written_as_on_the_key_caps_and_commands_without_one_are_left_out()
    {
        Assert.Equal(["Ctrl", "1"], WelcomeTour.Shown("Ctrl+D1"));
        Assert.Equal(["Num +"], WelcomeTour.Shown("Add"));
        Assert.Equal(["Ctrl", "Backspace"], WelcomeTour.Shown("Ctrl+Back"));
        Assert.Equal(["Alt", "←"], WelcomeTour.Shown("Alt+Left"));
        var steps = WelcomeTour.Steps(command => command == "nc_List" ? "F3" : null);
        var keys = steps.SelectMany(s => s.Keys).ToList();
        Assert.Contains(keys, k => k.Gesture == "F3");
        Assert.Contains(keys, k => k.Gesture == "Tab"); // the file list's own keys are always there
        Assert.DoesNotContain(keys, k => k.Text == "Copy to the other panel");
    }

    [AvaloniaFact]
    public async Task The_first_start_shows_it_once()
    {
        var (_, vm) = await _fx.OpenAsync();
        Assert.False(vm.Settings.WelcomeTourShown);
        await vm.ShowWelcomeTourAtFirstStartAsync();
        await vm.ShowWelcomeTourAtFirstStartAsync();
        Assert.Single(_fx.Dialogs.Tours);
        Assert.True(vm.Settings.WelcomeTourShown);
    }

    [AvaloniaFact] // the class's UiFixture touches Avalonia: a plain [Fact] would start the dispatcher on a pool thread
    public void Settings_of_an_older_version_do_not_show_it()
    {
        Assert.False(new AppSettings().WelcomeTourShown); // a first start
        var older = new AppSettings { SettingsVersion = 12 };
        older.Upgrade();
        Assert.True(older.WelcomeTourShown);
        var current = new AppSettings();
        current.Upgrade();
        Assert.False(current.WelcomeTourShown);
    }

    [AvaloniaFact]
    public async Task The_window_goes_through_the_pages_and_closes_after_the_last()
    {
        var steps = WelcomeTour.Steps(HotkeyMap.Defaults.GroupBy(d => d.Value, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase).GetValueOrDefault);
        var window = _fx.Track(new WelcomeTourWindow(steps));
        window.Show();
        await SettleAsync();
        string[] Texts() => [.. window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];
        Button ButtonOf(string text) => window.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == text);

        Assert.Equal(0, window.Step);
        Assert.Contains("Welcome to NextCommander", Texts());
        Assert.Contains("Step 1 of 6", Texts());
        Assert.False(ButtonOf("Back").IsEnabled);
        Shoot(window, "welcome-tour-1.png");

        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        await SettleAsync();
        Assert.Equal(1, window.Step);
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        await SettleAsync();
        Assert.Equal(0, window.Step);

        ButtonOf("Next").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        ButtonOf("Next").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.Equal(2, window.Step);
        Assert.Contains("F5", Texts());
        Shoot(window, "welcome-tour-3.png");

        while (window.Step < steps.Count - 1)
        {
            window.Next();
        }
        await SettleAsync();
        Assert.Contains("Step 6 of 6", Texts());
        Assert.False(ButtonOf("Skip the tour").IsVisible);
        ButtonOf("Finish").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.False(window.IsVisible);
    }

    private static void Shoot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            window.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, name));
        }
    }
}
