using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Layout;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Views;

/// <summary>
/// The strip above the command line (<see cref="MainWindowViewModel.Notice"/>; user's request, 7 December 2026): the
/// disk cleanup by itself and a nearly full disk. A text, a button running its command, a × closing it.
/// </summary>
public partial class MainWindow
{
    private bool _noticeWired;

    private void WireNotice()
    {
        if (_vm is null || _noticeWired)
        {
            return;
        }
        _noticeWired = true;
        _vm.PropertyChanged += OnNoticePropertyChanged;
        UpdateNotice();
    }

    private void OnNoticePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.Notice))
        {
            UpdateNotice();
        }
    }

    /// <summary>The strip as the notice is now (none: hidden).</summary>
    private void UpdateNotice()
    {
        var notice = _vm?.Notice;
        NoticeHost.IsVisible = notice is not null;
        if (notice is null)
        {
            NoticeHost.Child = null;
            return;
        }
        var row = new DockPanel();
        var close = new Button
        {
            Content = "×",
            Padding = new Avalonia.Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Avalonia.Media.Brushes.Transparent,
        };
        ToolTip.SetTip(close, "Close");
        close.Click += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.Notice = null;
            }
        };
        DockPanel.SetDock(close, Dock.Right);
        row.Children.Add(close);
        if (notice.SecondText is { } secondText)
        {
            var second = new Button { Content = secondText, Margin = new Avalonia.Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center };
            second.Classes.Add("noloc"); // already translated
            second.Click += async (_, _) =>
            {
                if (_vm is not null)
                {
                    await _vm.RunNoticeAsync(second: true);
                }
            };
            DockPanel.SetDock(second, Dock.Right);
            row.Children.Add(second);
        }
        if (notice.ActionText is { } actionText)
        {
            var action = new Button { Content = actionText, Margin = new Avalonia.Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            action.Classes.Add("noloc"); // already translated
            action.Click += async (_, _) =>
            {
                if (_vm is not null)
                {
                    await _vm.RunNoticeAsync();
                }
            };
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
        }
        var text = new TextBlock { Text = notice.Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        text.Classes.Add("noloc"); // formatted and translated by the view model
        row.Children.Add(text);
        NoticeHost.Child = row;
    }

    /// <summary>The strip's content (tests).</summary>
    public Control? NoticeContent => NoticeHost.Child;
}
