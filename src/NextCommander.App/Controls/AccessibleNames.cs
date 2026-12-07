using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using NextCommander.Core.Localization;

namespace NextCommander.App.Controls;

/// <summary>
/// Names for screen readers where a control shows no text (accessibility, 7 December 2026): a button with only an icon
/// is read out by its tool tip, in the program's language. A name given in the code stays.
/// </summary>
public static class AccessibleNames
{
    /// <summary>Set on the buttons this class named, so a changed tool tip names them again.</summary>
    private static readonly AttachedProperty<bool> NamedHereProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("NamedHere", typeof(AccessibleNames));

    public static void Apply(Button button)
    {
        var own = AutomationProperties.GetName(button);
        if (!string.IsNullOrEmpty(own) && !button.GetValue(NamedHereProperty))
        {
            return; // named by the code
        }
        if (TextOf(button.Content) is not null)
        {
            return; // read out by its text
        }
        if (button.DataContext is NextCommander.Platform.DriveItem drive && ToolTip.GetTip(button) is not string)
        {
            AutomationProperties.SetName(button, drive.ToolTipText); // a drive or folder shortcut: its name
            button.SetValue(NamedHereProperty, true);
        }
        else if (ToolTip.GetTip(button) is string tip && tip.Length > 0)
        {
            AutomationProperties.SetName(button, Localizer.T(tip));
            button.SetValue(NamedHereProperty, true);
        }
    }

    /// <summary>The text a button shows (a string, or a TextBlock / AccessText somewhere in its content).</summary>
    private static string? TextOf(object? content) => content switch
    {
        string text when text.Trim().Length > 0 => text,
        TextBlock { Text: { Length: > 0 } text } => text,
        Panel panel => panel.Children.Select(TextOf).FirstOrDefault(t => t is not null),
        ContentControl inner => TextOf(inner.Content),
        Decorator decorator => TextOf(decorator.Child),
        _ => null,
    };
}
