using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NextCommander.Core.Vfs;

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

    /// <summary>
    /// The parts this computer keeps for itself (user's request, 7 December 2026): neither sent nor taken; what is
    /// sent carries the sync folder's values for them, so the other computers keep theirs.
    /// </summary>
    public List<SettingsPart> KeptHere { get; set; } = [];
}

/// <summary>What the sync folder's note says about the settings in it.</summary>
/// <param name="Parts">The fingerprint of each part (<see cref="SettingsPart"/> name → hash); null in notes of the first
/// version.</param>
public sealed record SettingsSyncNote(string Machine, DateTime Time, string Hash, string? Version, Dictionary<string, string>? Parts = null);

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
        nameof(AppSettings.LeftSplitPercent), nameof(AppSettings.RightSplitPercent),
        nameof(AppSettings.LastUpdateCheck), nameof(AppSettings.BackupJobs), nameof(AppSettings.BackupTask),
        nameof(AppSettings.RecentSettingChanges),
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

    private static string HashOf(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The fingerprint of each part of the settings that travel.</summary>
    public static Dictionary<string, string> PartHashes(AppSettings settings)
    {
        var json = JsonSerializer.SerializeToNode(Shared(settings), SettingsStore.JsonOptions)!.AsObject();
        return SettingsDiff.Parts.ToDictionary(
            part => part.ToString(),
            part =>
            {
                var piece = new System.Text.Json.Nodes.JsonObject();
                foreach (var (name, value) in json.Where(p => !SettingsDiff.IsVolatile(p.Key) && SettingsDiff.PartOf(p.Key) == part).OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    piece[name] = value?.DeepClone();
                }
                return HashOf(piece.ToJsonString());
            });
    }

    /// <summary>The parts this computer syncs.</summary>
    public static IReadOnlyList<SettingsPart> Synced(IReadOnlyCollection<SettingsPart> kept) =>
        [.. SettingsDiff.Parts.Where(p => !kept.Contains(p))];

    private static string Combined(IReadOnlyDictionary<string, string> parts, IReadOnlyCollection<SettingsPart> kept) =>
        HashOf(string.Join(";", Synced(kept).Select(p => p + "=" + (parts.TryGetValue(p.ToString(), out var h) ? h : ""))));

    /// <summary>
    /// The fingerprint compared on this computer: the whole <see cref="Hash"/> while every part is synced, else that
    /// of the synced parts only.
    /// </summary>
    public static string Fingerprint(AppSettings settings, IReadOnlyCollection<SettingsPart> kept) =>
        kept.Count == 0 ? Hash(settings) : Combined(PartHashes(settings), kept);

    /// <summary>The same fingerprint of the folder's note (a note without parts: its whole hash, never equal to a partial one).</summary>
    public static string Fingerprint(SettingsSyncNote note, IReadOnlyCollection<SettingsPart> kept) =>
        kept.Count == 0 || note.Parts is null ? note.Hash : Combined(note.Parts, kept);

    /// <summary>What to do, from this computer's settings, the fingerprint of the last sync and the folder's note.</summary>
    public static SettingsSyncStep Decide(string hash, string? lastHash, SettingsSyncNote? note) =>
        Decide(hash, lastHash, note, []);

    /// <summary>
    /// What to do, from this computer's fingerprint (<see cref="Fingerprint(AppSettings, IReadOnlyCollection{SettingsPart})"/>),
    /// the one of the last sync and the folder's note, comparing only the parts not <paramref name="kept"/> here.
    /// </summary>
    public static SettingsSyncStep Decide(string hash, string? lastHash, SettingsSyncNote? note, IReadOnlyCollection<SettingsPart> kept)
    {
        if (note is null)
        {
            return SettingsSyncStep.Send; // an empty folder: the first computer
        }
        var there = Fingerprint(note, kept);
        if (there == hash)
        {
            return SettingsSyncStep.Nothing;
        }
        var changedHere = hash != lastHash;
        var changedThere = there != lastHash;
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
    public static AppSettings Merge(AppSettings current, AppSettings incoming) => Merge(current, incoming, []);

    /// <summary>The same, leaving the parts <paramref name="kept"/> on this computer as they are.</summary>
    public static AppSettings Merge(AppSettings current, AppSettings incoming, IReadOnlyCollection<SettingsPart> kept)
    {
        var json = JsonSerializer.SerializeToNode(SettingsDiff.Merge(current, incoming, Synced(kept)), SettingsStore.JsonOptions)!.AsObject();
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

    /// <summary>
    /// What is sent: this computer's settings, the parts <paramref name="kept"/> here with the sync folder's values
    /// (<paramref name="inFolder"/>; none yet: this computer's).
    /// </summary>
    public static AppSettings Outgoing(AppSettings mine, AppSettings? inFolder, IReadOnlyCollection<SettingsPart> kept) =>
        kept.Count == 0 || inFolder is null ? mine : SettingsDiff.Merge(mine, inFolder, kept);

    /// <summary>
    /// Whether other computers can see the folder: a connection's or a network share's, or a local folder inside a
    /// sync client's (<paramref name="syncClientFolders"/>). A plain local folder (the desktop, downloads ...) is seen
    /// by this computer only (user's report, 7 December 2026: the desktop was chosen without noticing).
    /// </summary>
    public static bool SeenElsewhere(VfsPath folder, IEnumerable<string> syncClientFolders)
    {
        if (!folder.IsLocal)
        {
            return true;
        }
        if (folder.Path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true; // a Windows share
        }
        return syncClientFolders.Any(f => folder.IsSameOrUnder(VfsPath.Local(f)));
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
