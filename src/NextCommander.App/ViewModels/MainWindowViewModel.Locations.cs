using System.Globalization;
using NextCommander.Core.Config;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>The tabs of a panel's Locations list.</summary>
public enum LocationsTab
{
    Favorites,
    Recent,
    Frequent,
}

/// <summary>A folder of the Locations list: its name, its path, a note (when, how often) and how to open it.</summary>
/// <remarks><paramref name="Hotlist"/>: the hotlist entry of a favorite (the sidebar moves and removes it).</remarks>
public sealed record LocationEntry(string Name, string PathText, string Meta, bool IsFavorite, Func<Task> Open, HotlistEntry? Hotlist = null);

/// <summary>
/// The Locations button of the path row (the user's template, 2 December 2026): the favorites (the folders of the
/// hotlist), the folders the panel was in lately and the most frequently used ones in one list, and the star that adds
/// the panel's folder to the favorites or takes it out.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The folders of one tab of the Locations list for <paramref name="panel"/>.</summary>
    public IReadOnlyList<LocationEntry> Locations(PanelViewModel panel, LocationsTab tab)
    {
        var now = DateTime.Now;
        switch (tab)
        {
            case LocationsTab.Favorites:
                return [.. _settings.Hotlist.Where(h => h.IsFolder() && !string.IsNullOrWhiteSpace(h.Path)).Select(h =>
                {
                    var hot = h;
                    var text = ExpandHotlistPath(hot.Path).Trim();
                    var shown = VfsPath.TryParse(text, out var parsed) && parsed is not null ? parsed.ToDisplayString() : text;
                    return new LocationEntry(HotlistEntry.Plain(hot.Leaf()), shown, string.Empty, true, () => NavigateToHotlistEntryAsync(hot), hot);
                })];
            case LocationsTab.Recent:
                return [.. panel.History.Where(p => p != panel.CurrentPath).Select(p =>
                {
                    var path = p;
                    var visit = _frequent.Find(p.ToString())?.LastVisit;
                    return new LocationEntry(LeafOf(path), path.ToDisplayString(), visit is { } when ? Ago(when, now) : string.Empty,
                        IsFavorite(path), () => panel.NavigateAsync(path));
                })];
            default:
                var list = new List<LocationEntry>();
                foreach (var (raw, score) in _frequent.Top(Math.Max(1, _settings.FrequentMaxShown), now))
                {
                    if (VfsPath.TryParse(raw, out var parsed) && parsed is { } path)
                    {
                        list.Add(new LocationEntry(LeafOf(path), path.ToDisplayString(), score.ToString("0.0", CultureInfo.CurrentCulture),
                            IsFavorite(path), () => panel.NavigateAsync(path)));
                    }
                }
                return list;
        }
    }

    /// <summary>Whether a folder of the hotlist leads to <paramref name="path"/>.</summary>
    public bool IsFavorite(VfsPath? path) => path is not null && FavoritesOf(path).Any();

    /// <summary>
    /// The star of the path row: the panel's folder into the hotlist (its name, at the top level), or every hotlist entry
    /// leading to it out of it. Saved at once.
    /// </summary>
    public void ToggleFavorite(PanelViewModel panel)
    {
        if (panel.CurrentPath is not { } path)
        {
            return;
        }
        var entries = FavoritesOf(path).ToList();
        if (entries.Count > 0)
        {
            foreach (var entry in entries)
            {
                _settings.Hotlist.Remove(entry);
            }
        }
        else
        {
            var name = path.IsRoot ? path.ToDisplayString() : path.Name;
            // "&" is the menu key mark of a hotlist name
            _settings.Hotlist.Add(new HotlistEntry { Name = name.Replace("&", "&&", StringComparison.Ordinal).Replace("/", "-", StringComparison.Ordinal), Path = HotlistText(path) });
        }
        SaveSettings();
        HotlistChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Adds a folder to the favorites (the sidebar's drop, user's request 20 December 2026) before the favorite
    /// <paramref name="before"/>, else at the end; a folder that is a favorite already is moved there. Saved at once.
    /// </summary>
    public void AddFavorite(VfsPath path, HotlistEntry? before = null)
    {
        var existing = FavoritesOf(path).FirstOrDefault();
        if (existing is not null)
        {
            MoveFavorite(existing, before);
            return;
        }
        var name = path.IsRoot ? path.ToDisplayString() : path.Name;
        var entry = new HotlistEntry { Name = name.Replace("&", "&&", StringComparison.Ordinal).Replace("/", "-", StringComparison.Ordinal), Path = HotlistText(path) };
        var at = before is null ? -1 : _settings.Hotlist.IndexOf(before);
        _settings.Hotlist.Insert(at < 0 ? _settings.Hotlist.Count : at, entry);
        SaveSettings();
        HotlistChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves a favorite before <paramref name="before"/>, else to the end (the sidebar's drag). Saved at once.</summary>
    public void MoveFavorite(HotlistEntry entry, HotlistEntry? before)
    {
        if (ReferenceEquals(entry, before) || !_settings.Hotlist.Remove(entry))
        {
            return;
        }
        var at = before is null ? -1 : _settings.Hotlist.IndexOf(before);
        _settings.Hotlist.Insert(at < 0 ? _settings.Hotlist.Count : at, entry);
        SaveSettings();
        HotlistChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes a favorite out of the hotlist (the sidebar's Remove from Sidebar). Saved at once.</summary>
    public void RemoveFavorite(HotlistEntry entry)
    {
        if (_settings.Hotlist.Remove(entry))
        {
            SaveSettings();
            HotlistChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Leaves an item out of the macOS sidebar (<see cref="MacSidebarItems"/>), as its Remove from Sidebar. Saved at once.</summary>
    public void HideSidebarItem(string id)
    {
        MacSidebarItems.Set(_settings, id, shown: false);
        SaveSettings();
        HotlistChanged?.Invoke(this, EventArgs.Empty); // the sidebar is made again
    }

    /// <summary>The hotlist entries whose folder is <paramref name="path"/>.</summary>
    private IEnumerable<HotlistEntry> FavoritesOf(VfsPath path)
    {
        var key = Comparable(path.ToDisplayString());
        return _settings.Hotlist.Where(h => h.IsFolder() && !string.IsNullOrWhiteSpace(h.Path)
            && VfsPath.TryParse(ExpandHotlistPath(h.Path).Trim(), out var parsed) && parsed is not null
            && Comparable(parsed.ToDisplayString()) == key);
    }

    private static string Comparable(string text)
    {
        var trimmed = text.Length > 1 ? text.TrimEnd('/', '\\') : text;
        if (trimmed.Length == 2 && trimmed[1] == ':')
        {
            trimmed += "\\"; // a drive's root
        }
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? trimmed.ToUpperInvariant() : trimmed;
    }

    /// <summary>A folder as the hotlist keeps it: below the program folder relative to it (portable installs).</summary>
    private static string HotlistText(VfsPath path)
    {
        var text = path.ToDisplayString();
        var appDir = AppContext.BaseDirectory.TrimEnd('/', '\\');
        return path.IsLocal && text.StartsWith(appDir, StringComparison.OrdinalIgnoreCase) ? "%NC_PATH%" + text[appDir.Length..] : text;
    }

    private static string LeafOf(VfsPath path) => path.IsRoot || string.IsNullOrEmpty(path.Name) ? path.ToDisplayString() : path.Name;

    /// <summary>"Just now", "5 min ago", "2 h ago", "Yesterday", "3 days ago", else the date (the folder history's texts).</summary>
    public static string Ago(DateTime when, DateTime now)
    {
        var span = now - when;
        if (span < TimeSpan.FromMinutes(1))
        {
            return Localizer.T("Just now");
        }
        if (span < TimeSpan.FromHours(1))
        {
            return Localizer.T("{0} min ago").Replace("{0}", ((int)span.TotalMinutes).ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);
        }
        if (when.Date == now.Date)
        {
            return Localizer.T("{0} h ago").Replace("{0}", ((int)span.TotalHours).ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);
        }
        var days = (now.Date - when.Date).Days;
        return days switch
        {
            1 => Localizer.T("Yesterday"),
            < 7 => Localizer.T("{0} days ago").Replace("{0}", days.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal),
            _ => when.ToString("d", CultureInfo.CurrentCulture),
        };
    }
}
