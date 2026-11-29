using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Views;

/// <summary>
/// The assistant in the main window (user's request, 29 November 2026; the AI template, without changing the look of the
/// rest): the panel at the right, and in the bottom bar an Ask / Command switch before the command line. In Ask mode the
/// box shows the active panel's folder and selection, Enter asks (an empty box: runs the waiting plan), Esc cancels the
/// plan. Shown only while the AI features are on.
/// </summary>
public partial class MainWindow
{
    private AssistantPanel? _assistant;
    private Border? _modeSwitch;
    private ToggleButton? _askButton;
    private ToggleButton? _commandButton;
    private Border? _contextChip;
    private string? _commandPlaceholder;

    /// <summary>The assistant's panel (tests).</summary>
    public AssistantPanel? Assistant => _assistant;

    private void WireAssistant()
    {
        if (_vm is null || _modeSwitch is not null)
        {
            return;
        }
        _commandPlaceholder = CommandLine.PlaceholderText;
        _askButton = ModeButton("Ask", "MiStar");
        _commandButton = ModeButton("Command", "MiKeyboard");
        _askButton.Click += (_, _) => SetAskMode(true);
        _commandButton.Click += (_, _) => SetAskMode(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Children = { _askButton, _commandButton } };
        _modeSwitch = new Border { Child = buttons, CornerRadius = new CornerRadius(7), Padding = new Thickness(2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        _modeSwitch[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlHighlightListLowBrush");
        // the switch before the prompt: every part of the row moves one column on
        CommandLineRow.ColumnDefinitions.Insert(0, new ColumnDefinition(GridLength.Auto));
        foreach (var child in CommandLineRow.Children)
        {
            Grid.SetColumn(child, Grid.GetColumn(child) + 1);
        }
        CommandLineRow.Children.Add(_modeSwitch);
        _contextChip = new Border { CornerRadius = new CornerRadius(11), Padding = new Thickness(8, 1), Margin = new Thickness(4, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        _contextChip[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlHighlightListLowBrush");

        _vm.PropertyChanged += OnAssistantPropertyChanged;
        _vm.Left.PropertyChanged += (_, _) => UpdateContextChip();
        _vm.Right.PropertyChanged += (_, _) => UpdateContextChip();
        UpdateAssistant();
    }

    private static ToggleButton ModeButton(string text, string glyph)
    {
        var icon = Services.Icons.IconPacks.Glyph(glyph, Services.Icons.IconPacks.Current) is { } geometry
            ? new Viewbox { Width = 13, Height = 13, Child = Services.Icons.IconPacks.Draw(geometry, Brushes.Gray) }
            : null;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        if (icon is not null)
        {
            content.Children.Add(icon);
        }
        content.Children.Add(new TextBlock { Text = text, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
        var button = new ToggleButton { Content = content, Height = 26, MinHeight = 26, Padding = new Thickness(10, 0), Focusable = false, Classes = { "tb" } };
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        return button;
    }

    private void SetAskMode(bool ask)
    {
        if (_vm is null)
        {
            return;
        }
        _vm.AssistantAskMode = ask && _vm.Ai.Enabled;
        if (_vm.AssistantAskMode)
        {
            _vm.AssistantOpen = true;
        }
        FocusCommandLine();
    }

    private void OnAssistantPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.AssistantOpen) or nameof(MainWindowViewModel.AssistantAskMode) or nameof(MainWindowViewModel.AiOffered)
            or nameof(MainWindowViewModel.ActivePanel))
        {
            UpdateAssistant();
        }
    }

    /// <summary>The panel, the switch and the box as the settings and the mode are now.</summary>
    private void UpdateAssistant()
    {
        if (_vm is null || _modeSwitch is null)
        {
            return;
        }
        var offered = _vm.AiOffered;
        if (!offered)
        {
            _vm.AssistantAskMode = false;
        }
        _modeSwitch.IsVisible = offered;
        var ask = offered && _vm.AssistantAskMode;
        _askButton!.IsChecked = ask;
        _commandButton!.IsChecked = !ask;
        CommandLine.PlaceholderText = ask
            ? Core.Localization.Localizer.T("Tell NextCommander what to do — e.g. “move installers older than a year to D:\\Archive”")
            : _commandPlaceholder;
        CommandLine.InnerLeftContent = ask ? _contextChip : null;
        UpdateContextChip();
        var open = offered && _vm.AssistantOpen;
        if (open && _assistant is null)
        {
            _assistant = new AssistantPanel(_vm);
            _assistant.RequestEdit += (_, text) =>
            {
                _vm.CommandLineText = text;
                SetAskMode(true);
                CommandLine.CaretIndex = text.Length;
            };
            AssistantHost.Child = _assistant;
        }
        AssistantHost.IsVisible = open;
    }

    private void UpdateContextChip()
    {
        if (_vm is null || _contextChip is null || !_vm.AssistantAskMode)
        {
            return;
        }
        var panel = _vm.ActivePanel;
        var marked = panel.Items.Count(i => i.IsMarked);
        _contextChip.Child = new TextBlock
        {
            Text = (panel.CurrentPath?.ToDisplayString() ?? string.Empty) + (marked > 0 ? " · " + Core.Localization.Localizer.T($"{marked} selected") : string.Empty),
            FontSize = 11.5, MaxWidth = 260, TextTrimming = TextTrimming.LeadingCharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" },
        };
        ToolTip.SetTip(_contextChip, Core.Localization.Localizer.T("The assistant works on the active panel"));
    }

    /// <summary>The command line's keys in Ask mode; true when handled.</summary>
    private async Task<bool> AssistantKeyAsync(KeyEventArgs e)
    {
        if (_vm is not { AssistantAskMode: true })
        {
            return false;
        }
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                var text = _vm.CommandLineText.Trim();
                _vm.CommandLineText = string.Empty;
                if (text.Length > 0)
                {
                    await _vm.AskAssistantAsync(text);
                }
                else if (_vm.Assistant.Pending is { } pending)
                {
                    await _vm.RunCardAsync(pending);
                }
                return true;
            case Key.Escape:
                e.Handled = true;
                if (_vm.CommandLineText.Length > 0)
                {
                    _vm.CommandLineText = string.Empty;
                }
                else if (_vm.Assistant.Pending is { } waiting)
                {
                    _vm.CancelCard(waiting);
                }
                else
                {
                    ActiveView.FocusList();
                }
                return true;
            case Key.Tab:
                e.Handled = true;
                ActiveView.FocusList();
                return true;
            default:
                return false;
        }
    }
}
