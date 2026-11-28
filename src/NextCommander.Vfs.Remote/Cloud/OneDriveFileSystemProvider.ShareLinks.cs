using System.Net;
using System.Text.Json.Nodes;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Cloud;

/// <summary>
/// OneDrive / SharePoint share links: Graph createLink, a view link for anyone; refused (a work account whose
/// organization allows no anonymous links), one for the organization.
/// </summary>
public sealed partial class OneDriveFileSystemProvider
{
    protected override async Task<ShareLink> ShareAsync(CloudClient client, VfsPath path, CancellationToken ct)
    {
        var location = await LocateAsync(client, path, ct).ConfigureAwait(false);
        if (location.Kind != Kind.Drive)
        {
            throw new NotSupportedException($"OneDrive: SharePoint sites are not shared from here: {path.Path}");
        }
        var uri = ItemUri(location.DriveBase, location.Path, "createLink");
        HttpRequestMessage Request(string scope) => new(HttpMethod.Post, uri) { Content = JsonContent(new JsonObject { ["type"] = "view", ["scope"] = scope }) };

        using var response = await client.SendAsync(() => Request("anonymous"), ct).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return new ShareLink(path, await LinkOf(response, path, ct).ConfigureAwait(false), null, false);
        }
        if (!Refused(response))
        {
            await EnsureAsync(response, path.Path).ConfigureAwait(false);
        }
        var refusal = await ErrorOf(response, path.Path).ConfigureAwait(false);
        using var second = await client.SendAsync(() => Request("organization"), ct).ConfigureAwait(false);
        if (!second.IsSuccessStatusCode)
        {
            throw refusal; // a personal account knows no organization links: the first answer says more
        }
        return new ShareLink(path, await LinkOf(second, path, ct).ConfigureAwait(false), null, true);
    }

    private static async Task<string> LinkOf(HttpResponseMessage response, VfsPath path, CancellationToken ct) =>
        (await ReadJsonAsync(response, ct).ConfigureAwait(false))?["link"]?["webUrl"]?.GetValue<string>()
            ?? throw new HttpStatusException(HttpStatusCode.NotFound, $"{path.Path}: OneDrive gave no link.");
}
