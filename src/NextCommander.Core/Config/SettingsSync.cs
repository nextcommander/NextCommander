using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NextCommander.Core.Config;

/// <summary>Where the settings are kept in sync between computers (Configuration > Sync settings through this folder).</summary>
public sealed class SettingsSyncOptions
{
    /// <summary>The folder (any place the program opens: a cloud connection, a synced local folder ...); null: off.</summary>
    public string? Folder { get; set; }

    /// <summary>The settings' fingerprint at the last sync (sent or taken): what changed since, here or there.</summary>
    public string? LastHash { get; set; }

    /// <summary>When the last sync was.</summary>
    public DateTime? LastSync { get; set; }
}

/// <summary>What the sync folder's note says about the settings in it.</summary>
public sealed record SettingsSyncNote(string Machine, DateTime Time, string Hash, string? Version);

/// <summary>What a sync does.</summary>
public enum SettingsSyncStep
{
    /// <summary>The same settings on both sides (or nothing changed).</summary>
    Nothing,

    /// <summary>Changed here only (or the folder is empty): sent.</summary>
    Send,

    /// <summary>Changed on another computer only: the user is asked to take them.</summary>
    Take,

    /// <summary>Changed on both sides: the user chooses.</summary>
    Conflict,
}

/// <summary>
/// The settings kept in sync between computers through a folder of the user's own (user's request, 7 December 2026):
/// the export of the settings (settings.json and the own themes, icon packs and languages; no passwords) and a note
/// with its fingerprint, computer and time. What belongs to one computer (the window, the panels' folders, the
/// histories, the disk cleanup's system task, this sync's own state) never travels.
/// </summary>
public static class SettingsSync
{
    public const string PackageName = "nextcommander-settings.zip";

    public const string NoteName = "nextcommander-settings.json";

    /// <summary>
    /// What belongs to this computer besides what <see cref="SettingsDiff"/> leaves out by itself (the window, the
    /// panels' folders, the histories): the tabs, the split sides, the last update check, this sync's own state.
    /// </summary>
    private static readonly string[] s_local =
    [
        nameof(AppSettings.SettingsSync), nameof(AppSettings.LeftTabs), nameof(AppSettings.RightTabs),
        nameof(AppSettings.LeftActiveTab), nameof(AppSettings.RightActiveTab), nameof(AppSettings.LeftSplitMode),
        nameof(AppSettings.LeftSecondTab), nameof(AppSettings.RightSplitMode), nameof(AppSettings.RightSecondTab),
        nameof(AppSettings.LastUpdateCheck),
    ];

    /// <summary>The settings as they are compared and sent: what belongs to this computer reset.</summary>
    public static AppSettings Shared(AppSettings settings)
    {
        var json = JsonSerializer.SerializeToNode(settings, SettingsStore.JsonOptions)!.AsObject();
        foreach (var name in s_local)
        {
            json.Remove(name);
        }
        var copy = json.Deserialize<AppSettings>(SettingsStore.JsonOptions)!;
        var cleanup = copy.DiskCleanup;
        cleanup.TaskCommand = null;
        cleanup.TaskEnds = null;
        cleanup.LastAutoClean = null;
        cleanup.FreedWhileClosed = 0;
        cleanup.History = [];
        return copy;
    }

    /// <summary>The fingerprint of the settings that travel (the same settings give the same one on any computer).</summary>
    public static string Hash(AppSettings settings) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SettingsDiff.Normalized(Shared(settings)))));

    /// <summary>What to do, from this computer's settings, the fingerprint of the last sync and the folder's note.</summary>
    public static SettingsSyncStep Decide(string hash, string? lastHash, SettingsSyncNote? note)
    {
        if (note is null)
        {
            return SettingsSyncStep.Send; // an empty folder: the first computer
        }
        if (note.Hash == hash)
        {
            return SettingsSyncStep.Nothing;
        }
        var changedHere = hash != lastHash;
        var changedThere = note.Hash != lastHash;
        return (changedHere, changedThere) switch
        {
            (true, true) => SettingsSyncStep.Conflict,
            (true, false) => SettingsSyncStep.Send,
            (false, true) => SettingsSyncStep.Take,
            _ => SettingsSyncStep.Nothing,
        };
    }

    /// <summary>
    /// This computer's settings with another computer's: every part taken, what belongs to this computer kept (the
    /// window, the panels, the histories, the disk cleanup's task, this sync's state).
    /// </summary>
    public static AppSettings Merge(AppSettings current, AppSettings incoming)
    {
        var json = JsonSerializer.SerializeToNode(SettingsDiff.Merge(current, incoming, SettingsDiff.Parts), SettingsStore.JsonOptions)!.AsObject();
        var own = JsonSerializer.SerializeToNode(current, SettingsStore.JsonOptions)!.AsObject();
        foreach (var name in s_local)
        {
            json[name] = own[name]?.DeepClone();
        }
        var merged = json.Deserialize<AppSettings>(SettingsStore.JsonOptions)!;
        var mine = current.DiskCleanup;
        var cleanup = merged.DiskCleanup;
        cleanup.TaskCommand = mine.TaskCommand;
        cleanup.TaskEnds = mine.TaskEnds;
        cleanup.LastAutoClean = mine.LastAutoClean;
        cleanup.FreedWhileClosed = mine.FreedWhileClosed;
        cleanup.History = [.. mine.History];
        return merged;
    }

    public static string WriteNote(SettingsSyncNote note) => JsonSerializer.Serialize(note, SettingsStore.JsonOptions);

    /// <summary>The note of a sync folder; null when it does not read as one.</summary>
    public static SettingsSyncNote? ReadNote(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<SettingsSyncNote>(text, SettingsStore.JsonOptions) is { Hash.Length: > 0, Machine: not null } note ? note : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
