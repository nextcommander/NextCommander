using Avalonia.Input.Platform;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_CopyShareLink (Files > Copy share link...; user's request, 28 November 2026): links of the selected items that
/// others can open without the connection's login: S3 presigned URLs and Azure SAS for a chosen time, the cloud drives'
/// own view links. A window asks first and shows the links; they go to the clipboard one per line.
/// </summary>
public partial class MainWindowViewModel
{
    private async Task CopyShareLinkAsync()
    {
        var entries = ActivePanel.GetSelectedEntries();
        if (entries.Count == 0)
        {
            return;
        }
        var items = new List<(VfsEntry Entry, IShareLinkSupport Support, ShareLinkKind Kind)>();
        foreach (var entry in entries)
        {
            IShareLinkSupport? support;
            try
            {
                support = _registry.Resolve(entry.Path) as IShareLinkSupport;
            }
            catch (NotSupportedException)
            {
                support = null;
            }
            var kind = support?.ShareLinkKindOf(entry.Path) ?? ShareLinkKind.None;
            if (kind == ShareLinkKind.Expiring && entry.IsDirectory)
            {
                kind = ShareLinkKind.None; // a signed address is one object's
            }
            if (kind != ShareLinkKind.None)
            {
                items.Add((entry, support!, kind));
            }
        }
        if (items.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Copy share link",
                "Share links are made for files on S3 and Azure (signed with the account key) and for files and folders on Google Drive, OneDrive, Dropbox and Box; the selected items have none.");
            return;
        }
        var request = new ShareLinkRequest(
            items.Select(i => i.Entry).ToList(),
            Expiring: items.Any(i => i.Kind == ShareLinkKind.Expiring),
            Public: items.Any(i => i.Kind == ShareLinkKind.Public),
            Skipped: entries.Count - items.Count,
            Lifetime: TimeSpan.FromHours(Math.Clamp(_settings.ShareLinkLifetimeHours, 1, (int)ShareLinks.MaxLifetime.TotalHours)),
            Create: async (lifetime, ct) =>
            {
                var links = new List<ShareLink>();
                var failures = new List<(VfsEntry Entry, string Error)>();
                foreach (var (entry, support, _) in items)
                {
                    try
                    {
                        links.Add(await support.CreateShareLinkAsync(entry.Path, lifetime, ct));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        failures.Add((entry, ex.Message));
                    }
                }
                return new ShareLinkOutcome(links, failures);
            },
            Copy: text => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask);
        if (await _dialogs.ShowShareLinkDialogAsync(request) is { } chosen)
        {
            _settings.ShareLinkLifetimeHours = (int)Math.Round(chosen.TotalHours);
        }
    }
}
