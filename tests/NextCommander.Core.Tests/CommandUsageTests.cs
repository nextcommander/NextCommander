using NextCommander.Core.Commands;
using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>The commands the user runs: counted once per user action, bounded, the shortcut suggestion's rule.</summary>
public sealed class CommandUsageTests
{
    [Fact]
    public async Task Only_the_commands_the_user_started_are_counted()
    {
        var usage = new Dictionary<string, CommandUse>(StringComparer.OrdinalIgnoreCase);
        var registry = new CommandRegistry();
        registry.Register("nc_Inner", "Inner", () => { });
        registry.Register("nc_FocusSide", "Focus", () => { });
        registry.Register("uc_Outer", "Outer", async _ => await registry.ExecuteAsync("nc_Inner,nc_Inner"));
        registry.Executed += (_, c) => CommandUsage.Record(usage, c.Name, c.Parameter, DateTime.Now);

        await registry.ExecuteAsync("uc_Outer");
        await registry.ExecuteAsync("uc_Outer");
        await registry.ExecuteAsync("nc_FocusSide left"); // a cursor move with a parameter: not counted
        await registry.ExecuteAsync("nc_FocusSide");
        await registry.ExecuteAsync("nc_Inner 5"); // with a parameter: not counted

        Assert.Equal(["uc_Outer"], usage.Keys);
        Assert.Equal(2, usage["uc_Outer"].Count);
    }

    [Fact]
    public void The_list_is_bounded_and_ranked_and_offers_a_shortcut_after_ten_runs()
    {
        var usage = new Dictionary<string, CommandUse>(StringComparer.OrdinalIgnoreCase);
        var start = new DateTime(2026, 12, 20, 10, 0, 0);
        for (var i = 0; i < CommandUsage.MaxEntries + 20; i++)
        {
            CommandUsage.Record(usage, "nc_Cmd" + i, null, start.AddMinutes(i));
        }
        CommandUsage.Record(usage, "nc_Cmd250", null, start.AddHours(10));
        Assert.Equal(CommandUsage.MaxEntries, usage.Count);
        Assert.False(usage.ContainsKey("nc_Cmd0")); // the oldest of the least used went
        Assert.True(usage.ContainsKey("nc_Cmd250"));

        for (var i = 0; i < 4; i++)
        {
            CommandUsage.Record(usage, "nc_Often", null, start.AddHours(11));
        }
        Assert.Equal("nc_Often", CommandUsage.Frequent(usage, 3)[0]);
        Assert.Equal(4, CommandUsage.CountOf(usage, "NC_OFTEN"));

        CommandUse? use = null;
        for (var i = 0; i < CommandUsage.HintAfter; i++)
        {
            use = CommandUsage.Record(usage, "nc_Hint", null, start);
            Assert.Equal(i + 1 >= CommandUsage.HintAfter, CommandUsage.WantsShortcut(use, hasKey: false, [], "nc_Hint"));
        }
        Assert.False(CommandUsage.WantsShortcut(use, hasKey: true, [], "nc_Hint"));
        Assert.False(CommandUsage.WantsShortcut(use, hasKey: false, ["NC_HINT"], "nc_Hint"));
    }

    [Fact]
    public void The_usage_is_kept_in_the_settings_but_never_compared()
    {
        var settings = new AppSettings();
        CommandUsage.Record(settings.CommandUsage, "nc_Copy", null, DateTime.Now);
        settings.DismissedKeyHints.Add("nc_Copy");
        var json = System.Text.Json.JsonSerializer.Serialize(settings, SettingsStore.JsonOptions);
        var back = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, SettingsStore.JsonOptions)!;
        Assert.Equal(1, back.CommandUsage["NC_COPY"].Count);
        Assert.Equal(SettingsDiff.Normalized(new AppSettings()), SettingsDiff.Normalized(settings));
    }
}
