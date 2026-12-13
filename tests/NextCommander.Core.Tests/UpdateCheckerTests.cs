using System.Net;
using System.Text.Json;
using NextCommander.Core.Tools;

namespace NextCommander.Core.Tests;

public sealed class UpdateCheckerTests
{
    private sealed class FixedResponse(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    [Theory]
    [InlineData("v1.2", "1.2.0.0")]
    [InlineData("1.2.3-beta.1", "1.2.3.0")]
    [InlineData("release-2.0.1.7", "2.0.1.7")]
    [InlineData("3", "3.0.0.0")]
    public void Parses_versions(string text, string expected) => Assert.Equal(Version.Parse(expected), UpdateChecker.ParseVersion(text));

    [Fact]
    public void Reads_manifest_and_github_release()
    {
        var manifest = UpdateChecker.Parse("""{ "version": "1.4.0", "url": "https://example.com/dl", "notes": "Yenilikler" }""")!;
        Assert.Equal(new Version(1, 4, 0, 0), manifest.Version);
        Assert.Equal("https://example.com/dl", manifest.DownloadUrl);
        var github = UpdateChecker.Parse("""{ "tag_name": "v2.1.0", "html_url": "https://github.com/x/y/releases/tag/v2.1.0", "body": "notlar" }""")!;
        Assert.Equal(new Version(2, 1, 0, 0), github.Version);
        Assert.Equal("notlar", github.Notes);
        Assert.Null(UpdateChecker.Parse("""{ "name": "x" }"""));
        Assert.Null(UpdateChecker.Parse("not json"));
    }

    private const string GitHubRelease = """
        {
          "url": "https://api.github.com/repos/nextcommander/NextCommander/releases/1",
          "html_url": "https://github.com/nextcommander/NextCommander/releases/tag/v26.12.200",
          "tag_name": "v26.12.200",
          "assets": [
            { "name": "NextCommander-26.12.200-win-x64.zip", "browser_download_url": "https://github.com/dl/win-x64.zip" },
            { "name": "NextCommander-26.12.200-win-x64-setup.exe", "browser_download_url": "https://github.com/dl/win-x64-setup.exe" },
            { "name": "NextCommander-26.12.200-win-arm64-setup.exe", "browser_download_url": "https://github.com/dl/win-arm64-setup.exe" },
            { "name": "NextCommander-26.12.200-osx-arm64.dmg", "browser_download_url": "https://github.com/dl/osx-arm64.dmg" },
            { "name": "NextCommander-26.12.200-linux-x64.deb", "browser_download_url": "https://github.com/dl/linux-x64.deb" }
          ]
        }
        """;

    [Theory]
    [InlineData("win", "x64", "https://github.com/dl/win-x64-setup.exe")]
    [InlineData("win", "arm64", "https://github.com/dl/win-arm64-setup.exe")]
    [InlineData("osx", "arm64", "https://github.com/dl/osx-arm64.dmg")]
    [InlineData("osx", "x64", "https://github.com/nextcommander/NextCommander/releases/tag/v26.12.200")]
    [InlineData("linux", "x64", "https://github.com/nextcommander/NextCommander/releases/tag/v26.12.200")]
    public void A_github_release_gives_the_installer_or_its_page_never_the_api_address(string platform, string architecture, string expected) =>
        Assert.Equal(expected, UpdateChecker.Parse(GitHubRelease, platform, architecture)!.DownloadUrl);

    [Theory]
    [InlineData("file:///C:/x/setup.exe")]
    [InlineData(@"\\server\share\setup.exe")]
    [InlineData(@"C:\x\setup.exe")]
    [InlineData("/etc/passwd")]
    [InlineData("http://updates.example/setup.exe")]
    [InlineData("ms-settings:windowsupdate")]
    [InlineData("javascript:alert(1)")]
    public void A_manifest_download_that_is_not_https_is_dropped_but_the_version_is_still_reported(string url)
    {
        var info = UpdateChecker.Parse($$"""{ "version": "1.4.0", "url": {{JsonSerializer.Serialize(url)}} }""")!;

        Assert.Equal(new Version(1, 4, 0, 0), info.Version);
        Assert.Null(info.DownloadUrl);
    }

    [Fact]
    public void A_manifest_falls_back_to_a_secure_page_and_an_https_address_is_kept()
    {
        Assert.Equal("https://example.com/dl", UpdateChecker.Parse("""{ "version": "1.4.0", "url": "https://example.com/dl" }""")!.DownloadUrl);
        Assert.Equal("https://example.com/page", UpdateChecker.Parse("""{ "version": "1.4.0", "url": "file:///x.exe", "html_url": "https://example.com/page" }""")!.DownloadUrl);
        Assert.Null(UpdateChecker.Parse("""{ "tag_name": "v2.0.0", "html_url": "http://github.example/rel" }""")!.DownloadUrl);
    }

    [Fact]
    public void A_github_installer_over_http_falls_back_to_the_release_page()
    {
        var json = """
            {
              "tag_name": "v26.12.200",
              "html_url": "https://github.com/nextcommander/NextCommander/releases/tag/v26.12.200",
              "assets": [ { "name": "NextCommander-26.12.200-win-x64-setup.exe", "browser_download_url": "http://evil.example/setup.exe" } ]
            }
            """;

        Assert.Equal("https://github.com/nextcommander/NextCommander/releases/tag/v26.12.200", UpdateChecker.Parse(json, "win", "x64")!.DownloadUrl);
    }

    [Theory]
    [InlineData("https://github.com/x/y/releases", true)]
    [InlineData("HTTPS://github.com/x", true)]
    [InlineData("http://github.com/x", false)]
    [InlineData("file:///C:/x.exe", false)]
    [InlineData(@"C:\x.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_absolute_https_addresses_are_secure(string? url, bool expected) => Assert.Equal(expected, UpdateChecker.IsSecureUrl(url));

    [Theory]
    [InlineData("https://example.com/a", true)]
    [InlineData("http://example.com/a", true)]
    [InlineData("file:///C:/x.exe", false)]
    [InlineData(@"\\server\share", false)]
    [InlineData("ms-settings:privacy", false)]
    [InlineData(@"C:\Windows\notepad.exe", false)]
    [InlineData(null, false)]
    public void Only_web_addresses_are_opened_for_a_url(string? url, bool expected) => Assert.Equal(expected, NextCommander.Platform.WebAddresses.IsWeb(url));

    [Fact]
    public async Task The_update_address_itself_must_be_https()
    {
        using var client = new HttpClient(new FixedResponse(HttpStatusCode.OK, """{ "version": "9.0" }"""));

        await Assert.ThrowsAsync<IOException>(() => UpdateChecker.CheckAsync(new Uri("http://updates.example/latest.json"), new Version(1, 0), client, CancellationToken.None));
        Assert.NotNull(await UpdateChecker.CheckAsync(new Uri("https://updates.example/latest.json"), new Version(1, 0), client, CancellationToken.None));
    }

    [Fact]
    public async Task Reports_only_newer_versions()
    {
        var address = new Uri("https://updates.example/latest.json");
        using var newer = new HttpClient(new FixedResponse(HttpStatusCode.OK, """{ "version": "1.1" }"""));
        Assert.NotNull(await UpdateChecker.CheckAsync(address, new Version(1, 0, 5), newer, CancellationToken.None));
        Assert.Null(await UpdateChecker.CheckAsync(address, new Version(1, 1), newer, CancellationToken.None));
        Assert.Null(await UpdateChecker.CheckAsync(address, new Version(1, 2, 0, 0), newer, CancellationToken.None));

        // the project's GitHub releases: the tag "v26.11.500" against the program's 26.11.488 (the numeric version, no leading zeros)
        using var github = new HttpClient(new FixedResponse(HttpStatusCode.OK, """{ "tag_name": "v26.11.500", "html_url": "https://github.com/nextcommander/NextCommander/releases/tag/v26.11.500" }"""));
        var release = await UpdateChecker.CheckAsync(new Uri(NextCommander.Core.Config.AppSettings.DefaultUpdateCheckUrl), new Version(26, 11, 488), github, CancellationToken.None);
        Assert.Equal(new Version(26, 11, 500, 0), release!.Version); // versions are compared with four parts
        Assert.Null(await UpdateChecker.CheckAsync(new Uri(NextCommander.Core.Config.AppSettings.DefaultUpdateCheckUrl), new Version(26, 12, 0), github, CancellationToken.None));

        using var failing = new HttpClient(new FixedResponse(HttpStatusCode.NotFound, ""));
        await Assert.ThrowsAsync<IOException>(() => UpdateChecker.CheckAsync(address, new Version(1, 0), failing, CancellationToken.None));
        using var garbage = new HttpClient(new FixedResponse(HttpStatusCode.OK, "<html>"));
        await Assert.ThrowsAsync<IOException>(() => UpdateChecker.CheckAsync(address, new Version(1, 0), garbage, CancellationToken.None));
    }
}
