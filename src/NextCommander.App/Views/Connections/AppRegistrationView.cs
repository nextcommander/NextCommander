using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.Core.Config;

namespace NextCommander.App.Views.Connections;

/// <summary>What the application guide of a connection needs from its host.</summary>
/// <param name="Others">The saved connections: those of the same type with an id are offered to copy from.</param>
/// <param name="OpenUrl">Opens the service's console in the browser (null: the address is shown only).</param>
/// <param name="LoadClientSecret">The saved client secret of another connection (password store), when one is copied.</param>
/// <param name="Field">Builds a field (caption, input, its problem's field and key, required) so the host can mark it; null: a plain caption.</param>
public sealed record AppRegistrationContext(
    IReadOnlyList<RemoteConnection> Others,
    Action<string>? OpenUrl,
    Func<RemoteConnection, Task<string?>>? LoadClientSecret,
    Func<string, Control, ConnectionField?, string, bool, Control>? Field = null);

/// <summary>
/// The guide to a service's own application id (user's request, 28 November 2026): the console to open, numbered steps
/// with the values to paste (redirect address, permissions) and their Copy buttons, the id (and client secret) fields
/// with a check of their form, and the application of another connection of the same service to copy. Used by the new
/// connection wizard (its Application step) and the editor (Set up the application...).
/// </summary>
public sealed class AppRegistrationView : UserControl
{
    private readonly RemoteConnection _connection;
    private readonly Action _changed;
    private readonly TextBlock _idWarning;

    public AppRegistrationView(RemoteConnection connection, AppRegistrationGuide guide, AppRegistrationContext context, Action changed)
    {
        _connection = connection;
        Guide = guide;
        _changed = changed;
        var panel = new StackPanel { Spacing = 12 };

        // the console
        var open = new Button { Content = "Open the console", Classes = { "tb", "primary" }, IsEnabled = context.OpenUrl is not null };
        open.Click += (_, _) => context.OpenUrl?.Invoke(guide.ConsoleUrl);
        var address = ConnectionLook.Muted(new TextBlock { Text = guide.ConsoleUrl, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0), Classes = { "noloc" } }, 3);
        var top = new DockPanel();
        DockPanel.SetDock(open, Dock.Left);
        top.Children.AddRange([open, address]);
        panel.Children.Add(top);

        // copy from another connection of the same service
        var others = context.Others.Where(o => !ReferenceEquals(o, connection) && o.Protocol == connection.Protocol && !string.IsNullOrWhiteSpace(o.ClientId)).ToList();
        if (others.Count > 0)
        {
            var box = new ComboBox { ItemsSource = others.Select(o => o.Name).ToList(), PlaceholderText = Core.Localization.Localizer.T("Choose a connection"), MinWidth = 220, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(box, "Use the application of");
            box.SelectionChanged += async (_, _) =>
            {
                if (box.SelectedIndex >= 0)
                {
                    await CopyFromAsync(others[box.SelectedIndex], context.LoadClientSecret);
                }
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.AddRange([ConnectionLook.Muted(new TextBlock { Text = "Use the application of", VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 }), box]);
            panel.Children.Add(ConnectionLook.Banner(Core.Localization.Localizer.T("Registered already for another connection? The same application works for every account."), "info", row));
        }

        // the steps
        var steps = new StackPanel { Spacing = 10 };
        for (var i = 0; i < guide.Steps.Count; i++)
        {
            steps.Children.Add(StepRow(i + 1, guide.Steps[i]));
        }
        panel.Children.Add(ConnectionLook.Card(steps));

        // the fields
        var fields = new StackPanel();
        IdBox = new TextBox { Text = connection.ClientId, PlaceholderText = guide.IdExample, Classes = { "noloc", "nc-mono" } };
        Avalonia.Automation.AutomationProperties.SetName(IdBox, "Application (client) id");
        _idWarning = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        _idWarning[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("ConnWarn");
        IdBox.TextChanged += (_, _) =>
        {
            connection.ClientId = string.IsNullOrWhiteSpace(IdBox.Text) ? null : IdBox.Text.Trim();
            UpdateIdWarning();
            _changed();
        };
        var idCaption = guide.Optional ? "Application (client) id (optional)" : "Application (client) id";
        fields.Children.Add(FieldOf(context, idCaption, IdBox, ConnectionField.ClientId, "ClientId", !guide.Optional));
        fields.Children.Add(_idWarning);
        if (guide.NeedsSecret)
        {
            SecretBox = new TextBox
            {
                Text = connection.ClientSecret, PasswordChar = '•', Classes = { "noloc" },
                PlaceholderText = Core.Localization.Localizer.T(connection.ClientSecretSaved ? "saved in the password store" : "the client secret of the application"),
            };
            Avalonia.Automation.AutomationProperties.SetName(SecretBox, "Client secret");
            SecretBox.TextChanged += (_, _) =>
            {
                if (SecretBox.Text is { Length: > 0 } || connection.ClientSecretChanged)
                {
                    connection.SetClientSecret(SecretBox.Text);
                }
                _changed();
            };
            fields.Children.Add(FieldOf(context, "Client secret", SecretBox, ConnectionField.ClientSecret, "ClientSecret", true));
        }
        if (guide.Service == AppRegistrationService.AzureEntra)
        {
            TenantBox = new TextBox { Text = connection.TenantId, PlaceholderText = Core.Localization.Localizer.T("empty: the account's own organization"), Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(TenantBox, "Tenant");
            TenantBox.TextChanged += (_, _) =>
            {
                connection.TenantId = string.IsNullOrWhiteSpace(TenantBox.Text) ? null : TenantBox.Text.Trim();
                _changed();
            };
            fields.Children.Add(FieldOf(context, "Tenant (directory) id or domain", TenantBox, null, "TenantId", false));
        }
        panel.Children.Add(fields);

        ExplanationBanner = ConnectionLook.Banner(string.Empty, "warn");
        ExplanationBanner.IsVisible = false;
        panel.Children.Add(ExplanationBanner);
        Content = panel;
        UpdateIdWarning();
    }

    public AppRegistrationGuide Guide { get; }

    public TextBox IdBox { get; }

    public TextBox? SecretBox { get; }

    public TextBox? TenantBox { get; }

    /// <summary>The explanation of the last failed try (hidden while there is none).</summary>
    public Border ExplanationBanner { get; private set; }

    /// <summary>The shown explanation (tests).</summary>
    public string? ExplanationText { get; private set; }

    /// <summary>The warning that the id does not look like the service's ids (tests; empty: none).</summary>
    public string IdWarningText => _idWarning.IsVisible ? _idWarning.Text ?? string.Empty : string.Empty;

    /// <summary>After a failed sign-in: what to change, when the error is a known one; null hides it.</summary>
    public void ShowExplanation(Exception? error)
    {
        ExplanationText = error is null ? null : AppRegistrationGuides.Explain(Guide.Service, error);
        if (Content is StackPanel panel)
        {
            var index = panel.Children.IndexOf(ExplanationBanner);
            ExplanationBanner = ConnectionLook.Banner(ExplanationText is null ? string.Empty : Core.Localization.Localizer.T(ExplanationText), "warn");
            ExplanationBanner.IsVisible = ExplanationText is not null;
            panel.Children[index] = ExplanationBanner;
        }
    }

    /// <summary>The id and the secret of another connection's application.</summary>
    public async Task CopyFromAsync(RemoteConnection other, Func<RemoteConnection, Task<string?>>? loadSecret)
    {
        IdBox.Text = other.ClientId;
        if (SecretBox is not null)
        {
            var secret = !string.IsNullOrEmpty(other.ClientSecret) ? other.ClientSecret
                : other.ClientSecretSaved && loadSecret is not null ? await loadSecret(other) : other.LegacyClientSecret;
            if (!string.IsNullOrEmpty(secret))
            {
                SecretBox.Text = secret;
            }
        }
        if (TenantBox is not null)
        {
            TenantBox.Text = other.TenantId;
        }
    }

    private void UpdateIdWarning()
    {
        var id = IdBox.Text?.Trim();
        var wrong = !string.IsNullOrEmpty(id) && !Guide.LooksValid(id);
        _idWarning.IsVisible = wrong;
        _idWarning.Text = wrong
            ? Core.Localization.Localizer.T("This does not look like an id of {0} (for example {1}); check that the right value was copied.")
                .Replace("{0}", Guide.Name, StringComparison.Ordinal).Replace("{1}", Guide.IdExample, StringComparison.Ordinal)
            : string.Empty;
    }

    private static Control FieldOf(AppRegistrationContext context, string caption, TextBox input, ConnectionField? field, string key, bool required)
    {
        if (context.Field is { } build)
        {
            return build(caption, input, field, key, required);
        }
        var column = new StackPanel { Spacing = 5, Margin = new Thickness(0, 0, 0, 12) };
        column.Children.AddRange([ConnectionLook.Muted(new TextBlock { Text = caption, FontSize = 12.5 }), input]);
        return column;
    }

    /// <summary>A step: its number in a circle, the text and, when it has one, the value to paste with a Copy button.</summary>
    private Control StepRow(int number, GuideStep step)
    {
        var digit = new TextBlock { Text = number.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White, Classes = { "noloc" } };
        var circle = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Child = digit, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 10, 0) };
        circle[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlHighlightAccentBrush");
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = step.Text, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        if (step.Copy is { } value)
        {
            var text = new TextBox { Text = value, IsReadOnly = true, Classes = { "noloc", "nc-mono" }, MinHeight = 28 };
            var copy = new Button { Content = "Copy", Classes = { "tb" }, Margin = new Thickness(8, 0, 0, 0) };
            copy.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                {
                    await clipboard.SetTextAsync(value);
                }
            };
            var line = new DockPanel();
            DockPanel.SetDock(copy, Dock.Right);
            line.Children.AddRange([copy, text]);
            body.Children.Add(line);
        }
        var row = new DockPanel();
        DockPanel.SetDock(circle, Dock.Left);
        row.Children.AddRange([circle, body]);
        return row;
    }
}
