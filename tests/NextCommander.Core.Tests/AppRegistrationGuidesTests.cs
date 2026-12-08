using System.Text.Json;
using NextCommander.Core.Config;
using NextCommander.Core.Plugins;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;
using NextCommander.Vfs.Remote.Cloud;

namespace NextCommander.Core.Tests;

/// <summary>The guides to the services' own application ids and tokens (user's request, 28 November 2026).</summary>
public sealed class AppRegistrationGuidesTests
{
    private static readonly JsonSerializerOptions s_enumsAsText = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    [Fact]
    public void Every_guide_has_its_console_and_steps_and_the_redirect_address_the_sign_in_uses()
    {
        foreach (var service in Enum.GetValues<AppRegistrationService>())
        {
            var guide = AppRegistrationGuides.For(service);
            Assert.StartsWith("https://", guide.ConsoleUrl, StringComparison.Ordinal);
            Assert.NotEmpty(guide.Steps);
            Assert.True(guide.LooksValid(guide.IdExample) || guide.IdPattern is null, service.ToString());
        }
        Assert.Equal(AppRegistrationGuides.RedirectUri, OAuthService.Dropbox.RedirectUri);
        Assert.Equal(AppRegistrationGuides.RedirectUri, OAuthService.Box.RedirectUri);
        Assert.Equal(AppRegistrationGuides.RedirectUri, OAuthService.Microsoft.RedirectUri);
        Assert.Equal(AppRegistrationGuides.GoogleRedirectUri, OAuthService.Google.RedirectUri);
        foreach (var service in new[] { AppRegistrationService.Dropbox, AppRegistrationService.Box })
        {
            Assert.Contains(AppRegistrationGuides.For(service).Steps, s => s.Copy == AppRegistrationGuides.RedirectUri);
        }
        Assert.True(AppRegistrationGuides.For(AppRegistrationService.GoogleDrive).NeedsSecret);
        Assert.True(AppRegistrationGuides.For(AppRegistrationService.Box).NeedsSecret);
        Assert.False(AppRegistrationGuides.For(AppRegistrationService.OneDrive).NeedsSecret);
        Assert.True(AppRegistrationGuides.For(AppRegistrationService.AzureEntra).Optional);
        Assert.Contains(AppRegistrationGuides.For(AppRegistrationService.Dropbox).Steps, s => s.Copy?.Contains("sharing.write", StringComparison.Ordinal) == true);
        Assert.Contains(AppRegistrationGuides.For(AppRegistrationService.OneDrive, sharePoint: true).Steps, s => s.Copy?.Contains("Sites.Read.All", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void A_connection_gets_the_guide_of_its_type()
    {
        Assert.Equal(AppRegistrationService.OneDrive, AppRegistrationGuides.For(new RemoteConnection { Protocol = RemoteProtocol.OneDrive })!.Service);
        Assert.Null(AppRegistrationGuides.For(new RemoteConnection { Protocol = RemoteProtocol.AzureBlob }));
        Assert.Equal(AppRegistrationService.AzureEntra, AppRegistrationGuides.For(new RemoteConnection { Protocol = RemoteProtocol.AzureFiles, AzureEntraId = true })!.Service);
        Assert.Null(AppRegistrationGuides.For(new RemoteConnection { Protocol = RemoteProtocol.Sftp }));
    }

    [Theory]
    [InlineData(AppRegistrationService.GoogleDrive, "123456789012-abcdefgh.apps.googleusercontent.com", true)]
    [InlineData(AppRegistrationService.GoogleDrive, "GOCSPX-secret", false)]
    [InlineData(AppRegistrationService.OneDrive, " 0e3c3e0b-2c3b-4f61-9a43-6b3f7a1b2c3d ", true)]
    [InlineData(AppRegistrationService.OneDrive, "my app", false)]
    [InlineData(AppRegistrationService.Dropbox, "a1b2c3d4e5f6g7h", true)]
    [InlineData(AppRegistrationService.Box, "short", false)]
    [InlineData(AppRegistrationService.GitHub, "anything", true)]
    public void Ids_are_checked_for_their_form(AppRegistrationService service, string id, bool valid) =>
        Assert.Equal(valid, AppRegistrationGuides.For(service).LooksValid(id));

    [Theory]
    [InlineData(AppRegistrationService.Dropbox, "Dropbox: sign-in refused (redirect_uri_mismatch)", "redirect address")]
    [InlineData(AppRegistrationService.OneDrive, "OneDrive: sign-in refused (invalid_request: AADSTS50011: The redirect URI ...)", "Mobile and desktop")]
    [InlineData(AppRegistrationService.OneDrive, "AADSTS700016: Application with identifier 'x' was not found", "application id")]
    [InlineData(AppRegistrationService.GoogleDrive, "Google Drive: could not get a token (invalid_client)", "client secret")]
    [InlineData(AppRegistrationService.GoogleDrive, "Google Drive: sign-in refused (access_denied)", "test user")]
    [InlineData(AppRegistrationService.Dropbox, "409 missing_scope/files.content.write", "permission")]
    [InlineData(AppRegistrationService.Box, "Could not open local port 53682 for the sign-in (another program may be using it)", "Port 53682")]
    [InlineData(AppRegistrationService.OneDrive, "Could not open local port 53682 for the sign-in: Windows keeps it reserved (Hyper-V, WSL and Docker reserve ranges of ports): An attempt was made", "net stop winnat")]
    [InlineData(AppRegistrationService.OneDrive, "AADSTS65001: The user or administrator has not consented", "administrator")]
    public void Known_sign_in_errors_are_explained(AppRegistrationService service, string message, string expected)
    {
        var explanation = AppRegistrationGuides.Explain(service, new IOException("outer", new InvalidOperationException(message)));
        Assert.NotNull(explanation);
        Assert.Contains(expected, explanation, StringComparison.Ordinal);
        Assert.Null(AppRegistrationGuides.Explain(service, new IOException("The network is down")));
    }

    [Theory]
    [InlineData(null, "https://gitlab.com/-/user_settings/personal_access_tokens")]
    [InlineData("https://gitlab.example.com/", "https://gitlab.example.com/-/user_settings/personal_access_tokens")]
    [InlineData("https://example.com/gitlab/api/v4", "https://example.com/gitlab/-/user_settings/personal_access_tokens")]
    public void GitLab_token_page_follows_the_server(string? server, string page) =>
        Assert.Equal(page, AppRegistrationGuides.GitLabTokenPage(server));

    [Fact]
    public void A_plugin_settings_guide_address_takes_another_settings_value()
    {
        var setting = new PluginSetting("token", PluginSettingKind.Secret, "Token") { GuideUrl = "{server}/-/user_settings/personal_access_tokens" };
        Assert.Equal("https://git.example.com/-/user_settings/personal_access_tokens",
            setting.GuideAddress(key => key == "server" ? "https://git.example.com/" : null));
        Assert.Null(new PluginSetting("x", PluginSettingKind.Secret, "X").GuideAddress(_ => null));
    }

    [Fact]
    public void Google_and_box_need_a_client_secret_typed_saved_or_old()
    {
        foreach (var protocol in new[] { RemoteProtocol.GoogleDrive, RemoteProtocol.Box })
        {
            var c = new RemoteConnection { Protocol = protocol, ClientId = "id" };
            Assert.Contains(ConnectionChecks.Problems(c), p => p.Field == ConnectionField.ClientSecret);
            c.ClientSecretSaved = true;
            Assert.DoesNotContain(ConnectionChecks.Problems(c), p => p.Field == ConnectionField.ClientSecret);
            c.ClientSecretSaved = false;
            c.SetClientSecret(" typed ");
            Assert.Equal("typed", c.ClientSecret);
            Assert.True(c.ClientSecretChanged);
            Assert.Empty(ConnectionChecks.Problems(c));
        }
        Assert.DoesNotContain(ConnectionChecks.Problems(new RemoteConnection { Protocol = RemoteProtocol.OneDrive, ClientId = "id" }), p => p.Field == ConnectionField.ClientSecret);
    }

    [Fact]
    public void The_client_secret_is_read_from_old_settings_but_never_written()
    {
        var old = JsonSerializer.Deserialize<RemoteConnection>("""{"Name":"g","Protocol":"GoogleDrive","ClientId":"id","ClientSecret":"plain"}""",
            s_enumsAsText)!;
        Assert.Equal("plain", old.LegacyClientSecret);
        Assert.Null(old.ClientSecret);
        Assert.True(old.HasClientSecret);

        old.LegacyClientSecret = null;
        old.ClientSecret = "in memory only";
        var json = JsonSerializer.Serialize(old);
        Assert.DoesNotContain("ClientSecret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("in memory only", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sign_in_takes_the_client_secret_from_the_password_store()
    {
        var fake = new FakeCloud();
        var asked = 0;
        var hooks = new RemoteHooks
        {
            ResolveConnection = (scheme, authority) =>
            {
                var c = RemoteConnection.FromAuthority(scheme, authority);
                c.ClientId = "client-1";
                c.SavePassword = true;
                return c;
            },
            LoadToken = _ => Task.FromResult<string?>("rt-saved"),
            LoadClientSecret = _ =>
            {
                asked++;
                return Task.FromResult<string?>("stored-secret");
            },
        };
        await using var box = new BoxFileSystemProvider(hooks)
        {
            HandlerFactory = () => fake, ServiceOverride = FakeCloud.Auth, ApiBase = "https://box.test/2.0", UploadBase = "https://upload.box.test/api/2.0",
        };
        await box.ListAsync(VfsPath.Create("box", "me@app.box.com", "/"), CancellationToken.None);
        Assert.Equal("stored-secret", fake.LastClientSecret);
        Assert.Equal(1, asked);
    }
}
