using NextCommander.Core.Config;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Client secrets of the cloud drives' applications (Google Drive, Box) in the password store (user's request,
/// 28 November 2026; before: plain text in settings.json): moved there once, stored when the connection manager saves.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Secrets of an old settings file: into the password store (kept in memory for this session).</summary>
    private async Task MoveClientSecretsAsync()
    {
        if (_remote?.Secrets is not { } store)
        {
            return;
        }
        var moved = false;
        foreach (var connection in _settings.Connections.Where(c => !string.IsNullOrWhiteSpace(c.LegacyClientSecret)).ToList())
        {
            var secret = connection.LegacyClientSecret!.Trim();
            if (!await store.SetAsync(connection.ClientSecretId, secret))
            {
                continue; // locked: kept in settings.json until the next start
            }
            connection.ClientSecret = secret;
            connection.LegacyClientSecret = null;
            connection.ClientSecretSaved = true;
            moved = true;
        }
        if (moved)
        {
            SaveSettings();
        }
    }

    /// <summary>Which connections have a client secret in the password store (the checks ask for one).</summary>
    private void MarkSavedClientSecrets()
    {
        foreach (var connection in _settings.Connections)
        {
            connection.ClientSecretSaved = _remote?.Secrets.Contains(connection.ClientSecretId) == true;
        }
    }

    /// <summary>Client secrets typed in the connection manager: into the password store (removed when emptied).</summary>
    private async Task StoreClientSecretsAsync()
    {
        if (_remote?.Secrets is not { } store)
        {
            return;
        }
        foreach (var connection in _settings.Connections.Where(c => c.ClientSecretChanged).ToList())
        {
            connection.ClientSecretChanged = false;
            if (string.IsNullOrEmpty(connection.ClientSecret))
            {
                store.Remove(connection.ClientSecretId);
                connection.ClientSecretSaved = false;
            }
            else if (await store.SetAsync(connection.ClientSecretId, connection.ClientSecret))
            {
                connection.ClientSecretSaved = true;
            }
            else
            {
                connection.ClientSecretChanged = true;
                await _dialogs.ShowMessageAsync("Connections", "The client secret could not be saved: the password store is locked.");
            }
        }
    }
}
