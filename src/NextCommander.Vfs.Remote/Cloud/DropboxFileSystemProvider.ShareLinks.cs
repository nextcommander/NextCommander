using System.Net;
using System.Text.Json.Nodes;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Cloud;

/// <summary>
/// Dropbox share links: create_shared_link_with_settings (public by default; a team's rules may make it a team link,
/// which the answer's visibility tells); a link that is already there is taken from list_shared_links.
/// </summary>
public sealed partial class DropboxFileSystemProvider
{
    protected override async Task<ShareLink> ShareAsync(CloudClient client, VfsPath path, CancellationToken ct)
    {
        var apiPath = ApiPath(path.Path);
        JsonNode? link;
        using (var response = await RpcAsync(client, "/sharing/create_shared_link_with_settings", new JsonObject { ["path"] = apiPath }, ct).ConfigureAwait(false))
        {
            if (response.IsSuccessStatusCode)
            {
                link = await ReadJsonAsync(response, ct).ConfigureAwait(false);
            }
            else
            {
                var error = await ErrorOf(response, path.Path).ConfigureAwait(false);
                if (error.ErrorCode?.Contains("shared_link_already_exists", StringComparison.Ordinal) != true)
                {
                    throw error.ErrorCode?.Contains("missing_scope", StringComparison.Ordinal) == true
                        ? new UnauthorizedAccessException("Dropbox: the app may not share files. Give it the permission sharing.write in the Dropbox App Console, then sign in again.", error)
                        : error;
                }
                link = await ExistingAsync(client, apiPath, path, ct).ConfigureAwait(false);
            }
        }
        var url = link?["url"]?.GetValue<string>() ?? throw new HttpStatusException(HttpStatusCode.NotFound, $"{path.Path}: Dropbox gave no link.");
        var visibility = link["link_permissions"]?["resolved_visibility"]?[".tag"]?.GetValue<string>();
        DateTimeOffset? expires = DateTimeOffset.TryParse(link["expires"]?.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var e) ? e : null;
        return new ShareLink(path, url, expires, visibility is "team_only" or "team_and_password");
    }

    private async Task<JsonNode?> ExistingAsync(CloudClient client, string apiPath, VfsPath path, CancellationToken ct)
    {
        using var response = await RpcAsync(client, "/sharing/list_shared_links", new JsonObject { ["path"] = apiPath, ["direct_only"] = true }, ct).ConfigureAwait(false);
        await EnsureAsync(response, path.Path).ConfigureAwait(false);
        return (await ReadJsonAsync(response, ct).ConfigureAwait(false))?["links"]?.AsArray().FirstOrDefault();
    }
}
