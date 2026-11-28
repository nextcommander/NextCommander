using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.Core.Config;

namespace NextCommander.App.Views.Connections;

/// <summary>
/// The Application step of a cloud drive (user's request, 28 November 2026): the guide to the service's application id
/// (<see cref="AppRegistrationView"/>), Try the sign-in with an explanation of a known error, Next to the details.
/// </summary>
public sealed partial class ConnectionWizard
{
    private AppRegistrationView? _application;
    private readonly Button _try = new() { Content = "Try the sign-in", Classes = { "tb" } };
    private readonly Button _next = new() { Content = "Next", Classes = { "tb", "primary" }, MinWidth = 90, IsDefault = true };
    private bool _applicationWired;

    /// <summary>The guide shown in the Application step (tests).</summary>
    public AppRegistrationView? Application => _application;

    private void ShowApplication(RemoteConnection c)
    {
        if (!_applicationWired)
        {
            _applicationWired = true;
            _try.Click += async (_, _) => await TryApplicationAsync();
            _next.Click += (_, _) => NextFromApplication();
        }
        _connection = c;
        _marks.Clear();
        _checking = false;
        _testResult.Text = string.Empty;
        _step = WizardStep.Application;
        var guide = AppRegistrationGuides.For(c)!;
        var type = ConnectionManagerView.Types.First(t => t.Protocol == c.Protocol);
        var panel = Page();
        panel.Children.Add(StepsOf(c, 1));

        var tile = ConnectionLook.Tile(c.Protocol, 48);
        tile.Margin = new Thickness(0, 0, 14, 0);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        titles.Children.AddRange([
            new TextBlock { Text = Core.Localization.Localizer.T("The {0} application").Replace("{0}", type.Name, StringComparison.Ordinal), FontSize = 22, FontWeight = FontWeight.SemiBold, Classes = { "noloc" } },
            ConnectionLook.Muted(new TextBlock { Text = "NextCommander has no application id of its own: you register a free application with the service once and enter its id here.", FontSize = 12.5, TextWrapping = TextWrapping.Wrap }, 3),
        ]);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.AddRange([tile, titles]);
        panel.Children.Add(head);

        _application = new AppRegistrationView(c, guide,
            new AppRegistrationContext(_request.Settings.Connections, _request.OpenUrl, _request.LoadClientSecret,
                (caption, input, field, key, required) => Field(caption, input, field, key, required)),
            () =>
            {
                _testResult.Text = string.Empty;
                if (_checking)
                {
                    CheckApplication();
                }
            });
        panel.Children.Add(_application);
        _page.Content = panel;

        var back = new Button { Content = "Back", Classes = { "tb" }, MinWidth = 80 };
        back.Click += (_, _) => ShowTypes();
        var cancel = new Button { Content = "Cancel", Classes = { "tb" }, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.AddRange([ConnectionLook.Detached(_try), ConnectionLook.Detached(_testResult)]);
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        right.Children.AddRange([back, cancel, ConnectionLook.Detached(_next)]);
        _bar.Content = ConnectionLook.BottomBar(left, right);
        TitleChanged?.Invoke(this, EventArgs.Empty);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _application?.IdBox.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The problems of the application: its id, and the client secret where the service gives one.</summary>
    private static IReadOnlyList<ConnectionProblem> ApplicationProblems(RemoteConnection c) =>
        [.. ConnectionChecks.Problems(c).Where(p => p.Field is ConnectionField.ClientId or ConnectionField.ClientSecret)];

    /// <summary>Marks the application's fields; true when they are filled in.</summary>
    private bool CheckApplication()
    {
        if (_connection is not { } c)
        {
            return false;
        }
        _checking = true;
        var problems = ApplicationProblems(c);
        foreach (var (field, _, input, message) in _marks)
        {
            var problem = problems.FirstOrDefault(p => p.Field == field);
            message.Text = problem is null ? string.Empty : Core.Localization.Localizer.T(problem.Text);
            message.IsVisible = problem is not null;
            foreach (var box in Avalonia.LogicalTree.LogicalExtensions.GetSelfAndLogicalDescendants(input).OfType<TextBox>())
            {
                box.Classes.Set(Dialogs.SettingsView.InvalidJsonClass, problem is not null);
            }
        }
        return problems.Count == 0;
    }

    /// <summary>Next: with the application filled in, the details.</summary>
    public bool NextFromApplication()
    {
        if (_step != WizardStep.Application || _connection is not { } c || !CheckApplication())
        {
            return false;
        }
        ShowDetails(c);
        return true;
    }

    /// <summary>Signs in with the application now (the browser opens) and lists the drive; a known error is explained.</summary>
    public async Task TryApplicationAsync()
    {
        if (_connection is not { } c || !CheckApplication())
        {
            return;
        }
        _testCts?.Cancel();
        var cts = _testCts = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        _try.IsEnabled = _next.IsEnabled = false;
        _application?.ShowExplanation(null);
        ShowResult(null, Core.Localization.Localizer.T("Waiting for the sign-in in the browser ..."));
        Core.Net.ConnectionLog.Info(c, "Trying the application ...");
        try
        {
            var text = await _request.Test(c, cts.Token);
            Core.Net.ConnectionLog.Info(c, "The application works: " + text.ReplaceLineEndings(" "));
            ShowResult(true, Core.Localization.Localizer.T("The application works."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            Core.Net.ConnectionLog.Error(c, "Trying the application failed: " + (ex is OperationCanceledException ? "timed out" : ex.Message), ex);
            ShowResult(false, ex is OperationCanceledException ? Core.Localization.Localizer.T("Timed out.") : Core.Net.ConnectionLog.Causes(ex));
            _application?.ShowExplanation(ex);
        }
        finally
        {
            _try.IsEnabled = _next.IsEnabled = true;
        }
    }
}
