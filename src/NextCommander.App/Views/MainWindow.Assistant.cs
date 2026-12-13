using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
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
            var grip = new Border
            {
                Width = 5,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.SizeWestEast),
            };
            DockPanel.SetDock(grip, Dock.Left);
            WireAssistantGrip(grip);
            AssistantHost.Child = new DockPanel { Children = { grip, _assistant } };
            AssistantHost.Width = AssistantWidth(_vm.Settings.AiAssistantWidth);
        }
        AssistantHost.IsVisible = open;
    }

    /// <summary>The narrowest and the widest the assistant's panel is dragged to (at most 70% of the window).</summary>
    internal const double AssistantMinWidth = 300;

    private double AssistantWidth(double wanted) =>
        Math.Clamp(wanted, AssistantMinWidth, Math.Max(AssistantMinWidth, (Bounds.Width > 0 ? Bounds.Width : 1400) * 0.7));

    /// <summary>The panel's left edge: dragged to the left it gets wider; the width is kept in the settings.</summary>
    private void WireAssistantGrip(Border grip)
    {
        double? start = null;
        var startWidth = 0d;
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
            {
                return;
            }
            start = e.GetPosition(this).X;
            startWidth = AssistantHost.Bounds.Width;
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (start is { } x)
            {
                AssistantHost.Width = AssistantWidth(startWidth - (e.GetPosition(this).X - x));
            }
        };
        grip.PointerReleased += (_, e) =>
        {
            if (start is null || _vm is null)
            {
                return;
            }
            start = null;
            e.Pointer.Capture(null);
            _vm.Settings.AiAssistantWidth = AssistantHost.Width;
            _vm.SaveSettings();
        };
    }

    /// <summary>Drags the panel's edge by <paramref name="dx"/> pixels (tests).</summary>
    internal void DragAssistantEdge(double dx)
    {
        AssistantHost.Width = AssistantWidth(AssistantHost.Bounds.Width - dx);
        if (_vm is not null)
        {
            _vm.Settings.AiAssistantWidth = AssistantHost.Width;
        }
    }

    /// <summary>The panel's width now (tests).</summary>
    internal double AssistantPanelWidth => AssistantHost.Width;
}
