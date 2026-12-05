using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.Core.Ai;

namespace NextCommander.App.Views.Dialogs;

/// <summary>A file with its comment now and the one the AI suggests.</summary>
public sealed record CommentSuggestion(string Name, string? Existing, string Suggested);

/// <summary>
/// The AI's comments for the selected files (user's request, 5 December 2026): one row per file with a switch, the name,
/// the comment it has and the suggestion in a box to change; Save writes the switched-on rows to descript.ion.
/// </summary>
public sealed class CommentSuggestionsDialog : DialogWindow
{
    private readonly List<(CommentSuggestion Item, CheckBox Keep, TextBox Comment)> _rows = [];

    public CommentSuggestionsDialog(IReadOnlyList<CommentSuggestion> suggestions, AiAnswer answer)
        : base("Suggested comments", 760)
    {
        Body.Children.Add(Label("Check the comments, change them where needed; the switched-on ones are saved in descript.ion."));
        var list = new StackPanel { Spacing = 8, Margin = new Thickness(0, 4, 8, 4) };
        foreach (var item in suggestions)
        {
            var keep = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 8, 0) };
            Avalonia.Automation.AutomationProperties.SetName(keep, item.Name);
            var comment = new TextBox { Text = item.Suggested, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Top, Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(comment, item.Name);
            comment.TextChanged += (_, _) => keep.IsChecked = !string.IsNullOrWhiteSpace(comment.Text);
            var names = new StackPanel { Spacing = 2, Width = 220, Margin = new Thickness(0, 4, 10, 0) };
            names.Children.Add(new TextBlock { Text = item.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } });
            if (!string.IsNullOrWhiteSpace(item.Existing))
            {
                var now = new TextBlock { Text = item.Existing, FontSize = 11.5, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
                ToolTip.SetTip(now, item.Existing);
                names.Children.Add(now);
            }
            var row = new DockPanel();
            DockPanel.SetDock(keep, Dock.Left);
            DockPanel.SetDock(names, Dock.Left);
            row.Children.AddRange([keep, names, comment]);
            list.Children.Add(row);
            _rows.Add((item, keep, comment));
        }
        Body.Children.Add(new ScrollViewer { Content = list, MaxHeight = 440 });
        Body.Children.Add(new TextBlock { Text = answer.UsageText, FontSize = 11.5, Opacity = 0.7, Margin = new Thickness(0, 6, 0, 0), Classes = { "noloc" } });
        AddButton("Save", () =>
        {
            Result = Chosen;
            Close();
        }, isDefault: true);
        AddButton("Cancel", Close, isCancel: true);
    }

    /// <summary>The switched-on rows with their comments as edited.</summary>
    public IReadOnlyList<(string Name, string Comment)> Chosen =>
        [.. _rows.Where(r => r.Keep.IsChecked == true && !string.IsNullOrWhiteSpace(r.Comment.Text)).Select(r => (r.Item.Name, r.Comment.Text!.ReplaceLineEndings(" ").Trim()))];

    /// <summary>The comments to save; null when cancelled.</summary>
    public IReadOnlyList<(string Name, string Comment)>? Result { get; private set; }
}
