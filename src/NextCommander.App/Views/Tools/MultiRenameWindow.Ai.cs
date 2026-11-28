using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NextCommander.App.Services.Design;
using NextCommander.Core.Ai;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// A rename rule described in words (user's request, 28 November 2026): the AI fills in the options of the window
/// (masks, find & replace, letter case, counter) from the description and the first selected names; the preview below
/// shows what they do before anything is renamed. Shown only while the AI features are on.
/// </summary>
public sealed partial class MultiRenameWindow
{
    private TextBox? _aiRule;
    private Button? _aiFill;
    private TextBlock? _aiStatus;

    /// <summary>The rule typed in words (tests).</summary>
    public TextBox? AiRuleBox => _aiRule;

    /// <summary>What the last fill used, or why it did not happen (tests).</summary>
    public string AiStatusText => _aiStatus?.Text ?? string.Empty;

    private Control? AiRow()
    {
        if (_context.Ai is not { Enabled: true })
        {
            return null;
        }
        _aiRule = new TextBox
        {
            PlaceholderText = Core.Localization.Localizer.T("e.g. date first, spaces to underscores, add a counter"),
            AcceptsReturn = false, Classes = { "noloc" },
        };
        Avalonia.Automation.AutomationProperties.SetName(_aiRule, "Rule in words");
        _aiFill = Nc.Button("Fill in", "primary");
        _aiFill.Margin = new Thickness(8, 0, 0, 0);
        _aiFill.Click += async (_, _) => await FillFromRuleAsync();
        _aiRule.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true;
                await FillFromRuleAsync();
            }
        };
        _aiStatus = new TextBlock { FontSize = 12, Opacity = 0.75, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "noloc" } };
        var line = new DockPanel();
        DockPanel.SetDock(_aiFill, Dock.Right);
        line.Children.AddRange([_aiFill, _aiRule]);
        var column = new StackPanel { Spacing = 6, Children = { line, _aiStatus } };
        return Nc.Card("Describe the rule (AI)", column);
    }

    /// <summary>Asks the AI for the options of the rule typed and puts them into the window; the preview follows.</summary>
    public async Task FillFromRuleAsync()
    {
        if (_context.Ai is not { } ai || _aiRule is null || string.IsNullOrWhiteSpace(_aiRule.Text) || _aiFill is null)
        {
            return;
        }
        _aiFill.IsEnabled = false;
        try
        {
            if (await ai.AskAsync(AiTasks.RenameRule(_aiRule.Text, _entries)) is not { } answer)
            {
                return;
            }
            try
            {
                Apply(AiTasks.ReadRenameOptions(answer.Text));
                _aiStatus!.Text = Core.Localization.Localizer.T("Filled in; check the preview before renaming.") + "  " + answer.UsageText;
            }
            catch (AiException ex)
            {
                _aiStatus!.Text = ex.Message;
            }
        }
        finally
        {
            _aiFill.IsEnabled = true;
        }
    }
}
