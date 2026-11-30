using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.Core.Ai;
using NextCommander.Core.Compare;
using NextCommander.Core.Localization;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// The risks of the plan summed up by the AI (user's request, 29 November 2026), in the summary before synchronizing:
/// what can lose data is counted here (deleted files, newer files replaced by older ones, much smaller copies, same time
/// but other contents) and only those facts with relative paths go to the AI, shown first; the answer is shown in the
/// summary above Start. Shown only while the AI features are on.
/// </summary>
public sealed partial class SyncDirsView
{
    private List<SyncItem>? _riskWork;
    private SelectableTextBlock? _risks;
    private Button? _riskButton;

    /// <summary>The summary of the risks shown in the confirmation (tests).</summary>
    public string RiskText => _risks?.Text ?? string.Empty;

    private Control? RiskRow(List<SyncItem> work)
    {
        _riskWork = work;
        if (_context.Ai is not { Enabled: true })
        {
            return null;
        }
        _riskButton = new Button { Content = "Sum up the risks (AI)", Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        ToolTip.SetTip(_riskButton, "The operations that can lose data (counted here) with relative paths, sizes and dates are sent to the AI, shown first.");
        _riskButton.Click += async (_, _) => await SumUpRisksAsync();
        _risks = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 8, 0, 0), MaxHeight = 220, IsVisible = false, Classes = { "noloc" } };
        return new StackPanel { Children = { _riskButton, new ScrollViewer { Content = _risks, MaxHeight = 220 } } };
    }

    /// <summary>Asks the AI to sum up what in the plan can lose data; the answer goes under the operations.</summary>
    public async Task SumUpRisksAsync()
    {
        if (_context.Ai is not { } ai || _riskWork is null || _risks is null || _riskButton is null)
        {
            return;
        }
        var request = AiTasks.SyncRisks(_riskWork, _toTrash?.IsChecked == true, AiTasks.LanguageName(Localizer.CurrentLanguage));
        if (request is null)
        {
            _risks.Text = Localizer.T("Nothing in the plan deletes or replaces newer files: no risk found.");
            _risks.IsVisible = true;
            return;
        }
        _riskButton.IsEnabled = false;
        try
        {
            if (await ai.AskAsync(request) is { } answer)
            {
                _risks.Text = answer.Text.Trim() + "\n\n" + answer.UsageText;
                _risks.IsVisible = true;
            }
        }
        finally
        {
            _riskButton.IsEnabled = true;
        }
    }
}
