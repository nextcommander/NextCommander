using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Config;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The helper that runs operations with administrator rights (here without them), and the button bar editor of the Layout page.</summary>
public sealed class ElevationAndLayoutTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static string Serve(ElevatedRequest request)
    {
        var (requestFile, resultFile, hash) = Elevation.WriteRequest(request);
        return Run(requestFile, resultFile, hash);
    }

    private static string Run(string requestFile, string resultFile, string hash)
    {
        try
        {
            Elevation.Serve(requestFile, resultFile, hash);
            return string.Join("; ", JsonSerializer.Deserialize<List<string>>(File.ReadAllText(resultFile))!);
        }
        finally
        {
            File.Delete(requestFile);
            File.Delete(resultFile);
        }
    }

    [AvaloniaFact]
    public void A_request_changed_after_it_was_approved_is_refused()
    {
        var (requestFile, resultFile, hash) = Elevation.WriteRequest(new(ElevatedOperation.Delete, [_fx.L("a.txt")]));
        File.WriteAllText(requestFile, JsonSerializer.Serialize(new ElevatedRequest(ElevatedOperation.Delete, [_fx.L("b.log")])));
        Assert.Contains("not the one that was approved", Run(requestFile, resultFile, hash));
        Assert.True(File.Exists(_fx.L("a.txt")));
        Assert.True(File.Exists(_fx.L("b.log")));

        (requestFile, resultFile, _) = Elevation.WriteRequest(new(ElevatedOperation.Delete, [_fx.L("a.txt")]));
        Assert.Contains("not the one that was approved", Run(requestFile, resultFile, new string('0', 64)));
        Assert.True(File.Exists(_fx.L("a.txt")));
    }

    [AvaloniaFact]
    public void Requests_with_plain_looking_but_unsafe_paths_are_refused()
    {
        Assert.Contains("full, plain path", Serve(new(ElevatedOperation.Delete, ["a.txt"])));
        Assert.Contains("full, plain path", Serve(new(ElevatedOperation.Delete, [Path.Combine(_fx.L("sub"), "..", "a.txt")])));
        Assert.Contains("full, plain path", Serve(new(ElevatedOperation.Copy, [_fx.L("a.txt")], "relative")));
        Assert.Contains("plain new name", Serve(new(ElevatedOperation.Rename, [_fx.L("a.txt")], NewName: Path.Combine("..", "x.txt"))));
        Assert.Contains("plain new name", Serve(new(ElevatedOperation.Rename, [_fx.L("a.txt")], NewName: "..")));
        Assert.Contains("drive's root", Serve(new(ElevatedOperation.Delete, [Path.GetPathRoot(_fx.L("a.txt"))!])));
        Assert.Contains("names rules", Serve(new(ElevatedOperation.Cleanup, [_fx.L("a.txt")])));
        Assert.Contains("Nothing to delete", Serve(new(ElevatedOperation.Delete, [])));
        Assert.True(File.Exists(_fx.L("a.txt")));
    }

    [AvaloniaFact]
    public void A_link_planted_as_the_result_is_not_followed()
    {
        var (requestFile, resultFile, hash) = Elevation.WriteRequest(new(ElevatedOperation.CreateFolder, [], _fx.R("made")));
        var victim = _fx.R("victim.txt");
        File.WriteAllText(victim, "keep");
        try
        {
            File.CreateSymbolicLink(resultFile, victim);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            File.Delete(requestFile);
            return; // a Windows user without the right to make links cannot plant one either
        }
        try
        {
            Assert.Equal(2, Elevation.Serve(requestFile, resultFile, hash));
            Assert.Equal("keep", File.ReadAllText(victim));
        }
        finally
        {
            File.Delete(requestFile);
            File.Delete(resultFile);
        }
    }

    [AvaloniaFact]
    public void A_request_that_is_a_link_or_open_to_other_users_is_refused()
    {
        var (requestFile, resultFile, hash) = Elevation.WriteRequest(new(ElevatedOperation.CreateFolder, [], _fx.R("made")));
        var copy = Path.Combine(Path.GetDirectoryName(requestFile)!, "link-" + Path.GetFileName(requestFile));
        try
        {
            File.CreateSymbolicLink(copy, requestFile);
            Assert.Equal(1, Elevation.Serve(copy, Path.ChangeExtension(copy, ".result.json"), hash));
            Assert.False(Directory.Exists(_fx.R("made")));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // no right to make links here
        }
        finally
        {
            File.Delete(copy);
            File.Delete(Path.ChangeExtension(copy, ".result.json"));
            File.Delete(requestFile);
        }
        if (!OperatingSystem.IsWindows())
        {
            (requestFile, resultFile, hash) = Elevation.WriteRequest(new(ElevatedOperation.CreateFolder, [], _fx.R("made")));
            File.SetUnixFileMode(requestFile, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
            Assert.Contains("open to other users", Run(requestFile, resultFile, hash));
            Assert.False(Directory.Exists(_fx.R("made")));
        }
    }

    [AvaloniaFact]
    public void The_request_folder_is_private_to_the_user()
    {
        var (requestFile, _, _) = Elevation.WriteRequest(new(ElevatedOperation.CreateFolder, [], _fx.R("made")));
        try
        {
            Assert.DoesNotContain(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(requestFile), StringComparison.OrdinalIgnoreCase);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(requestFile)!));
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(requestFile));
            }
        }
        finally
        {
            File.Delete(requestFile);
        }
    }

    [AvaloniaFact]
    public void The_elevated_helper_copies_moves_creates_renames_and_deletes()
    {
        Assert.Equal(string.Empty, Serve(new(ElevatedOperation.CreateFolder, [], _fx.R("made"))));
        Assert.True(Directory.Exists(_fx.R("made")));
        Assert.Equal(string.Empty, Serve(new(ElevatedOperation.Copy, [_fx.L("a.txt")], _fx.R("made"))));
        Assert.True(File.Exists(_fx.R("made", "a.txt")));
        Assert.Equal(string.Empty, Serve(new(ElevatedOperation.Rename, [_fx.R("made", "a.txt")], NewName: "b.txt")));
        Assert.True(File.Exists(_fx.R("made", "b.txt")));
        Assert.Equal(string.Empty, Serve(new(ElevatedOperation.Move, [_fx.R("made", "b.txt")], _fx.R())));
        Assert.True(File.Exists(_fx.R("b.txt")));
        Assert.Equal(string.Empty, Serve(new(ElevatedOperation.Delete, [_fx.R("made")])));
        Assert.False(Directory.Exists(_fx.R("made")));

        Assert.True(Elevation.IsAccessDenied(new UnauthorizedAccessException()));
        Assert.False(Elevation.IsAccessDenied(new FileNotFoundException()));
    }

    [AvaloniaFact]
    public void Explorer_context_menu_and_thumbnails_are_made_without_builtin_com()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }
        // Avalonia turns the runtime's COM interop off: the shell interfaces are called through their vtables
        var items = NextCommander.Platform.Windows.ShellContextMenu.CountItems([_fx.L("a.txt"), _fx.L("b.log")]);
        Assert.True(items > 3, $"{items} items");
        Assert.True(NextCommander.Platform.Windows.ShellContextMenu.CountItems([_fx.L("sub")]) > 3);
        // the shell's own verbs without an icon get the application's (open, cut, copy, delete, properties ...)
        var (count, withIcon) = NextCommander.Platform.Windows.ShellContextMenu.Probe([_fx.L("a.txt")], ShellMenuIcons.ForScale(1.5));
        Assert.True(count > 3);
        foreach (var verb in new[] { "open", "copy", "cut", "delete", "properties" })
        {
            Assert.Contains(verb, withIcon);
        }
        using (var drawn = ShellMenuIcons.Draw("nc_CopyToClipboard", 2)!)
        {
            Assert.Equal(32, drawn.PixelSize.Width);
            var pixels = new byte[32 * 32 * 4];
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                drawn.CopyPixels(new Avalonia.PixelRect(0, 0, 32, 32), handle.AddrOfPinnedObject(), pixels.Length, 32 * 4);
            }
            finally
            {
                handle.Free();
            }
            var painted = Enumerable.Range(0, 32 * 32).Count(i => pixels[i * 4 + 3] > 0);
            Assert.InRange(painted, 40, 32 * 32 - 1); // drawn, with a transparent ground
            if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
            {
                drawn.SavePng(Path.Combine(dir, "shell-menu-icon.png"));
            }
        }
        var png = _fx.L("dot.png");
        var bitmap = new Avalonia.Media.Imaging.WriteableBitmap(new Avalonia.PixelSize(64, 64), new Avalonia.Vector(96, 96), Avalonia.Platform.PixelFormat.Bgra8888,
            Avalonia.Platform.AlphaFormat.Premul);
        bitmap.SavePng(png);
        Assert.NotNull(ThumbnailSources.Shell(png, 64));
    }

    [AvaloniaFact]
    public async Task Button_bars_are_edited_with_the_editor_not_as_json()
    {
        var (_, vm) = await _fx.OpenAsync();
        var window = _fx.Track(new SettingsWindow(new AppSettings(), () => { }, []));
        window.Show();
        window.SelectPage("Layout");
        await SettleAsync(3);
        Assert.Contains("Button bar buttons", window.VisibleLabels);
        Assert.DoesNotContain(window.GetLogicalDescendants().OfType<TextBox>(), b => b.AcceptsReturn && (b.Text ?? string.Empty).Contains("nc_", StringComparison.Ordinal));
        Assert.Equal(2, window.GetLogicalDescendants().OfType<Button>().Count(b => Equals(b.Content, "Edit...")));
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text?.EndsWith(" buttons", StringComparison.Ordinal) == true);
        Assert.NotNull(vm);
    }
}
