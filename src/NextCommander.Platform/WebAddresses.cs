namespace NextCommander.Platform;

/// <summary>Addresses that come from a server, a plugin or a document are opened in the browser only when they are web addresses.</summary>
public static class WebAddresses
{
    public static bool IsWeb(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    /// <summary>Opens a http / https address with the system; false (nothing started) for a file, a UNC path or any other scheme.</summary>
    public static bool OpenWebAddress(this IPlatformService platform, string? url)
    {
        if (!IsWeb(url))
        {
            return false;
        }
        platform.OpenWithDefaultApp(url!);
        return true;
    }
}
