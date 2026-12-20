namespace NextCommander.Core.Config;

/// <summary>
/// The items of the macOS look's sidebar that can be left out (user's request, 20 December 2026), as the switches of
/// Finder's Settings > Sidebar: their ids in <see cref="AppSettings.MacSidebarHidden"/>, in the sidebar's order.
/// </summary>
public static class MacSidebarItems
{
    public const string Recents = "recents";
    public const string Shared = "shared";
    public const string Applications = "applications";
    public const string Desktop = "desktop";
    public const string Documents = "documents";
    public const string Downloads = "downloads";
    public const string ICloudDrive = "icloud";
    public const string Home = "home";
    public const string HardDisks = "harddisks";
    public const string ExternalDisks = "externaldisks";
    public const string CloudStorage = "cloudstorage";
    public const string Devices = "devices";
    public const string Servers = "servers";
    public const string AirDrop = "airdrop";
    public const string Network = "network";
    public const string Trash = "trash";
    public const string Remotes = "remotes";
    public const string Tags = "tags";

    /// <summary>Every item with its name, in the sidebar's order (the settings' switches).</summary>
    public static IReadOnlyList<(string Id, string Name)> All { get; } =
    [
        (Recents, "Recents"),
        (Shared, "Shared"),
        (Applications, "Applications"),
        (Desktop, "Desktop"),
        (Documents, "Documents"),
        (Downloads, "Downloads"),
        (ICloudDrive, "iCloud Drive"),
        (Home, "Home folder"),
        (HardDisks, "Hard disks"),
        (ExternalDisks, "External disks"),
        (CloudStorage, "Cloud storage"),
        (Devices, "Phones and cameras"),
        (Servers, "Connected servers"),
        (AirDrop, "AirDrop"),
        (Network, "Network"),
        (Trash, "Trash"),
        (Remotes, "Remotes"),
        (Tags, "Tags"),
    ];

    /// <summary>Whether the item is shown.</summary>
    public static bool Shows(AppSettings settings, string id) => !settings.MacSidebarHidden.Contains(id, StringComparer.Ordinal);

    /// <summary>Shows or leaves out the item.</summary>
    public static void Set(AppSettings settings, string id, bool shown)
    {
        settings.MacSidebarHidden.RemoveAll(h => h == id);
        if (!shown)
        {
            settings.MacSidebarHidden.Add(id);
        }
    }
}
