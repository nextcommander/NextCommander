using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>The single-instance check reads only its setting (<see cref="SettingsStore.PeekSingleInstance"/>), the same as a whole read.</summary>
public sealed class SettingsPeekTests
{
    [Fact]
    public void Single_instance_is_read_without_the_rest()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Root);
        Assert.True(store.PeekSingleInstance()); // no file: the default

        var settings = new AppSettings { SingleInstance = false };
        settings.Hotlist.Add(new HotlistEntry { Name = "Belgeler", Path = @"C:\Users\ğüş\Belgeler" });
        settings.PluginSettings["git"] = new Dictionary<string, string> { ["program"] = "/usr/bin/git" };
        store.Save(settings); // lists and objects come before it in the file
        Assert.False(store.PeekSingleInstance());
        Assert.Equal(store.Load(backups: false).SingleInstance, store.PeekSingleInstance());

        settings.SingleInstance = true;
        store.Save(settings);
        Assert.True(store.PeekSingleInstance());

        File.WriteAllText(store.FilePath, """{ "Left": { "Path": "x""");
        Assert.True(store.PeekSingleInstance()); // damaged before it: the default, as Load gives
        File.WriteAllText(store.FilePath, """{ "Hotlist": [ { "SingleInstance": false } ] }""");
        Assert.True(store.PeekSingleInstance()); // a member of something else does not count
    }

    [Fact]
    public void The_Wayland_backend_is_read_before_the_window()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Root);
        Assert.False(store.PeekBool(nameof(AppSettings.UseWayland), false)); // no file: off

        var settings = new AppSettings { UseWayland = true };
        settings.Hotlist.Add(new HotlistEntry { Name = "Home", Path = "/home/user" });
        store.Save(settings);
        Assert.True(store.PeekBool(nameof(AppSettings.UseWayland), false));
        Assert.Equal(store.Load(backups: false).UseWayland, store.PeekBool(nameof(AppSettings.UseWayland), false));

        settings.UseWayland = false;
        store.Save(settings);
        Assert.False(store.PeekBool(nameof(AppSettings.UseWayland), true));

        File.WriteAllText(store.FilePath, "{ \"UseWayland\": ");
        Assert.False(store.PeekBool(nameof(AppSettings.UseWayland), false)); // damaged: the fallback
    }

    [Fact]
    public void Wayland_is_on_by_default_also_for_files_of_earlier_versions()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Root);
        Assert.True(store.PeekUseWayland()); // no file: the default
        Assert.True(new AppSettings().UseWayland);

        // version 13 wrote the old default off: the first start after the update is already Wayland, as the upgrade turns it on
        File.WriteAllText(store.FilePath, "{ \"SingleInstance\": true, \"UseWayland\": false, \"SettingsVersion\": 13 }");
        Assert.True(store.PeekUseWayland());
        var loaded = store.Load(backups: false);
        Assert.True(loaded.UseWayland);
        Assert.Equal(AppSettings.CurrentSettingsVersion, loaded.SettingsVersion);

        // turned off by the user in version 14: it stays off
        loaded.UseWayland = false;
        store.Save(loaded);
        Assert.False(store.PeekUseWayland());
        Assert.False(store.Load(backups: false).UseWayland);

        File.WriteAllText(store.FilePath, "{ \"UseWayland\": false }"); // written before versions existed
        Assert.True(store.PeekUseWayland());
        Assert.Null(store.PeekInt("Missing"));
    }
}
