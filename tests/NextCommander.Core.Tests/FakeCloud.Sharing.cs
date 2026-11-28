using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Tests;

/// <summary>The sharing calls of the four services: public links, or organization links when <see cref="RefusePublicLinks"/>.</summary>
internal sealed partial class FakeCloud
{
    /// <summary>The account's rules allow no public links (the services answer 403 / 400 as they do).</summary>
    public bool RefusePublicLinks { get; set; }

    /// <summary>The links made: item id → (link, organization only).</summary>
    public Dictionary<string, (string Url, bool OrganizationOnly)> SharedLinks { get; } = [];

    /// <summary>Google's about.user.emailAddress (a Workspace domain makes the domain fallback possible).</summary>
    public string AccountEmail { get; set; } = "user@example.com";

    private HttpResponseMessage Refusal(HttpStatusCode status, JsonNode body) => Json(body, status);

    private HttpResponseMessage? Share(HttpRequestMessage request, Uri url, byte[] body)
    {
        var path = Uri.UnescapeDataString(url.AbsolutePath);
        var json = body.Length > 0 && request.Content?.Headers.ContentType?.MediaType == "application/json" ? JsonNode.Parse(body) : null;
        // Google
        if (url.Host == "g.test" && path == "/drive/v3/about")
        {
            return Json(new JsonObject { ["user"] = new JsonObject { ["emailAddress"] = AccountEmail } });
        }
        if (url.Host == "g.test" && Regex.Match(path, "^/drive/v3/files/([^/]+)/permissions$") is { Success: true } permission && request.Method == HttpMethod.Post)
        {
            Assert.Contains("supportsAllDrives=true", url.Query, StringComparison.Ordinal);
            var id = permission.Groups[1].Value;
            var type = json!["type"]!.GetValue<string>();
            Assert.Equal("reader", json["role"]!.GetValue<string>());
            if (type == "anyone" && RefusePublicLinks)
            {
                return Refusal(HttpStatusCode.Forbidden, new JsonObject { ["error"] = new JsonObject { ["message"] = "Sharing outside the domain is not allowed", ["errors"] = new JsonArray(new JsonObject { ["reason"] = "publishOutNotPermitted" }) } });
            }
            if (type == "domain")
            {
                Assert.Equal(AccountEmail[(AccountEmail.IndexOf('@') + 1)..], json["domain"]!.GetValue<string>());
            }
            SharedLinks[id] = ($"https://drive.test/file/d/{id}/view", type == "domain");
            return Json(new JsonObject { ["id"] = "perm1" });
        }
        if (url.Host == "g.test" && url.Query.Contains("fields=webViewLink", StringComparison.Ordinal) && Regex.Match(path, "^/drive/v3/files/([^/]+)$") is { Success: true } file)
        {
            var id = file.Groups[1].Value;
            return Json(new JsonObject { ["webViewLink"] = $"https://drive.test/file/d/{id}/view" });
        }
        // OneDrive: .../root:/a/b:/createLink
        if (url.Host == "graph.test" && path.EndsWith(":/createLink", StringComparison.Ordinal) && request.Method == HttpMethod.Post)
        {
            var itemPath = path[(path.IndexOf("/root:", StringComparison.Ordinal) + 6)..^":/createLink".Length];
            var scope = json!["scope"]!.GetValue<string>();
            Assert.Equal("view", json["type"]!.GetValue<string>());
            if (ByPath(itemPath) is not { } node)
            {
                return Refusal(HttpStatusCode.NotFound, new JsonObject { ["error"] = new JsonObject { ["code"] = "itemNotFound", ["message"] = "Item not found" } });
            }
            if (scope == "anonymous" && RefusePublicLinks)
            {
                return Refusal(HttpStatusCode.Forbidden, new JsonObject { ["error"] = new JsonObject { ["code"] = "accessDenied", ["message"] = "Anonymous links are disabled" } });
            }
            var link = $"https://1drv.test/{scope}/{node.Id}";
            SharedLinks[node.Id] = (link, scope == "organization");
            return Json(new JsonObject { ["link"] = new JsonObject { ["webUrl"] = link, ["scope"] = scope } }, HttpStatusCode.Created);
        }
        // Dropbox
        if (url.Host == "api.dbx.test" && path is "/2/sharing/create_shared_link_with_settings" or "/2/sharing/list_shared_links")
        {
            var itemPath = json!["path"]!.GetValue<string>();
            if (ByPath(itemPath) is not { } node)
            {
                return DropboxError("path/not_found/..");
            }
            var known = SharedLinks.TryGetValue(node.Id, out var existing);
            if (path.EndsWith("list_shared_links", StringComparison.Ordinal))
            {
                Assert.True(json["direct_only"]!.GetValue<bool>());
                return Json(new JsonObject { ["links"] = known ? new JsonArray(DropboxLink(existing.Url, existing.OrganizationOnly)) : new JsonArray() });
            }
            if (known)
            {
                return DropboxError("shared_link_already_exists/metadata/..");
            }
            var link = $"https://dbx.test/s/{node.Id}/{node.Name}?dl=0";
            SharedLinks[node.Id] = (link, RefusePublicLinks); // a team's rule makes the link a team link
            return Json(DropboxLink(link, RefusePublicLinks));
        }
        // Box
        if (url.Host == "box.test" && request.Method == HttpMethod.Put && url.Query.Contains("fields=shared_link", StringComparison.Ordinal)
            && Regex.Match(path, "^/2.0/(files|folders)/([^/]+)$") is { Success: true } box)
        {
            if (BoxNode(box.Groups[2].Value) is not { } node)
            {
                return BoxError(HttpStatusCode.NotFound, "not_found");
            }
            var access = json!["shared_link"]!["access"]!.GetValue<string>();
            if (access == "open" && RefusePublicLinks)
            {
                return BoxError(HttpStatusCode.BadRequest, "bad_request");
            }
            var link = $"https://box.test/s/{node.Id}";
            SharedLinks[node.Id] = (link, access != "open");
            return Json(new JsonObject { ["id"] = node.Id, ["shared_link"] = new JsonObject { ["url"] = link, ["access"] = access, ["effective_access"] = access } });
        }
        return null;
    }

    private static JsonObject DropboxLink(string url, bool team) => new()
    {
        [".tag"] = "file", ["url"] = url,
        ["link_permissions"] = new JsonObject { ["resolved_visibility"] = new JsonObject { [".tag"] = team ? "team_only" : "public" } },
    };
}
