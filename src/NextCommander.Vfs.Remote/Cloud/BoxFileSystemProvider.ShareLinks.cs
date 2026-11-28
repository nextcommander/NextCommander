using System.Net;
using System.Text.Json.Nodes;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Cloud;

/// <summary>Box share links: the item's shared link with access "open"; refused by the enterprise's rules, "company".</summary>
public sealed partial class BoxFileSystemProvider
{
    protected override async Task<ShareLink> ShareAsync(CloudClient client, VfsPath path, CancellationToken ct)
    {
        var item = await RequireAsync(client, path, ct).ConfigureAwait(false);
        var uri = ApiBase + Kind(item.IsFolder) + Uri.EscapeDataString(item.Id) + "?fields=shared_link";
        HttpRequestMessage Request(string access) =>
            new(HttpMethod.Put, uri) { Content = JsonContent(new JsonObject { ["shared_link"] = new JsonObject { ["access"] = access } }) };

        var organizationOnly = false;
        var response = await client.SendAsync(() => Request("open"), ct).ConfigureAwait(false);
        try
        {
            if (Refused(response))
            {
                response.Dispose();
                response = await client.SendAsync(() => Request("company"), ct).ConfigureAwait(false);
                organizationOnly = true;
            }
            await EnsureAsync(response, path.Path).ConfigureAwait(false);
            var link = (await ReadJsonAsync(response, ct).ConfigureAwait(false))?["shared_link"];
            var url = link?["url"]?.GetValue<string>() ?? throw new HttpStatusException(HttpStatusCode.NotFound, $"{path.Path}: Box gave no link.");
            organizationOnly = link["effective_access"]?.GetValue<string>() is { } effective ? effective != "open" : organizationOnly;
            return new ShareLink(path, url, null, organizationOnly);
        }
        finally
        {
            response.Dispose();
        }
    }
}
