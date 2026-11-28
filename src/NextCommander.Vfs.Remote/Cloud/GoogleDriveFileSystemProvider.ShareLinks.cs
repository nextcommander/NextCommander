using System.Net;
using System.Text.Json.Nodes;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Cloud;

/// <summary>
/// Google Drive share links: a reader permission for anyone with the link; refused (a Workspace that does not share
/// outside), one for the account's domain. The link is the item's webViewLink.
/// </summary>
public sealed partial class GoogleDriveFileSystemProvider
{
    /// <summary>Not the virtual folders "Shared with me" / "Shared drives" themselves.</summary>
    public override ShareLinkKind ShareLinkKindOf(VfsPath path) =>
        Relative(path.Path) is SharedWithMeFolder or SharedDrivesFolder ? ShareLinkKind.None : base.ShareLinkKindOf(path);

    protected override async Task<ShareLink> ShareAsync(CloudClient client, VfsPath path, CancellationToken ct)
    {
        var id = await RequireIdAsync(client, path, ct).ConfigureAwait(false);
        if (IsVirtual(id))
        {
            throw new NotSupportedException($"Google Drive: this folder cannot be shared: {path.Path}");
        }
        var permissions = ApiBase + "/files/" + Uri.EscapeDataString(id) + "/permissions?" + AllDrives;
        var organizationOnly = false;
        using (var response = await client.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, permissions)
            { Content = JsonContent(new JsonObject { ["role"] = "reader", ["type"] = "anyone" }) }, ct).ConfigureAwait(false))
        {
            if (Refused(response) && await DomainAsync(client, ct).ConfigureAwait(false) is { } domain)
            {
                using var second = await client.SendAsync(() => new HttpRequestMessage(HttpMethod.Post, permissions)
                    { Content = JsonContent(new JsonObject { ["role"] = "reader", ["type"] = "domain", ["domain"] = domain }) }, ct).ConfigureAwait(false);
                await EnsureAsync(second, path.Path).ConfigureAwait(false);
                organizationOnly = true;
            }
            else
            {
                await EnsureAsync(response, path.Path).ConfigureAwait(false);
            }
        }
        using var item = await client.SendAsync(() => new HttpRequestMessage(HttpMethod.Get,
            ApiBase + "/files/" + Uri.EscapeDataString(id) + "?" + AllDrives + "&fields=webViewLink"), ct).ConfigureAwait(false);
        await EnsureAsync(item, path.Path).ConfigureAwait(false);
        var link = (await ReadJsonAsync(item, ct).ConfigureAwait(false))?["webViewLink"]?.GetValue<string>()
            ?? throw new HttpStatusException(HttpStatusCode.NotFound, $"{path.Path}: Google Drive gave no link.");
        return new ShareLink(path, link, null, organizationOnly);
    }

    /// <summary>The domain of a Workspace account (null for a personal gmail.com / googlemail.com account).</summary>
    private async Task<string?> DomainAsync(CloudClient client, CancellationToken ct)
    {
        using var response = await client.SendAsync(() => new HttpRequestMessage(HttpMethod.Get, ApiBase + "/about?fields=user(emailAddress)"), ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }
        var mail = (await ReadJsonAsync(response, ct).ConfigureAwait(false))?["user"]?["emailAddress"]?.GetValue<string>();
        var at = mail?.LastIndexOf('@') ?? -1;
        var domain = at > 0 ? mail![(at + 1)..].ToLowerInvariant() : null;
        return domain is null or "gmail.com" or "googlemail.com" ? null : domain;
    }
}
