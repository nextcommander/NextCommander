using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.App.Services;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// The welcome tour (user's request, 6 December 2026): one page of <see cref="WelcomeTour"/> at a time with its keys as
/// key caps; Back / Next (← / →, Enter), Skip the tour (Esc), Finish on the last page.
/// </summary>
public sealed class WelcomeTourWindow : DialogWindow
{
    private readonly IReadOnlyList<WelcomeTourStep> _steps;
    private readonly TextBlock _counter = new() { FontSize = 12 };
    private readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Grid _keys = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 16, RowSpacing = 8 };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Button _skip;
    private readonly Button _back;
    private readonly Button _next;

    public WelcomeTourWindow(IReadOnlyList<WelcomeTourStep> steps)
        : base("Welcome tour", 600)
    {
        _steps = steps;
        _counter[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        Body.Spacing = 12;
        Body.Children.Add(_counter);
        Body.Children.Add(_title);
        Body.Children.Add(_text);
        // the same height on every page: the window does not jump while going through them
        Body.Children.Add(new Border { MinHeight = 230, Margin = new Thickness(0, 6, 0, 0), Child = _keys });
        Body.Children.Add(_dots);
        _skip = AddButton("Skip the tour", Close, isCancel: true);
        _back = AddButton("Back", () => Show(Step - 1));
        _next = AddButton("Next", Next, isDefault: true);
        Show(0);
    }

    /// <summary>The page shown (from 0).</summary>
    public int Step { get; private set; }

    /// <summary>The page's keys as shown (for tests).</summary>
    internal IReadOnlyList<WelcomeTourKey> ShownKeys => _steps[Step].Keys;

    /// <summary>The next page, or closed after the last one.</summary>
    public void Next()
    {
        if (Step >= _steps.Count - 1)
        {
            Close();
            return;
        }
        Show(Step + 1);
    }

    /// <summary>The page before (nothing on the first one).</summary>
    public void Back()
    {
        if (Step > 0)
        {
            Show(Step - 1);
        }
    }

    private void Show(int step)
    {
        Step = Math.Clamp(step, 0, Math.Max(0, _steps.Count - 1));
        if (_steps.Count == 0)
        {
            return;
        }
        var page = _steps[Step];
        _counter.Text = $"Step {Step + 1} of {_steps.Count}";
        _title.Text = page.Title;
        _text.Text = page.Text;
        _keys.Children.Clear();
        _keys.RowDefinitions.Clear();
        for (var i = 0; i < page.Keys.Count; i++)
        {
            _keys.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var caps = KeyCaps(page.Keys[i].Parts);
            var text = new TextBlock { Text = page.Keys[i].Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(caps, i);
            Grid.SetRow(text, i);
            Grid.SetColumn(text, 1);
            _keys.Children.Add(caps);
            _keys.Children.Add(text);
        }
        _dots.Children.Clear();
        for (var i = 0; i < _steps.Count; i++)
        {
            var dot = new Border { Width = i == Step ? 18 : 7, Height = 7, CornerRadius = new CornerRadius(4) };
            dot[!Border.BackgroundProperty] = new DynamicResourceExtension(i == Step ? "SystemControlHighlightAccentBrush" : "NcMwStrongStrokeBrush");
            _dots.Children.Add(dot);
        }
        var last = Step == _steps.Count - 1;
        _back.IsEnabled = Step > 0;
        _skip.IsVisible = !last;
        _next.Content = last ? "Finish" : "Next";
    }

    /// <summary>Ctrl, Shift, P as three key caps with a "+" between them.</summary>
    private static StackPanel KeyCaps(IReadOnlyList<string> parts)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                var plus = new TextBlock { Text = "+", VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
                plus[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
                row.Children.Add(plus);
            }
            row.Children.Add(new Border
            {
                Classes = { "keycap" },
                MinWidth = 28,
                Height = 24,
                Child = new TextBlock { Text = parts[i], FontSize = 12, Classes = { "noloc" } },
            });
        }
        return row;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right when e.KeyModifiers == KeyModifiers.None:
                Next();
                e.Handled = true;
                return;
            case Key.Left when e.KeyModifiers == KeyModifiers.None:
                Back();
                e.Handled = true;
                return;
        }
        base.OnKeyDown(e);
    }
}
