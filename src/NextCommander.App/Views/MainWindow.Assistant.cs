using System.ComponentModel;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Views;

/// <summary>
/// The assistant in the main window (user's requests, 29 November 2026; the AI template, without changing the look of the
/// rest): its panel at the right, with its own prompt box at the bottom (the command line stays a command line). Shown
/// while the AI features and the assistant are on (Configuration > Operation > AI) and opened (Ctrl+Shift+I, Ctrl+K, the
/// toolbar's button).
/// </summary>
public partial class MainWindow
{
    private AssistantPanel? _assistant;
    private bool _assistantWired;

    /// <summary>The assistant's panel (tests).</summary>
    public AssistantPanel? Assistant => _assistant;

    private void WireAssistant()
    {
        if (_vm is null || _assistantWired)
        {
            return;
        }
        _assistantWired = true;
        _vm.PropertyChanged += OnAssistantPropertyChanged;
        _vm.AssistantFocusRequested += (_, _) =>
        {
            UpdateAssistant();
            _assistant?.FocusInput();
        };
        UpdateAssistant();
    }

    private void OnAssistantPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.AssistantOpen) or nameof(MainWindowViewModel.AssistantAvailable))
        {
            UpdateAssistant();
        }
    }

    /// <summary>The panel as the settings and its state are now.</summary>
    private void UpdateAssistant()
    {
        if (_vm is null)
        {
            return;
        }
        var open = _vm.AssistantAvailable && _vm.AssistantOpen;
        if (open && _assistant is null)
        {
            _assistant = new AssistantPanel(_vm);
            AssistantHost.Child = _assistant;
        }
        AssistantHost.IsVisible = open;
    }
}
