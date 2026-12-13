using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NextCommander.App.Services;

namespace NextCommander.App.Tests;

/// <summary>
/// Wayland's key repeat is stopped through Avalonia.Wayland's own members (user's report, 10 December 2026: one
/// Shift+Del opened the delete question 300 times). They are not public: an Avalonia update that renames them must fail
/// here, not silently on a Linux desktop.
/// </summary>
public sealed class WaylandKeyRepeatTests
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [AvaloniaFact]
    public void The_members_that_stop_the_repeat_are_there()
    {
        Assert.NotNull(typeof(TopLevel).GetProperty("PlatformImpl", All));
        var wayland = Assembly.Load("Avalonia.Wayland");
        var window = wayland.GetType("Avalonia.Wayland.WindowBaseImpl", throwOnError: true)!;
        var sink = window.GetProperty("CurrentSink", All);
        Assert.NotNull(sink);
        var stop = sink!.PropertyType.GetMethod("StopKeyRepeat", All | BindingFlags.DeclaredOnly, Type.EmptyTypes);
        Assert.NotNull(stop);
        Assert.Equal(typeof(void), stop!.ReturnType);
    }

    [AvaloniaFact]
    public void Nothing_is_dropped_outside_Wayland()
    {
        // the headless windows of the tests are not Wayland windows: keys are never held back there
        var window = new Window();
        Assert.False(LinuxBackend.DropRepeatOfInactive(window, new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Delete }));
        LinuxBackend.GuardKeyRepeat(window); // adds nothing
    }
}
