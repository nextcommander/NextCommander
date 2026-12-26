using Avalonia.Headless.XUnit;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>A locked BitLocker / LUKS drive is unlocked when chosen (user's request, 19 December 2026).</summary>
public sealed class EncryptedDriveTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        EncryptedDrives.Override = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task A_locked_drive_asks_its_passphrase_and_opens()
    {
        var (_, vm) = await _fx.OpenAsync();
        var asked = new List<bool>();
        EncryptedDrives.Override = async (drive, ask) =>
        {
            // a wrong passphrase first, then the right one
            asked.Add(false);
            var first = await ask(false);
            if (first == "secret")
            {
                return _fx.R();
            }
            asked.Add(true);
            return await ask(true) == "secret" ? _fx.R() : null;
        };
        var locked = new DriveItem("64 GB encrypted volume", string.Empty, null, 0, 0, DriveKind.Removable, false) { Device = "/dev/sde1", IsLocked = true };
        _fx.Dialogs.Passwords.Enqueue("wrong");
        _fx.Dialogs.Passwords.Enqueue("secret");

        await vm.Left.ChangeDriveAsync(locked);
        await WaitUntilAsync(() => vm.Left.CurrentPath == VfsPath.Local(_fx.R()));
        Assert.Equal([false, true], asked);

        // given up: the panel stays
        EncryptedDrives.Override = (_, _) => Task.FromResult<string?>(null);
        await vm.Left.ChangeDriveAsync(locked);
        Assert.Equal(VfsPath.Local(_fx.R()), vm.Left.CurrentPath);
    }
    [AvaloniaFact]
    public void A_locked_drive_is_drawn_with_a_padlock_in_the_lists()
    {
        // 20 December 2026: the drive box, the drive buttons and the sidebar show which drives are locked
        var locked = new DriveItem("E", "E:\\", null, 0, 0, DriveKind.Fixed, false) { IsLocked = true };
        var open = locked with { IsLocked = false };
        Assert.Equal("MiLock", NextCommander.App.Services.Icons.DriveIconConverter.GlyphKeyOf(locked));
        Assert.Equal(NextCommander.App.Services.Icons.DriveIconConverter.GlyphKey(DriveKind.Fixed), NextCommander.App.Services.Icons.DriveIconConverter.GlyphKeyOf(open));
        Assert.NotNull(NextCommander.App.Services.Icons.DriveIconConverter.ItemGlyph.Convert(locked, typeof(Avalonia.Media.Geometry), null, System.Globalization.CultureInfo.InvariantCulture));
    }
}
