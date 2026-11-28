using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;

namespace NextCommander.Core.Tests;

/// <summary>Share links of S3 (presigned URLs) and Azure (SAS); the cloud drives' are in <see cref="CloudDriveTests"/>.</summary>
public sealed class ShareLinkTests
{
    private const string AwsKey = "AKIAIOSFODNN7EXAMPLE";
    private const string AwsSecret = "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY";

    [Fact]
    public void S3_presigned_url_matches_the_aws_example()
    {
        // AWS documentation, "Authenticating Requests: Using Query Parameters": GET examplebucket/test.txt for a day
        var url = S3Signer.Presign(new Uri("https://examplebucket.s3.amazonaws.com/test.txt"), "us-east-1", AwsKey, AwsSecret, null,
            TimeSpan.FromSeconds(86400), new DateTime(2013, 5, 24, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal("https://examplebucket.s3.amazonaws.com/test.txt?X-Amz-Algorithm=AWS4-HMAC-SHA256"
            + "&X-Amz-Credential=AKIAIOSFODNN7EXAMPLE%2F20130524%2Fus-east-1%2Fs3%2Faws4_request&X-Amz-Date=20130524T000000Z"
            + "&X-Amz-Expires=86400&X-Amz-SignedHeaders=host"
            + "&X-Amz-Signature=aeeed9bbccd4d02ee5c0109b86d86835f995330da4c265957d157751f604d404", url.AbsoluteUri);
    }

    [Fact]
    public void S3_presigned_url_carries_the_session_token_and_at_most_seven_days()
    {
        var url = S3Signer.Presign(new Uri("https://s3.test/bucket/a%20b.txt?x-amz-request-payer=requester"), "eu-west-1", AwsKey, AwsSecret, "tok/en+=",
            TimeSpan.FromDays(30), new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc)).AbsoluteUri;
        Assert.StartsWith("https://s3.test/bucket/a%20b.txt?", url, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Expires=604800&", url, StringComparison.Ordinal);
        Assert.Contains("X-Amz-Security-Token=tok%2Fen%2B%3D", url, StringComparison.Ordinal);
        Assert.Contains("x-amz-request-payer=requester", url, StringComparison.Ordinal);
        Assert.Matches("&X-Amz-Signature=[0-9a-f]{64}$", url);
    }

    private static string Sign(string key, string text) =>
        Convert.ToBase64String(HMACSHA256.HashData(Convert.FromBase64String(key), Encoding.UTF8.GetBytes(text)));

    private static Dictionary<string, string> QueryOf(string query) =>
        query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));

    [Fact]
    public void Azure_service_sas_of_a_blob_and_a_file()
    {
        var key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
        var expires = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);

        var blob = QueryOf(AzureSigner.ServiceSas("acct", key, files: false, "docs", "a/b c.txt", expires));
        Assert.Equal(("2021-08-06", "b", "r", "2026-12-01T08:30:00Z", "https"), (blob["sv"], blob["sr"], blob["sp"], blob["se"], blob["spr"]));
        Assert.Equal(Sign(key, "r\n\n2026-12-01T08:30:00Z\n/blob/acct/docs/a/b c.txt\n\n\nhttps\n2021-08-06\nb\n\n\n\n\n\n\n"), blob["sig"]);

        var file = QueryOf(AzureSigner.ServiceSas("acct", key, files: true, "share", "dir/f.txt", expires, "https,http"));
        Assert.Equal(("f", "https,http"), (file["sr"], file["spr"]));
        Assert.Equal(Sign(key, "r\n\n2026-12-01T08:30:00Z\n/file/acct/share/dir/f.txt\n\n\nhttps,http\n2021-08-06\n\n\n\n\n"), file["sig"]);
    }

    [Fact]
    public void Azure_user_delegation_sas_of_a_blob()
    {
        var value = Convert.ToBase64String(new byte[32]);
        var key = new AzureSigner.UserDelegationKey("oid-1", "tid-1", "2026-11-28T10:00:00Z", "2026-11-29T10:00:00Z", "b", "2022-11-02", value);
        var sas = QueryOf(AzureSigner.UserDelegationSas("acct", key, "docs", "a.txt", new DateTime(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(("oid-1", "tid-1", "b", "2022-11-02"), (sas["skoid"], sas["sktid"], sas["sks"], sas["skv"]));
        Assert.Equal(Sign(value, "r\n\n2026-11-29T10:00:00Z\n/blob/acct/docs/a.txt\noid-1\ntid-1\n2026-11-28T10:00:00Z\n2026-11-29T10:00:00Z\nb\n2022-11-02"
            + "\n\n\n\n\nhttps\n2021-08-06\nb\n\n\n\n\n\n\n"), sas["sig"]);
    }

    /// <summary>Answers the connection check of an Azure Files account (list shares) and nothing else.</summary>
    private sealed class ListOnly : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(new XDocument(new XElement("EnumerationResults", new XElement("Shares"))).ToString(), Encoding.UTF8, "application/xml"),
            });
    }

    private static AzureFilesFileSystemProvider AzureFiles(string secret, bool entra = false) => new(new RemoteHooks
    {
        GetPassword = (_, retry) => Task.FromResult<string?>(retry ? null : secret),
        ResolveConnection = (scheme, authority) =>
        {
            var c = RemoteConnection.FromAuthority(scheme, authority);
            c.AzureEntraId = entra;
            return c;
        },
    }) { HandlerFactory = () => new ListOnly() };

    private static VfsPath Azure(string path) => VfsPath.Create("azfile", "acct@acct.file.core.windows.net", path);

    [Fact]
    public async Task Azure_files_link_signed_with_the_account_key()
    {
        var key = Convert.ToBase64String(new byte[32]);
        await using var provider = AzureFiles(key);
        Assert.Equal(ShareLinkKind.Expiring, provider.ShareLinkKindOf(Azure("/share/dir/f.txt")));
        Assert.Equal(ShareLinkKind.None, provider.ShareLinkKindOf(Azure("/share")));

        var before = DateTimeOffset.UtcNow;
        var link = await provider.CreateShareLinkAsync(Azure("/share/dir/f.txt"), TimeSpan.FromDays(1), CancellationToken.None);
        Assert.StartsWith("https://acct.file.core.windows.net/share/dir/f.txt?sv=", link.Url, StringComparison.Ordinal);
        var query = QueryOf(new Uri(link.Url).Query);
        Assert.Equal(("f", "r"), (query["sr"], query["sp"]));
        Assert.InRange(link.Expires!.Value, before.AddDays(1).AddMinutes(-1), before.AddDays(1).AddMinutes(1));
        Assert.Equal(Sign(key, $"r\n\n{query["se"]}\n/file/acct/share/dir/f.txt\n\n\nhttps\n2021-08-06\n\n\n\n\n"), query["sig"]);
    }

    [Fact]
    public async Task Azure_connection_with_its_own_sas_or_entra_id_on_files_makes_no_link()
    {
        await using var sas = AzureFiles("sv=2021-08-06&ss=f&sp=rwdl&sig=abc");
        var error = await Assert.ThrowsAsync<NotSupportedException>(() => sas.CreateShareLinkAsync(Azure("/share/f.txt"), TimeSpan.FromHours(1), CancellationToken.None));
        Assert.Contains("account key", error.Message, StringComparison.Ordinal);

        await using var entra = AzureFiles(string.Empty, entra: true);
        Assert.Equal(ShareLinkKind.None, entra.ShareLinkKindOf(Azure("/share/f.txt")));
    }

    [Fact]
    public void Lifetime_is_clamped()
    {
        Assert.Equal(TimeSpan.FromDays(7), ShareLinks.Clamp(TimeSpan.FromDays(9)));
        Assert.Equal(TimeSpan.FromMinutes(1), ShareLinks.Clamp(TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromHours(5), ShareLinks.Clamp(TimeSpan.FromHours(5)));
    }
}
