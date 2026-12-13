using System.Text.RegularExpressions;

namespace NextCommander.Core.Config;

/// <summary>A service whose console gives the user an id or a token before a connection works.</summary>
public enum AppRegistrationService
{
    GoogleDrive,
    OneDrive,
    Dropbox,
    Box,
    AzureEntra,
    GitHub,
    GitLab,
}

/// <summary>One step of a guide; <paramref name="Copy"/> is a value to paste into the service's console (a redirect address, a permission).</summary>
public sealed record GuideStep(string Text, string? Copy = null);

/// <summary>
/// How to get the id (or token) of a service: its console, the steps, whether a client secret comes with the id, and
/// what an id looks like. The texts are English like every UI text and translated by their keys.
/// </summary>
/// <param name="IdPattern">What a typed id should look like (a warning only: services change their formats).</param>
/// <param name="Optional">The connection works without it (Azure Entra: the Azure CLI's application).</param>
public sealed record AppRegistrationGuide(AppRegistrationService Service, string Name, string ConsoleUrl, IReadOnlyList<GuideStep> Steps,
    bool NeedsSecret, Regex? IdPattern, string IdExample, bool Optional = false)
{
    /// <summary>True when <paramref name="id"/> looks like this service's ids (or there is no pattern).</summary>
    public bool LooksValid(string? id) => IdPattern is null || (id is { Length: > 0 } && IdPattern.IsMatch(id.Trim()));
}

/// <summary>The guides of every service that needs an id or a token of the user's own, and explanations of their sign-in errors.</summary>
public static partial class AppRegistrationGuides
{
    /// <summary>The loopback address the sign-in in the browser comes back to (the same as <c>OAuthService.RedirectUri</c>).</summary>
    public const string RedirectUri = "http://localhost:53682/";

    /// <summary>Google sends the browser to the IPv4 loopback address (its desktop clients need no registered address).</summary>
    public const string GoogleRedirectUri = "http://127.0.0.1:53682/";

    [GeneratedRegex(@"^[0-9]+-[0-9a-z]+\.apps\.googleusercontent\.com$", RegexOptions.IgnoreCase)]
    private static partial Regex GoogleId();

    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", RegexOptions.IgnoreCase)]
    private static partial Regex Guid();

    [GeneratedRegex(@"^[0-9a-z]{15}$", RegexOptions.IgnoreCase)]
    private static partial Regex DropboxKey();

    [GeneratedRegex(@"^[0-9a-z]{32}$", RegexOptions.IgnoreCase)]
    private static partial Regex BoxId();

    /// <summary>The guide of a service; <paramref name="sharePoint"/> adds the permissions OneDrive needs for SharePoint sites.</summary>
    public static AppRegistrationGuide For(AppRegistrationService service, bool sharePoint = false, string? gitLabServer = null) => service switch
    {
        AppRegistrationService.GoogleDrive => new(service, "Google Drive", "https://console.cloud.google.com/apis/credentials",
        [
            new("Create a project in the Google Cloud console (or choose one)."),
            new("Enable the Google Drive API for it (APIs & Services > Library).", "Google Drive API"),
            new("Set up the OAuth consent screen: user type External, and add your own Google account as a test user."),
            new("Credentials > Create credentials > OAuth client ID, application type Desktop app."),
            new("Copy the client ID and the client secret it shows into the fields below."),
        ], NeedsSecret: true, GoogleId(), "123456789012-abc123.apps.googleusercontent.com"),

        AppRegistrationService.OneDrive => new(service, "OneDrive", "https://entra.microsoft.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade",
        [
            new("App registrations > New registration; supported account types: accounts in any organizational directory and personal Microsoft accounts."),
            new("Authentication > Add a platform > Mobile and desktop applications, with this redirect address (the port does not matter for localhost):", "http://localhost"),
            new("API permissions > Microsoft Graph > Delegated permissions:", sharePoint ? "Files.ReadWrite.All Sites.Read.All offline_access" : "Files.ReadWrite offline_access"),
            new("Copy the Application (client) ID of the Overview page into the field below. No client secret is needed."),
        ], NeedsSecret: false, Guid(), "11111111-2222-3333-4444-555555555555"),

        AppRegistrationService.Dropbox => new(service, "Dropbox", "https://www.dropbox.com/developers/apps",
        [
            new("Create app: Scoped access, Full Dropbox, and a name of your choice."),
            new("Permissions: allow these, then Submit (sharing.write is for share links):", "files.metadata.read files.metadata.write files.content.read files.content.write sharing.write"),
            new("Settings > OAuth 2 > Redirect URIs: add this address:", RedirectUri),
            new("Copy the App key of the Settings page into the field below."),
        ], NeedsSecret: false, DropboxKey(), "abcd1234efgh567"),

        AppRegistrationService.Box => new(service, "Box", "https://app.box.com/developers/console",
        [
            new("Create Platform App > Custom App > User Authentication (OAuth 2.0)."),
            new("Configuration > OAuth 2.0 Redirect URI: add this address:", RedirectUri),
            new("Application scopes: read and write all files and folders stored in Box; save the changes."),
            new("Copy the Client ID and the Client Secret of the Configuration page into the fields below."),
        ], NeedsSecret: true, BoxId(), "abcdefghijklmnopqrstuvwxyz012345"),

        AppRegistrationService.AzureEntra => new(service, "Microsoft Entra ID", "https://entra.microsoft.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade",
        [
            new("Nothing needs to be registered: with the fields left empty the sign-in uses the Azure CLI's application and your account's own organization."),
            new("Your account needs a data role on the storage account (Storage Blob Data Reader / Contributor, or Storage File Data Privileged Reader / Contributor)."),
            new("Only when your organization allows no outside application: register one (Mobile and desktop applications, redirect address below) with the Azure Storage permission user_impersonation, and enter its Application (client) ID.", "http://localhost"),
        ], NeedsSecret: false, Guid(), "11111111-2222-3333-4444-555555555555", Optional: true),

        AppRegistrationService.GitHub => new(service, "GitHub", "https://github.com/settings/personal-access-tokens/new",
        [
            new("Fine-grained token: choose the repositories it may read (or all repositories), an expiry date and Repository permissions > Contents: Read-only."),
            new("Generate the token and copy it into the field (it is shown only once)."),
        ], NeedsSecret: false, null, "github_pat_..."),

        AppRegistrationService.GitLab => new(service, "GitLab", GitLabTokenPage(gitLabServer),
        [
            new("Add new token: a name, an expiry date and the scope:", "read_api"),
            new("Create the token and copy it into the field (it is shown only once)."),
        ], NeedsSecret: false, null, "glpat-..."),

        _ => throw new ArgumentOutOfRangeException(nameof(service)),
    };

    /// <summary>The token page of a GitLab server (from its API address, e.g. https://gitlab.example.com/api/v4).</summary>
    public static string GitLabTokenPage(string? apiAddress)
    {
        var server = "https://gitlab.com";
        if (Uri.TryCreate(apiAddress, UriKind.Absolute, out var api))
        {
            var path = api.AbsolutePath;
            var at = path.IndexOf("/api/", StringComparison.OrdinalIgnoreCase);
            server = api.GetLeftPart(UriPartial.Authority) + (at > 0 ? path[..at] : string.Empty);
        }
        return server.TrimEnd('/') + "/-/user_settings/personal_access_tokens";
    }

    /// <summary>The guide of a connection's type (null: the type needs none, or Azure without Entra ID).</summary>
    public static AppRegistrationGuide? For(RemoteConnection connection) => connection.Protocol switch
    {
        RemoteProtocol.GoogleDrive => For(AppRegistrationService.GoogleDrive),
        RemoteProtocol.OneDrive => For(AppRegistrationService.OneDrive, connection.IncludeSharePoint),
        RemoteProtocol.Dropbox => For(AppRegistrationService.Dropbox),
        RemoteProtocol.Box => For(AppRegistrationService.Box),
        RemoteProtocol.AzureBlob or RemoteProtocol.AzureFiles when connection.AzureEntraId => For(AppRegistrationService.AzureEntra),
        _ => null,
    };

    /// <summary>
    /// What to change after a failed sign-in, when the error is a known one (the service's codes in the message or
    /// its causes); null otherwise.
    /// </summary>
    public static string? Explain(AppRegistrationService service, Exception error)
    {
        var text = string.Join("\n", Causes(error));
        bool Has(string code) => text.Contains(code, StringComparison.OrdinalIgnoreCase);
        if (Has("53682") && Has("reserved"))
        {
            return "Windows keeps port 53682 reserved (Hyper-V, WSL and Docker reserve ranges of ports), so the sign-in cannot receive its answer. The ranges show with: netsh interface ipv4 show excludedportrange protocol=tcp. Restarting Windows' NAT service in a terminal opened as administrator (net stop winnat, then net start winnat) usually moves them.";
        }
        if (Has("53682") && (Has("port") || Has("in use")))
        {
            return "Port 53682 of this computer is used by another program (rclone uses the same one). Close it and try again.";
        }
        if (Has("redirect_uri_mismatch") || Has("AADSTS50011") || Has("redirect_uri") && Has("invalid"))
        {
            return service == AppRegistrationService.OneDrive || service == AppRegistrationService.AzureEntra
                ? "The application has no matching redirect address: add the platform Mobile and desktop applications with http://localhost."
                : "The application has no matching redirect address: register http://localhost:53682/ exactly (with the port and the closing slash).";
        }
        if (Has("AADSTS700016") || Has("AADSTS70002") || Has("invalid_client") || Has("unauthorized_client"))
        {
            return service switch
            {
                AppRegistrationService.OneDrive => "The service does not know this application id, or the application does not take your kind of account: check the id and choose \"any organizational directory and personal Microsoft accounts\".",
                AppRegistrationService.GoogleDrive or AppRegistrationService.Box => "The service refused the application: check the client id and the client secret (copy them again from the console).",
                _ => "The service refused the application: check the id (copy it again from the console).",
            };
        }
        if (Has("AADSTS65001") || Has("AADSTS90094") || Has("admin_consent") || Has("consent_required"))
        {
            return "Your organization lets only an administrator allow this application: ask them to grant consent, or use the organization's own registered application.";
        }
        if (service == AppRegistrationService.GoogleDrive && Has("access_denied"))
        {
            return "Google refused the sign-in: while the consent screen is in testing, add your own Google account as a test user (OAuth consent screen > Test users).";
        }
        if (Has("missing_scope") || Has("insufficient_scope"))
        {
            return "The application lacks a permission: allow the permissions of the guide in the service's console, then sign in again.";
        }
        if (Has("access_denied"))
        {
            return "The sign-in was cancelled or refused in the browser.";
        }
        return null;
    }

    private static IEnumerable<string> Causes(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            yield return e.Message;
        }
    }
}
