using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NextCommander.App.Views.Connections;
using NextCommander.Core.Config;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The Application step of a cloud drive's new connection and the editor's Set up the application... (user's request, 28 November 2026).</summary>
public sealed class AppRegistrationUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private async Task<ConnectionWizard> OpenAsync(AppSettings settings, Func<RemoteConnection, CancellationToken, Task<string>>? test = null,
        List<string>? opened = null)
    {
        var wizard = new ConnectionWizard(new ConnectionWizardRequest(settings, test ?? ((_, _) => Task.FromResult("ok")), _ => Task.FromResult<string?>(null))
        {
            OpenUrl = url => opened?.Add(url),
            LoadClientSecret = c => Task.FromResult<string?>(c.Name == "Box (work)" ? "saved-secret" : null),
        });
        _fx.Track(new Window { Content = wizard, Width = 1000, Height = 820 }).Show();
        await SettleAsync();
        return wizard;
    }

    [AvaloniaFact]
    public async Task Google_asks_for_the_id_and_the_secret_before_the_details()
    {
        var opened = new List<string>();
        var wizard = await OpenAsync(new AppSettings(), opened: opened);
        wizard.ChooseType(RemoteProtocol.GoogleDrive);
        await SettleAsync();
        Assert.Equal(WizardStep.Application, wizard.Step);
        var guide = wizard.Application!;
        Assert.NotNull(guide.SecretBox);

        // Next waits for both fields
        Assert.False(wizard.NextFromApplication());
        Assert.Equal(["ClientId", "ClientSecret"], wizard.MarkedFields);

        // the console opens in the browser
        var open = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(wizard).OfType<Button>().First(b => b.Content is "Open the console");
        open.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(["https://console.cloud.google.com/apis/credentials"], opened);

        // an id of another form is warned about, not refused
        guide.IdBox.Text = "GOCSPX-not-an-id";
        await SettleAsync();
        Assert.Contains("Google Drive", guide.IdWarningText, StringComparison.Ordinal);
        guide.IdBox.Text = "1234-abc.apps.googleusercontent.com";
        guide.SecretBox!.Text = "the-secret";
        await SettleAsync();
        Assert.Equal(string.Empty, guide.IdWarningText);
        Assert.True(wizard.NextFromApplication());
        Assert.Equal(WizardStep.Details, wizard.Step);
        var c = wizard.Connection!;
        Assert.Equal(("1234-abc.apps.googleusercontent.com", "the-secret", true), (c.ClientId, c.ClientSecret, c.ClientSecretChanged));

        // back goes to the application, its fields filled in
        wizard.Back();
        await SettleAsync();
        Assert.Equal(WizardStep.Application, wizard.Step);
        Assert.Equal("1234-abc.apps.googleusercontent.com", wizard.Application!.IdBox.Text);
        Assert.True(wizard.NextFromApplication());
        Assert.True(wizard.Finish());
    }

    [AvaloniaFact]
    public async Task The_application_of_another_connection_is_copied_with_its_saved_secret()
    {
        var settings = new AppSettings();
        settings.Connections.Add(new RemoteConnection { Name = "Box (work)", Protocol = RemoteProtocol.Box, User = "work", ClientId = "abcdefghijklmnopqrstuvwxyz012345", ClientSecretSaved = true });
        var wizard = await OpenAsync(settings);
        wizard.ChooseType(RemoteProtocol.Box);
        await SettleAsync();
        var box = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(wizard).OfType<ComboBox>()
            .First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Use the application of");
        box.SelectedIndex = 0;
        await SettleAsync();
        await Task.Delay(50);
        await SettleAsync();
        Assert.Equal("abcdefghijklmnopqrstuvwxyz012345", wizard.Application!.IdBox.Text);
        Assert.Equal("saved-secret", wizard.Connection!.ClientSecret);
        Assert.True(wizard.NextFromApplication());
    }

    [AvaloniaFact]
    public async Task A_failed_sign_in_is_explained()
    {
        var wizard = await OpenAsync(new AppSettings(),
            (_, _) => Task.FromException<string>(new IOException("Dropbox: sign-in refused (invalid_request: redirect_uri_mismatch)")));
        wizard.ChooseType(RemoteProtocol.Dropbox);
        await SettleAsync();
        wizard.Application!.IdBox.Text = "a1b2c3d4e5f6g7h";
        await SettleAsync();
        await wizard.TryApplicationAsync();
        Assert.StartsWith("✗", wizard.TestText, StringComparison.Ordinal);
        Assert.Contains("http://localhost:53682/", wizard.Application.ExplanationText, StringComparison.Ordinal);
        Assert.True(wizard.Application.ExplanationBanner.IsVisible);
    }

    [AvaloniaFact]
    public async Task Azure_with_entra_id_shows_the_optional_guide_and_other_types_skip_it()
    {
        var wizard = await OpenAsync(new AppSettings());
        wizard.ChooseType(RemoteProtocol.Sftp);
        await SettleAsync();
        Assert.Equal(WizardStep.Details, wizard.Step);

        wizard.Back();
        await SettleAsync();
        wizard.ChooseType(RemoteProtocol.AzureBlob);
        await SettleAsync();
        Assert.Equal(WizardStep.Details, wizard.Step);
        Assert.Null(wizard.Application);
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(wizard).OfType<CheckBox>()
            .First(b => b.Content is "Sign in with a Microsoft Entra ID work account instead of the account key").IsChecked = true;
        await SettleAsync();
        Assert.True(wizard.Connection!.AzureEntraId);
        Assert.Equal(AppRegistrationService.AzureEntra, wizard.Application!.Guide.Service);
        Assert.NotNull(wizard.Application.TenantBox);
        wizard.Application.TenantBox!.Text = "contoso.onmicrosoft.com";
        await SettleAsync();
        Assert.Equal("contoso.onmicrosoft.com", wizard.Connection.TenantId);
    }
}
