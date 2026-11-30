using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>The settings folder of the former name (FileManager) is taken over once.</summary>
public sealed class SettingsFolderTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>
    /// The settings' build-time JSON metadata writes and reads the settings as the reflection did (the file of an earlier
    /// version keeps loading, nothing lost on saving).
    /// </summary>
    [Fact]
    public void Build_time_metadata_writes_and_reads_the_settings_as_reflection_did()
    {
        var reflection = new System.Text.Json.JsonSerializerOptions(SettingsStore.JsonOptions)
        {
            TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        };
        var settings = new AppSettings();
        settings.Connections.Add(new RemoteConnection { Name = "Server", Host = "example.org", Port = 2222 });
        settings.Hotlist.Add(new HotlistEntry());
        settings.Workspaces.Add(new Workspace { Name = "Work" });
        var byReflection = System.Text.Json.JsonSerializer.Serialize(settings, reflection);
        Assert.Equal(byReflection, System.Text.Json.JsonSerializer.Serialize(settings, SettingsStore.JsonOptions));

        var read = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(byReflection, SettingsStore.JsonOptions)!;
        Assert.Equal(byReflection, System.Text.Json.JsonSerializer.Serialize(read, reflection));
        Assert.Same(SettingsJsonContext.Default.AppSettings.Type, typeof(AppSettings));
    }

    [Fact]
    public void Old_settings_folder_is_copied_once()
    {
        var legacy = Path.Combine(_dir.Root, SettingsStore.LegacyAppFolderName);
        var folder = Path.Combine(_dir.Root, SettingsStore.AppFolderName);
        _dir.Write(Path.Combine(SettingsStore.LegacyAppFolderName, "settings.json"), """{ "Language": "en" }""");
        _dir.Write(Path.Combine(SettingsStore.LegacyAppFolderName, "secrets.json"), "{}");
        _dir.Write(Path.Combine(SettingsStore.LegacyAppFolderName, "themes", "benim.json"), "{}");
        _dir.Write(Path.Combine(SettingsStore.LegacyAppFolderName, "logs", "x.log"), "log");

        Assert.True(SettingsStore.CopyLegacyFolder(legacy, folder));
        Assert.Equal("en", new SettingsStore(folder).Load().Language);
        Assert.True(File.Exists(Path.Combine(folder, "secrets.json")));
        Assert.True(File.Exists(Path.Combine(folder, "themes", "benim.json")));
        Assert.False(Directory.Exists(Path.Combine(folder, "logs")));
        Assert.True(File.Exists(Path.Combine(legacy, "settings.json"))); // the old folder stays

        // only the first time: the new folder is never overwritten
        File.WriteAllText(Path.Combine(legacy, "settings.json"), """{ "Language": "tr" }""");
        Assert.False(SettingsStore.CopyLegacyFolder(legacy, folder));
        Assert.Equal("en", new SettingsStore(folder).Load().Language);
    }

    [Fact]
    public void Settings_before_version_8_get_the_icons_on_folder_tabs()
    {
        var old = new AppSettings { SettingsVersion = 7, ShowTabIcons = false };
        old.Upgrade();
        Assert.True(old.ShowTabIcons);
        var turnedOff = new AppSettings { SettingsVersion = 8, ShowTabIcons = false }; // the user's choice since then stays
        turnedOff.Upgrade();
        Assert.False(turnedOff.ShowTabIcons);
        Assert.True(new AppSettings().ShowTabIcons);
    }

    [Fact]
    public void An_old_ftp_hidden_files_off_goes_to_each_ftp_connection()
    {
        // version 9 and before: one program-wide setting; since 10 each FTP connection has its own
        var json = """{ "SettingsVersion": 9, "FtpShowHidden": false, "Connections": [ { "Name": "a", "Protocol": "Ftp", "Host": "a" }, { "Name": "b", "Protocol": "Sftp", "Host": "b" } ] }""";
        var old = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.JsonOptions)!;
        old.Upgrade();
        Assert.False(old.Connections.Single(c => c.Name == "a").FtpShowHidden);
        Assert.True(old.Connections.Single(c => c.Name == "b").FtpShowHidden); // not FTP: untouched
        Assert.Null(old.FtpShowHidden); // not written again
        using var written = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(old, SettingsStore.JsonOptions));
        Assert.False(written.RootElement.TryGetProperty("FtpShowHidden", out _));
        Assert.True(new RemoteConnection().FtpShowHidden);
    }

    [Fact]
    public void The_projects_releases_are_checked_for_updates_by_default()
    {
        var fresh = new AppSettings();
        Assert.Equal((AppSettings.DefaultUpdateCheckUrl, true), (fresh.UpdateCheckUrl, fresh.CheckUpdatesOnStart));
        Assert.Equal("https://api.github.com/repos/nextcommander/NextCommander/releases/latest", AppSettings.DefaultUpdateCheckUrl);

        // version 10 and before: an empty address (never checked) gets the project's, with the check at start
        var empty = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{ "SettingsVersion": 10, "UpdateCheckUrl": "", "CheckUpdatesOnStart": false }""", SettingsStore.JsonOptions)!;
        empty.Upgrade();
        Assert.Equal((AppSettings.DefaultUpdateCheckUrl, true), (empty.UpdateCheckUrl, empty.CheckUpdatesOnStart));

        // an address of the user's own stays, and so does their choice about the start
        var own = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{ "SettingsVersion": 10, "UpdateCheckUrl": "https://updates.example/latest.json", "CheckUpdatesOnStart": false }""", SettingsStore.JsonOptions)!;
        own.Upgrade();
        Assert.Equal(("https://updates.example/latest.json", false), (own.UpdateCheckUrl, own.CheckUpdatesOnStart));

        // emptied after the upgrade: never checked again (the upgrade runs once per file)
        var cleared = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{ "SettingsVersion": 11, "UpdateCheckUrl": "" }""", SettingsStore.JsonOptions)!;
        cleared.Upgrade();
        Assert.Equal(string.Empty, cleared.UpdateCheckUrl);
    }

    [Fact]
    public void Older_button_bars_get_the_internal_terminal_the_connection_manager_and_the_settings()
    {
        // a bar the user changed: the new buttons join it, the user's own ones stay
        _dir.Write(Path.Combine("c", "settings.json"), """
            { "SettingsVersion": 4, "ButtonBar": [ { "Command": "nc_Copy" }, { "Command": "nc_ExecuteTerminal" }, { "Command": "notepad.exe" } ] }
            """);
        var bar = new SettingsStore(Path.Combine(_dir.Root, "c")).Load().ButtonBar.Select(b => b.Command).ToList();
        // (version 9: the system terminal's button leaves the bar)
        // (version 12: the assistant's button after the plugins')
        Assert.Equal(["nc_Copy", "nc_MaximizeTerminal", "notepad.exe", "-", "nc_RemoteConnection", "nc_PluginsMenu", "nc_ToggleAssistant", "nc_Config"], bar);

        // a bar that has them already keeps its order; the plugins' button goes next to the connection manager
        _dir.Write(Path.Combine("d", "settings.json"), """
            { "SettingsVersion": 4, "ButtonBar": [ { "Command": "nc_Config" }, { "Command": "nc_RemoteConnection" }, { "Command": "nc_MaximizeTerminal" } ] }
            """);
        Assert.Equal(["nc_Config", "nc_RemoteConnection", "nc_PluginsMenu", "nc_ToggleAssistant", "nc_MaximizeTerminal"],
            new SettingsStore(Path.Combine(_dir.Root, "d")).Load().ButtonBar.Select(b => b.Command));
    }

    [Fact]
    public void Older_button_bars_get_the_plugins_button_next_to_the_connection_manager()
    {
        List<string?> Bar(string folder, string json)
        {
            _dir.Write(Path.Combine(folder, "settings.json"), json);
            return [.. new SettingsStore(Path.Combine(_dir.Root, folder)).Load().ButtonBar.Select(b => b.Command)];
        }
        Assert.Equal(["nc_RemoteConnection", "nc_PluginsMenu", "nc_ToggleAssistant", "nc_Config"],
            Bar("e", """{ "SettingsVersion": 5, "ButtonBar": [ { "Command": "nc_RemoteConnection" }, { "Command": "nc_Config" } ] }"""));

        // version 6: the separate connections menu goes, the connection manager's button has the connections now
        Assert.Equal(["nc_RemoteConnection", "nc_PluginsMenu", "nc_ToggleAssistant", "nc_Config"],
            Bar("h", """{ "SettingsVersion": 6, "ButtonBar": [ { "Command": "nc_RemoteConnection" }, { "Command": "nc_ConnectionsMenu" }, { "Command": "nc_Config" } ] }"""));

        // without the manager's button: at the end; a bar that has the plugins' button (moved by the user) keeps its place
        Assert.Equal(["nc_Copy", "nc_PluginsMenu", "nc_ToggleAssistant"], Bar("f", """{ "SettingsVersion": 5, "ButtonBar": [ { "Command": "nc_Copy" } ] }"""));
        Assert.Equal(["nc_PluginsMenu", "nc_ToggleAssistant", "nc_RemoteConnection"],
            Bar("g", """{ "SettingsVersion": 6, "ButtonBar": [ { "Command": "nc_PluginsMenu" }, { "Command": "nc_ConnectionsMenu" }, { "Command": "nc_RemoteConnection" } ] }"""));
    }

    [Fact]
    public void Former_dark_theme_name_becomes_dark_unless_the_user_has_an_own_koyu()
    {
        _dir.Write(Path.Combine("a", "settings.json"), """{ "SettingsVersion": 3, "ColorThemeFile": "koyu" }""");
        var settings = new SettingsStore(Path.Combine(_dir.Root, "a")).Load();
        Assert.Equal("dark", settings.ColorThemeFile);
        Assert.Equal(AppSettings.CurrentSettingsVersion, settings.SettingsVersion);

        _dir.Write(Path.Combine("b", "settings.json"), """{ "SettingsVersion": 3, "ColorThemeFile": "koyu" }""");
        _dir.Write(Path.Combine("b", "themes", "koyu.json"), """{ "Name": "Benim koyu", "Base": "Dark" }""");
        Assert.Equal("koyu", new SettingsStore(Path.Combine(_dir.Root, "b")).Load().ColorThemeFile);
    }
}
