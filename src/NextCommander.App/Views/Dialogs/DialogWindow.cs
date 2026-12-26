using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.App.Services.Design;

namespace NextCommander.App.Views.Dialogs;

/// <summary>The tone of a small dialog's header badge: information, a warning, or something destructive.</summary>
public enum DialogTone
{
    Info,
    Warn,
    Bad,
}

/// <summary>Extras of a question asked through <c>IDialogService.ConfirmAsync</c>.</summary>
public sealed record ConfirmOptions(DialogTone Tone = DialogTone.Info, string? Icon = null, IReadOnlyList<string>? Items = null, int MoreItems = 0);

/// <summary>Extras of a text input asked through <c>IDialogService.PromptAsync</c>.</summary>
public sealed record PromptOptions(string? Icon = null, string? FieldIcon = null, string? Meta = null, string? ConfirmText = null,
    string? Hint = null, Func<string, string?>? Validate = null);

/// <summary>
/// Base for small code-built dialogs: title, content area, right-aligned button row. <see cref="SetHeader"/> gives it the
/// skeleton of docs/design.md instead (a badge, title and meta line on top, a footer bar with the key hints), which the
/// small input and message dialogs use; the others keep their own layout.
/// </summary>
public class DialogWindow : Window
{
    private readonly DockPanel _root;
    private readonly StackPanel _buttons;
    private readonly List<(Button Button, bool IsDefault, bool IsCancel)> _added = [];
    private HintRow? _hints;
    private bool _skeleton;

    protected DialogWindow(string title, double width = 460)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        Body = new StackPanel { Spacing = 10, Margin = new Thickness(16, 14, 16, 8) };
        _buttons = new StackPanel { Classes = { "buttonrow" }, Margin = new Thickness(16, 4, 16, 14) };
        _root = new DockPanel();
        DockPanel.SetDock(_buttons, Dock.Bottom);
        _root.Children.Add(_buttons);
        _root.Children.Add(Body);
        Content = _root;
    }

    protected StackPanel Body { get; }

    /// <summary>The meta line under the title of the skeleton's header (null without a header).</summary>
    protected TextBlock? HeaderMeta { get; private set; }

    /// <summary>The panel under the meta line, for small tags.</summary>
    protected WrapPanel? HeaderTags { get; private set; }

    /// <summary>
    /// Gives the dialog the skeleton: the header (a badge with <paramref name="icon"/> in the <paramref name="tone"/>'s color,
    /// the title, a meta line) and a footer bar holding the buttons and the key hints.
    /// </summary>
    protected void SetHeader(string icon, string title, string? meta = null, DialogTone tone = DialogTone.Info, bool translateMeta = true)
    {
        if (_skeleton)
        {
            return;
        }
        _skeleton = true;
        Nc.Apply(this);
        var badge = new Border { Classes = { "nc-dlg-badge" }, Child = Nc.Icon(icon, 22, null, 1.7) };
        if (tone != DialogTone.Info)
        {
            badge.Classes.Add(tone == DialogTone.Warn ? "warn" : "bad");
        }
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        HeaderMeta = new TextBlock { Text = meta, Classes = { "nc-meta" }, TextWrapping = TextWrapping.Wrap, IsVisible = !string.IsNullOrEmpty(meta) };
        if (!translateMeta)
        {
            HeaderMeta.Classes.Add("noloc");
        }
        text.Children.Add(HeaderMeta);
        HeaderTags = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), IsVisible = false };
        text.Children.Add(HeaderTags);
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(22, 10, 22, 2) };
        text.Margin = new Thickness(14, 0, 0, 0);
        Grid.SetColumn(text, 1);
        header.Children.Add(badge);
        header.Children.Add(text);
        DockPanel.SetDock(header, Dock.Top);

        _root.Children.Remove(_buttons);
        _buttons.Margin = new Thickness(0);
        _hints = new HintRow { VerticalAlignment = VerticalAlignment.Center };
        var footer = Nc.Footer([_hints], _buttons);
        footer.Padding = new Thickness(22, 12, 16, 12);
        DockPanel.SetDock(footer, Dock.Bottom);
        _root.Children.Insert(0, header);
        _root.Children.Insert(1, footer);
        Body.Margin = new Thickness(22, 12, 22, 8);
        Body.Spacing = 14;
        foreach (var (button, _, _) in _added)
        {
            Restyle(button);
        }
        RefreshHints();
    }

    private static void Restyle(Button button)
    {
        button.Classes.Remove("dialog");
        button.Classes.Add("nc");
        button.Classes.Add("sm");
        button.Classes.Add("dlg");
    }

    private void RefreshHints()
    {
        if (_hints is null)
        {
            return;
        }
        _hints.Children.Clear();
        if (_added.Count is < 2 or > 3)
        {
            return;
        }
        foreach (var (key, button) in new[]
        {
            ("Enter", _added.FirstOrDefault(a => a.IsDefault).Button),
            ("Esc", _added.FirstOrDefault(a => a.IsCancel).Button),
        })
        {
            if (button?.Content is not string label)
            {
                continue;
            }
            var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            hint.Children.Add(Nc.Kbd(key));
            hint.Children.Add(new TextBlock { Text = label, Classes = { "nc-hint" }, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center });
            _hints.Children.Add(hint);
        }
    }

    /// <summary>Closes the dialog (its result stays the cancel value) when <paramref name="token"/> is raised.</summary>
    public void CloseWhen(CancellationToken token)
    {
        if (!token.CanBeCanceled)
        {
            return;
        }
        Opened += (_, _) =>
        {
            if (token.IsCancellationRequested)
            {
                Close();
            }
        };
        var registration = token.Register(() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible)
            {
                Close();
            }
        }));
        Closed += (_, _) => registration.Dispose();
    }

    protected Button AddButton(string text, Action onClick, bool isDefault = false, bool isCancel = false, bool danger = false)
    {
        var button = new Button
        {
            Content = text,
            IsDefault = isDefault,
            IsCancel = isCancel,
            Classes = { "dialog" },
        };
        button.Click += (_, _) => onClick();
        _buttons.Children.Add(button);
        _added.Add((button, isDefault, isCancel));
        if (danger)
        {
            button.Classes.Add("danger");
        }
        if (_skeleton)
        {
            Restyle(button);
            RefreshHints();
        }
        return button;
    }

    protected static TextBlock Label(string text, bool bold = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }
}

/// <summary>Message with a set of buttons; returns the value of the clicked button (default when closed).</summary>
public sealed class ChoiceDialog<T> : DialogWindow
{
    private const int MaxMessageInMeta = 110;

    public ChoiceDialog(string title, string message, IReadOnlyList<(string Text, T Value)> choices, T cancelValue, int defaultIndex = 0, double width = 460,
        DialogTone tone = DialogTone.Info, string? icon = null, IReadOnlyList<string>? items = null, int moreItems = 0, bool dangerDefault = false)
        : base(title, width)
    {
        Result = cancelValue;
        var oneLine = message.Length <= MaxMessageInMeta && !message.Contains('\n');
        SetHeader(icon ?? tone switch { DialogTone.Warn or DialogTone.Bad => Nc.Icons.Warning, _ => Nc.Icons.Info }, title, oneLine ? message : null, tone);
        if (!oneLine)
        {
            Body.Children.Add(Label(message));
        }
        if (items is { Count: > 0 })
        {
            Body.Children.Add(ItemList(items, moreItems));
        }
        for (var i = 0; i < choices.Count; i++)
        {
            var (text, value) = choices[i];
            AddButton(text, () =>
            {
                Result = value;
                Close();
            }, isDefault: i == defaultIndex, isCancel: EqualityComparer<T>.Default.Equals(value, cancelValue), danger: dangerDefault && i == defaultIndex);
        }
    }

    public T Result { get; private set; }

    internal static Border ItemList(IReadOnlyList<string> items, int more)
    {
        var rows = new StackPanel();
        void Add(Control content)
        {
            rows.Children.Add(new Border
            {
                Padding = new Thickness(12, 8),
                BorderThickness = new Thickness(0, rows.Children.Count == 0 ? 0 : 1, 0, 0),
                [!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("NcLineBrush"),
                Child = content,
            });
        }
        foreach (var item in items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(Nc.Icon(Nc.Icons.File, 15));
            row.Children.Add(new TextBlock { Text = item, Classes = { "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            Add(row);
        }
        if (more > 0)
        {
            Add(new TextBlock { Text = $"and {more:N0} more", Classes = { "nc-hint" } });
        }
        return new Border { Classes = { "nc-card" }, Padding = new Thickness(0), ClipToBounds = true, Child = rows };
    }
}

/// <summary>Single text input.</summary>
public sealed class InputDialog : DialogWindow
{
    private const int MaxLabelLength = 70;

    private readonly TextBox _input;
    private readonly Border _combo;
    private readonly TextBlock _hint;
    private readonly string? _fixedHint;
    private readonly Func<string, string?>? _validate;
    private readonly Button _confirm;

    public InputDialog(string title, string message, string initialText, bool selectBaseName, PromptOptions? options = null)
        : base(title)
    {
        options ??= new PromptOptions();
        _validate = options.Validate;
        _fixedHint = options.Hint;
        SetHeader(options.Icon ?? Nc.Icons.Pencil, title, options.Meta, translateMeta: false);

        _input = new TextBox { Text = initialText, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(_input, message);
        _combo = Nc.Combo(_input, options.FieldIcon ?? options.Icon ?? Nc.Icons.Pencil);
        _hint = new TextBlock { Classes = { "nc-hint" }, IsVisible = options.Hint is not null, Text = options.Hint };
        var field = new StackPanel { Spacing = 7 };
        if (message.Length > MaxLabelLength || message.Contains('\n'))
        {
            field.Children.Add(new TextBlock { Text = message, Classes = { "nc-meta" }, TextWrapping = TextWrapping.Wrap });
        }
        else
        {
            field.Children.Add(new TextBlock { Text = message, Classes = { "nc-label" }, TextWrapping = TextWrapping.Wrap });
        }
        field.Children.Add(_combo);
        field.Children.Add(_hint);
        Body.Children.Add(field);

        _confirm = AddButton(options.ConfirmText ?? "OK", () =>
        {
            Result = _input.Text;
            Close();
        }, isDefault: true);
        AddButton("Cancel", Close, isCancel: true);
        _input.TextChanged += (_, _) => Check();
        Check();

        Opened += (_, _) =>
        {
            _input.Focus();
            var text = _input.Text ?? string.Empty;
            var dot = selectBaseName ? text.LastIndexOf('.') : -1;
            _input.SelectionStart = 0;
            _input.SelectionEnd = dot > 0 ? dot : text.Length;
        };
    }

    public string? Result { get; private set; }

    public TextBox Box => _input;

    public Button ConfirmButton => _confirm;

    /// <summary>What is wrong with the typed text (null: nothing); the confirm button is off meanwhile.</summary>
    public string? Problem { get; private set; }

    private void Check()
    {
        Problem = _validate?.Invoke(_input.Text ?? string.Empty);
        _combo.Classes.Set("err", Problem is not null);
        _confirm.IsEnabled = Problem is null;
        _hint.Classes.Set("bad", Problem is not null);
        _hint.Text = Problem ?? _fixedHint;
        _hint.IsVisible = !string.IsNullOrEmpty(_hint.Text);
    }
}

/// <summary>
/// The footer's key hints in a row, as many as fit beside the buttons: a hint that does not fit is left out instead of
/// running under them (a long button text: "Esc Cancel" under "Open privacy settings", user's report, 19 December 2026).
/// </summary>
internal sealed class HintRow : Panel
{
    private const double Spacing = 16;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            var next = width + (width > 0 ? Spacing : 0) + child.DesiredSize.Width;
            if (next > availableSize.Width)
            {
                break;
            }
            width = next;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (var child in Children)
        {
            var width = child.DesiredSize.Width;
            var fits = x + width <= finalSize.Width + 0.5;
            child.Arrange(fits ? new Rect(x, 0, width, finalSize.Height) : default);
            child.Opacity = fits ? 1 : 0;
            x = fits ? x + width + Spacing : double.PositiveInfinity;
        }
        return finalSize;
    }
}
