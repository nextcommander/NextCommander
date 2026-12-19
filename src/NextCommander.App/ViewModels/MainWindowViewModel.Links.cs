using System.Globalization;
using NextCommander.App.Services;
using NextCommander.Platform;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_CreateLink (user's request, 19 December 2026): a link to the local file or folder under the cursor
/// (<see cref="Links"/>): the kind from a list, then its place, in the other panel's folder when that is local (else
/// beside it); the panels are read again.
/// </summary>
public partial class MainWindowViewModel
{
    public static bool LinksAvailable(PanelViewModel panel) =>
        panel.CursorItem?.Entry is { Path.IsLocal: true, Name: not ".." } && panel.VirtualTitle is null;

    private static string KindText(LinkKind kind) => kind switch
    {
        LinkKind.Symbolic => "Symbolic link",
        LinkKind.SymbolicRelative => "Symbolic link (relative path)",
        LinkKind.Hard => "Hard link",
        _ => "Junction",
    };

    private static string KindDetail(LinkKind kind) => kind switch
    {
        LinkKind.Symbolic => "Holds the full path of the target",
        LinkKind.SymbolicRelative => "Holds the way from the link's folder: still works when both are moved together",
        LinkKind.Hard => "A second name of the same file on the same disk",
        _ => "A Windows link to a folder; no administrator rights needed",
    };

    public async Task CreateLinkAsync()
    {
        const string title = "Create link";
        var panel = ActivePanel;
        if (panel.CursorItem?.Entry is not { Path.IsLocal: true, Name: not ".." } entry)
        {
            await _dialogs.ShowMessageAsync(title, "Put the cursor on a file or folder of this computer.");
            return;
        }
        var kinds = Links.KindsFor(entry.IsDirectory);
        var chosen = await _dialogs.ShowQuickListAsync(string.Format(CultureInfo.CurrentCulture, "Link to {0}", entry.Name),
            [.. kinds.Select(k => new QuickListItem(KindText(k), KindDetail(k), k))]);
        if (chosen?.Item.Value is not LinkKind kind)
        {
            return;
        }
        var folder = OtherPanel.CurrentPath is { IsLocal: true } other && OtherPanel.VirtualTitle is null
            ? other.Path
            : Path.GetDirectoryName(entry.Path.Path)!;
        var suggested = Path.Combine(folder, entry.Name);
        if (Path.Exists(suggested))
        {
            suggested = Path.Combine(folder, string.Format(CultureInfo.CurrentCulture, "{0} - link", Path.GetFileNameWithoutExtension(entry.Name)) + Path.GetExtension(entry.Name));
        }
        var link = await _dialogs.PromptAsync(title, string.Format(CultureInfo.CurrentCulture, "{0} to {1}:", KindText(kind), entry.Path.Path), suggested, selectBaseName: true);
        if (string.IsNullOrWhiteSpace(link))
        {
            return;
        }
        try
        {
            var full = Path.IsPathRooted(link) ? link : Path.Combine(folder, link);
            await Task.Run(() => Links.Create(kind, full, entry.Path.Path));
            await panel.RefreshAsync();
            if (!ReferenceEquals(OtherPanel, panel))
            {
                await OtherPanel.RefreshAsync();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowMessageAsync(title, e.Message);
        }
    }
}
