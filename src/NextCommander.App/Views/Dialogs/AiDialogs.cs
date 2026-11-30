using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using NextCommander.Core.Ai;
using NextCommander.Core.Localization;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// Before an AI request (user's request, 28 November 2026): the exact text that leaves the computer, and where it goes;
/// Send or Cancel. The task's instructions go with it, nothing else.
/// </summary>
public sealed class AiSendDialog : DialogWindow
{
    public AiSendDialog(string destination, string text)
        : base("Send to the AI", 660)
    {
        Body.Children.Add(Label(Localizer.T("This text goes to {0}, with the instructions of the task; nothing else leaves the computer.")
            .Replace("{0}", destination, StringComparison.Ordinal)));
        Text = text;
        Body.Children.Add(new TextBox
        {
            Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 360, MinHeight = 120,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), FontSize = 12, Classes = { "noloc" },
        });
        AddButton("Send", () =>
        {
            Result = true;
            Close();
        }, isDefault: true);
        AddButton("Cancel", Close, isCancel: true);
    }

    /// <summary>The text shown (tests).</summary>
    public string Text { get; }

    /// <summary>Send was chosen.</summary>
    public bool Result { get; private set; }
}

/// <summary>An AI's answer, selectable, with what it used (model, tokens, price); Copy and Close.</summary>
public sealed class AiAnswerDialog : DialogWindow
{
    public AiAnswerDialog(string title, AiAnswer answer)
        : base(title, 620)
    {
        Answer = answer;
        Body.Children.Add(new ScrollViewer
        {
            MaxHeight = 420,
            Content = new SelectableTextBlock { Text = answer.Text.Trim(), TextWrapping = TextWrapping.Wrap, Classes = { "noloc" } },
        });
        Body.Children.Add(new TextBlock { Text = answer.UsageText, FontSize = 11.5, Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0), Classes = { "noloc" } });
        AddButton("Copy", () => _ = CopyAsync());
        AddButton("Close", Close, isDefault: true, isCancel: true);
    }

    private async Task CopyAsync()
    {
        if (Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(Answer.Text.Trim());
        }
    }

    public AiAnswer Answer { get; }
}

/// <summary>
/// A command the AI suggests (user's request, 29 November 2026): the command, editable, and what it does; it is only put
/// on the command line or typed into the terminal (<paramref name="useText"/>), never run from here.
/// </summary>
public sealed class AiCommandDialog : DialogWindow
{
    private readonly TextBox _command;

    public AiCommandDialog(string command, string explanation, AiAnswer answer, string useText)
        : base("Suggested command", 640)
    {
        _command = new TextBox
        {
            Text = command, AcceptsReturn = command.Contains('\n', StringComparison.Ordinal), TextWrapping = TextWrapping.Wrap, MaxHeight = 220,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), FontSize = 13, Classes = { "noloc" },
        };
        Avalonia.Automation.AutomationProperties.SetName(_command, "Command");
        Body.Children.Add(_command);
        if (explanation.Length > 0)
        {
            Body.Children.Add(new SelectableTextBlock { Text = explanation, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Classes = { "noloc" } });
        }
        Body.Children.Add(Label("Nothing runs from here: check the command, then run it yourself."));
        Body.Children.Add(new TextBlock { Text = answer.UsageText, FontSize = 11.5, Opacity = 0.7, Classes = { "noloc" } });
        AddButton(useText, () =>
        {
            Result = string.IsNullOrWhiteSpace(_command.Text) ? null : _command.Text;
            Close();
        }, isDefault: true);
        AddButton("Copy", () => _ = CopyAsync());
        AddButton("Cancel", Close, isCancel: true);
    }

    private async Task CopyAsync()
    {
        if (Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(_command.Text ?? string.Empty);
        }
    }

    /// <summary>The command chosen (as edited); null when cancelled.</summary>
    public string? Result { get; private set; }
}
