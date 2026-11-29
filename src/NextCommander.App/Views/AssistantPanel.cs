using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.Core.Ai;
using NextCommander.Core.Formatting;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views;

/// <summary>
/// The assistant's panel at the right of the main window (user's request, 29 November 2026; the AI template): a header
/// with the service and how it asks, the conversation (requests, answers, cards of plans with their files, conditions,
/// notes and buttons) and a line on what is shared. The look comes from the theme's own brushes; only the AI mark has the
/// template's gradient.
/// </summary>
public sealed class AssistantPanel : UserControl
{
    private static readonly IBrush s_aiBrush = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop(Color.Parse("#7B5CFF"), 0), new GradientStop(Color.Parse("#00A3FF"), 1) },
    };

    private static readonly IBrush s_danger = new SolidColorBrush(Color.Parse("#E5484D"));
    private static readonly IBrush s_ok = new SolidColorBrush(Color.Parse("#2E9E4F"));
    private static readonly IBrush s_warn = new SolidColorBrush(Color.Parse("#B7791F"));

    private readonly MainWindowViewModel _vm;
    private readonly StackPanel _messages = new() { Spacing = 12, Margin = new Thickness(12, 14) };
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _subtitle = new() { FontSize = 11, Opacity = 0.65, Classes = { "noloc" } };
    private bool _renderQueued;

    public AssistantPanel(MainWindowViewModel vm)
    {
        _vm = vm;
        var logo = Logo(26);
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new TextBlock { Text = "Assistant", FontSize = 14, FontWeight = FontWeight.SemiBold }, _subtitle } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        buttons.Children.AddRange([
            HeaderButton("New conversation", "MiPlus", () =>
            {
                _vm.Assistant.Clear();
                _vm.WelcomeAssistant();
            }),
            HeaderButton("AI settings", "MiGear", () => _ = _vm.ExecuteAsync("nc_Config Operation/AI")),
            HeaderButton("Hide the panel (Ctrl+Shift+I)", "MiX", () => _vm.AssistantOpen = false),
        ]);
        var header = new DockPanel { Margin = new Thickness(14, 10, 10, 10) };
        DockPanel.SetDock(logo, Dock.Left);
        DockPanel.SetDock(buttons, Dock.Right);
        title.Margin = new Thickness(8, 0, 0, 0);
        header.Children.AddRange([logo, buttons, title]);
        var headerLine = Line(header, new Thickness(0, 0, 0, 1));

        _scroll = new ScrollViewer { Content = _messages, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        var shield = Glyph("MiInfo", 12);
        var privacy = new Button { Content = "Privacy", Classes = { "tb", "ghost" }, Padding = new Thickness(4, 0), MinHeight = 0, Height = 20, FontSize = 11 };
        privacy.Click += (_, _) => _ = _vm.ExecuteAsync("nc_Config Operation/AI");
        var footText = new TextBlock { Text = "Only folder paths, file names, sizes and dates are shared — never contents.", FontSize = 11, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
        var foot = new DockPanel { Margin = new Thickness(14, 8) };
        DockPanel.SetDock(shield, Dock.Left);
        DockPanel.SetDock(privacy, Dock.Right);
        foot.Children.AddRange([shield, privacy, footText]);
        var footLine = Line(foot, new Thickness(0, 1, 0, 0));

        var root = new DockPanel();
        DockPanel.SetDock(headerLine, Dock.Top);
        DockPanel.SetDock(footLine, Dock.Bottom);
        root.Children.AddRange([headerLine, footLine, _scroll]);
        Content = root;

        _vm.Assistant.Changed += (_, _) => QueueRender();
        AttachedToVisualTree += (_, _) =>
        {
            _vm.WelcomeAssistant();
            Render();
        };
    }

    private void QueueRender()
    {
        if (_renderQueued)
        {
            return;
        }
        _renderQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _renderQueued = false;
            Render();
        }, DispatcherPriority.Background);
    }

    /// <summary>Draws the conversation again (tests call it to read the panel at once).</summary>
    public void Render()
    {
        _subtitle.Text = Localizer.T(_vm.Settings.AiAssistantAsksEveryChange ? "asks before every change" : "asks before deleting and moving");
        _messages.Children.Clear();
        foreach (var message in _vm.Assistant.Messages)
        {
            _messages.Children.Add(message.FromUser ? UserBubble(message) : Answer(message));
        }
        Dispatcher.UIThread.Post(() => _scroll.ScrollToEnd(), DispatcherPriority.Background);
    }

    /// <summary>The texts shown (tests).</summary>
    public IReadOnlyList<string> Texts => [.. this.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).Where(t => t.Length > 0)];

    /// <summary>The buttons shown (tests).</summary>
    public IReadOnlyList<Button> Buttons => [.. this.GetLogicalDescendants().OfType<Button>()];

    // ---------------------------------------------------------------- parts

    private static Border Logo(double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size / 3.7), Background = s_aiBrush, VerticalAlignment = VerticalAlignment.Top,
        Child = new Viewbox { Width = size * 0.55, Height = size * 0.55, Child = Glyph("MiStar", 16, Brushes.White) },
    };

    private static Control Glyph(string key, double size, IBrush? brush = null)
    {
        var icon = Services.Icons.IconPacks.Glyph(key, Services.Icons.IconPacks.Current) is { } geometry
            ? (Control)Services.Icons.IconPacks.Draw(geometry, brush ?? Brushes.Gray)
            : new Panel();
        return new Viewbox { Width = size, Height = size, Child = icon, VerticalAlignment = VerticalAlignment.Center };
    }

    private static Button HeaderButton(string tip, string glyph, Action click)
    {
        var button = new Button { Content = Glyph(glyph, 14), Classes = { "tb", "ghost" }, Width = 30, Height = 30, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => click();
        return button;
    }

    private static Border Line(Control child, Thickness thickness)
    {
        var border = new Border { Child = child, BorderThickness = thickness };
        border[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcMwStrokeBrush");
        return border;
    }

    private static Control UserBubble(AssistantMessage message)
    {
        var bubble = new Border
        {
            CornerRadius = new CornerRadius(14, 14, 4, 14), Padding = new Thickness(12, 7), MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Right,
            Child = new SelectableTextBlock { Text = message.Text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, Classes = { "noloc" } },
        };
        bubble[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlHighlightAccentBrush");
        return bubble;
    }

    private Control Answer(AssistantMessage message)
    {
        var body = new StackPanel { Spacing = 6 };
        if (message.Thinking)
        {
            body.Children.Add(new TextBlock { Text = message.Text, Opacity = 0.65, FontStyle = FontStyle.Italic });
        }
        else if (message.Text.Length > 0)
        {
            body.Children.Add(new SelectableTextBlock { Text = message.Text, TextWrapping = TextWrapping.Wrap });
        }
        if (message.Card is { } card)
        {
            body.Children.Add(Card(card));
        }
        if (message.Suggestions.Count > 0)
        {
            var list = new StackPanel { Spacing = 6 };
            foreach (var suggestion in message.Suggestions)
            {
                var button = new Button
                {
                    Classes = { "tb" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6),
                    Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Glyph("MiStar", 13), new TextBlock { Text = suggestion, TextWrapping = TextWrapping.Wrap } } },
                };
                var text = suggestion;
                button.Click += (_, _) => _ = _vm.AskAssistantAsync(Localizer.T(text));
                list.Children.Add(button);
            }
            body.Children.Add(list);
            if (_vm.Assistant.Messages.Count == 1)
            {
                body.Children.Add(new TextBlock { Text = "Ctrl+K asks from the bottom bar; Enter runs a plan, Esc cancels it.", FontSize = 11.5, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
            }
        }
        if (message.Actions.Count > 0)
        {
            body.Children.Add(ActionRow(message.Actions));
        }
        if (message.Usage is { } usage)
        {
            body.Children.Add(new TextBlock { Text = usage, FontSize = 10.5, Opacity = 0.5, Classes = { "noloc" } });
        }
        var avatar = Logo(24);
        var row = new DockPanel();
        DockPanel.SetDock(avatar, Dock.Left);
        body.Margin = new Thickness(8, 0, 0, 0);
        row.Children.AddRange([avatar, body]);
        return row;
    }

    private static WrapPanel ActionRow(IEnumerable<AssistantAction> actions)
    {
        var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var action in actions)
        {
            var button = new Button { Content = action.Text, Classes = { "tb" }, Padding = new Thickness(10, 0), Height = 28, MinHeight = 28, FontSize = 12.5 };
            if (action.Primary)
            {
                button.Classes.Add("primary");
            }
            if (action.Danger)
            {
                button.Foreground = s_danger;
            }
            var run = action.Run;
            button.Click += (_, _) => _ = run();
            row.Children.Add(button);
        }
        return row;
    }

    private static string What(IReadOnlyList<VfsEntry> files) =>
        files.Count == 1 ? $"“{files[0].Name}”" : Localizer.T($"{files.Count} items");

    private static string IconOf(AssistantIntent intent) => intent switch
    {
        AssistantIntent.Delete => "nc_Delete",
        AssistantIntent.Move => "nc_RenMov",
        AssistantIntent.Copy => "nc_Copy",
        AssistantIntent.Zip => "nc_PackFiles",
        AssistantIntent.Rename => "nc_MultiRenameFiles",
        AssistantIntent.NewFolder => "nc_MkDir",
        AssistantIntent.Compare => "nc_CompareDirs",
        _ => "nc_SelectAll",
    };

    private Control Card(AssistantCard card)
    {
        var plan = card.Plan;
        var danger = plan.Intent == AssistantIntent.Delete && card.Status == AssistantCardStatus.Pending;
        var stack = new StackPanel();
        var size = SizeFormatter.Human(card.Files.Sum(f => f.Size));
        var (title, sub) = card.Status == AssistantCardStatus.Info
            ? (card.InfoTitle ?? string.Empty, card.InfoText ?? string.Empty)
            : plan.Intent switch
            {
                AssistantIntent.NewFolder => (Localizer.T("New folder"), card.Folder.ToDisplayString()),
                AssistantIntent.Delete => (Localizer.T($"Delete {What(card.Files)}"), size + " · " + card.Folder.ToDisplayString()),
                AssistantIntent.Move => (Localizer.T($"Move {What(card.Files)}"), size + " → " + card.Target?.ToDisplayString()),
                AssistantIntent.Copy => (Localizer.T($"Copy {What(card.Files)}"), size + " → " + card.Target?.ToDisplayString()),
                AssistantIntent.Zip => (Localizer.T($"Zip {What(card.Files)}"), size + " · " + card.Folder.ToDisplayString()),
                AssistantIntent.Rename => (Localizer.T($"Rename {What(card.Files)}"), card.Folder.ToDisplayString()),
                _ => (string.Empty, string.Empty),
            };
        if (card.Files.Count == 0 && plan.Intent != AssistantIntent.NewFolder && card.Status == AssistantCardStatus.Pending)
        {
            title = Localizer.T("Nothing matches");
        }
        var icon = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Top,
            Child = new Viewbox { Width = 16, Height = 16, Child = MenuIcons.Create(IconOf(plan.Intent)) ?? new Panel() },
        };
        icon[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlHighlightListLowBrush");
        var head = new DockPanel { Margin = new Thickness(12, 10) };
        DockPanel.SetDock(icon, Dock.Left);
        var titles = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
        titles.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Classes = { "noloc" } });
        if (sub.Length > 0)
        {
            titles.Children.Add(new TextBlock { Text = sub, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Classes = { "noloc" } });
        }
        head.Children.AddRange([icon, titles]);
        stack.Children.Add(head);

        // what was understood: the conditions (a × widens the search while it can still change)
        var conditions = plan.Criteria.Describe(b => SizeFormatter.Human(b));
        if (!card.FixedFiles && conditions.Count > 0)
        {
            var chips = new WrapPanel { ItemSpacing = 4, LineSpacing = 4, Margin = new Thickness(12, 0, 12, 8) };
            chips.Children.Add(new TextBlock { Text = "Understood as", FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
            var editable = card.Status is AssistantCardStatus.Pending or AssistantCardStatus.Info;
            foreach (var (key, text) in conditions)
            {
                chips.Children.Add(Chip(Localizer.T(text), editable ? () => _ = _vm.WidenCardAsync(card, key) : null));
            }
            stack.Children.Add(chips);
        }
        else if (card.FixedFiles && card.Files.Count > 0 && card.Status != AssistantCardStatus.Info)
        {
            var chips = new WrapPanel { Margin = new Thickness(12, 0, 12, 8) };
            chips.Children.Add(Chip(Localizer.T($"{card.Files.Count} chosen items"), null));
            stack.Children.Add(chips);
        }

        // a zip's or a new folder's name, while it can still change
        if (card.Status == AssistantCardStatus.Pending && plan.Intent is AssistantIntent.Zip or AssistantIntent.NewFolder)
        {
            var name = new TextBox { Text = card.Name, Height = 26, MinHeight = 26, FontSize = 12.5, Padding = new Thickness(6, 2), Classes = { "noloc" } };
            Avalonia.Automation.AutomationProperties.SetName(name, "Name");
            name.TextChanged += (_, _) => card.Name = name.Text;
            var row = new DockPanel { Margin = new Thickness(12, 0, 12, 8) };
            var label = new TextBlock { Text = "Name", FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            DockPanel.SetDock(label, Dock.Left);
            row.Children.AddRange([label, name]);
            stack.Children.Add(row);
        }

        // the files (a rename: old → new)
        if (card.Files.Count > 0)
        {
            var files = new StackPanel { Margin = new Thickness(0, 2) };
            foreach (var file in card.Files.Take(6))
            {
                files.Children.Add(FileRow(file, card));
            }
            if (card.Files.Count > 6)
            {
                files.Children.Add(new TextBlock { Text = Localizer.T($"and {card.Files.Count - 6} more"), FontSize = 11.5, Opacity = 0.6, Margin = new Thickness(12, 2, 12, 4) });
            }
            stack.Children.Add(Line(new ScrollViewer { Content = files, MaxHeight = 200 }, new Thickness(0, 1, 0, 0)));
        }

        // notes, then what can be done (or what happened)
        if (card.Status == AssistantCardStatus.Pending && Notes(card) is { Count: > 0 } notes)
        {
            var note = new TextBlock { FontSize = 11.5, Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
            for (var i = 0; i < notes.Count; i++)
            {
                if (i > 0)
                {
                    note.Inlines!.Add(new Run(" · "));
                }
                note.Inlines!.Add(new Run(Localizer.T(notes[i].Text)) { Foreground = notes[i].Warn ? s_warn : null, FontWeight = notes[i].Warn ? FontWeight.SemiBold : FontWeight.Normal });
            }
            var noteBox = new Border { Child = note, Padding = new Thickness(12, 8) };
            noteBox[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlHighlightListLowBrush");
            stack.Children.Add(noteBox);
        }
        stack.Children.Add(Line(Footer(card), new Thickness(0, 1, 0, 0)));

        var border = new Border { Child = stack, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), ClipToBounds = true };
        border[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlBackgroundAltHighBrush");
        if (danger)
        {
            border.BorderBrush = s_danger;
        }
        else
        {
            border[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcMwStrokeBrush");
        }
        return border;
    }

    private static Control Chip(string text, Action? remove)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Children = { new TextBlock { Text = text, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } } } };
        if (remove is not null)
        {
            var x = new Button { Content = Glyph("MiX", 9), Classes = { "tb", "ghost" }, Width = 16, Height = 16, MinHeight = 16, Padding = new Thickness(0) };
            ToolTip.SetTip(x, "Remove this condition");
            x.Click += (_, _) => remove();
            content.Children.Add(x);
        }
        var chip = new Border { Child = content, CornerRadius = new CornerRadius(11), Padding = new Thickness(8, 2, remove is null ? 8 : 4, 2), Height = 22 };
        chip.Background = new SolidColorBrush(Color.FromArgb(28, 123, 92, 255));
        return chip;
    }

    private static Control FileRow(VfsEntry file, AssistantCard card)
    {
        var name = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
        if (card.NewName is { } newName && card.Status == AssistantCardStatus.Pending)
        {
            name.Inlines!.Add(new Run(file.Name) { TextDecorations = TextDecorations.Strikethrough, Foreground = Brushes.Gray });
            name.Inlines!.Add(new LineBreak());
            name.Inlines!.Add(new Run(newName(file)) { Foreground = s_ok });
        }
        else
        {
            name.Text = file.Name + (file.IsDirectory ? "/" : string.Empty);
        }
        var meta = new TextBlock
        {
            Text = (file.IsDirectory ? Localizer.T("Folder") : SizeFormatter.Human(file.Size)) + " · " + file.LastWriteTime.ToString("d", System.Globalization.CultureInfo.CurrentCulture),
            FontSize = 11.5, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Classes = { "noloc" },
        };
        var row = new DockPanel { Margin = new Thickness(12, 3) };
        DockPanel.SetDock(meta, Dock.Right);
        row.Children.AddRange([meta, name]);
        return row;
    }

    private List<(string Text, bool Warn)> Notes(AssistantCard card)
    {
        var notes = new List<(string, bool)>();
        if (_vm.Settings.AiAssistantPreview && card.Files.Count > 0)
        {
            notes.Add(("Marked in the panel", false));
        }
        if (card.Plan.Intent == AssistantIntent.Delete)
        {
            notes.Add(("Goes to the Recycle Bin — you can undo", false));
        }
        if (card.TargetIsNew && card.Target is { } target)
        {
            notes.Add((Localizer.T($"Creates the folder {target.ToDisplayString()}"), false));
        }
        var replaced = card.Files.Count(f => card.TargetNames.Contains(f.Name));
        if (replaced > 0)
        {
            notes.Add((Localizer.T($"{replaced} already exist there; you will be asked about them"), true));
        }
        if (card.Plan.Intent == AssistantIntent.Move && card.Target is { IsLocal: true } t && card.Folder.IsLocal
            && !string.Equals(Path.GetPathRoot(t.Path), Path.GetPathRoot(card.Folder.Path), StringComparison.OrdinalIgnoreCase))
        {
            notes.Add(("Another drive: the files are copied, then removed", false));
        }
        return notes;
    }

    private Control Footer(AssistantCard card)
    {
        switch (card.Status)
        {
            case AssistantCardStatus.Info:
                return card.Actions.Count > 0 ? new Border { Padding = new Thickness(12, 8, 12, 10), Child = ActionRow(card.Actions) } : new Panel();
            case AssistantCardStatus.Pending:
                if (card.Files.Count == 0 && card.Plan.Intent != AssistantIntent.NewFolder)
                {
                    return new TextBlock { Text = "Remove a condition to widen the search, or describe the files differently.", FontSize = 11.5, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8) };
                }
                var runText = card.Plan.Intent switch
                {
                    AssistantIntent.Delete => "Delete",
                    AssistantIntent.Move => "Move",
                    AssistantIntent.Copy => "Copy",
                    AssistantIntent.Zip => "Create zip",
                    AssistantIntent.Rename => "Rename",
                    _ => "Create",
                };
                AssistantAction[] actions =
                [
                    new(runText, () => _vm.RunCardAsync(card), Primary: card.Plan.Intent != AssistantIntent.Delete, Danger: card.Plan.Intent == AssistantIntent.Delete),
                    new("Change request", () =>
                    {
                        _vm.CancelCard(card);
                        _vm.AssistantAskMode = true;
                        RequestEdit?.Invoke(this, _vm.Assistant.Messages.LastOrDefault(m => m.FromUser)?.Text ?? string.Empty);
                        return Task.CompletedTask;
                    }),
                    new("Cancel", () =>
                    {
                        _vm.CancelCard(card);
                        return Task.CompletedTask;
                    }),
                ];
                return new Border { Padding = new Thickness(12, 8, 12, 10), Child = ActionRow(actions) };
            case AssistantCardStatus.Running:
                return new TextBlock { Text = "Working...", FontSize = 12.5, Opacity = 0.75, Margin = new Thickness(12, 8) };
            case AssistantCardStatus.Done:
                var done = new DockPanel { Margin = new Thickness(12, 8) };
                var check = Glyph("MiCheck", 14, s_ok);
                DockPanel.SetDock(check, Dock.Left);
                done.Children.Add(check);
                if (card.Undo is not null)
                {
                    var undo = new Button { Content = "Undo", Classes = { "tb", "ghost" }, Height = 24, MinHeight = 24, Padding = new Thickness(8, 0) };
                    undo.Click += (_, _) => _ = _vm.UndoCardAsync(card);
                    DockPanel.SetDock(undo, Dock.Right);
                    done.Children.Add(undo);
                }
                done.Children.Add(new TextBlock { Text = card.Result, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } });
                return done;
            case AssistantCardStatus.Undone:
                return new TextBlock { Text = "Undone — everything is back as it was.", FontSize = 12.5, Opacity = 0.7, Margin = new Thickness(12, 8) };
            default:
                return new TextBlock { Text = card.Result ?? Localizer.T("Cancelled — nothing was changed."), FontSize = 12.5, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 8), Classes = { "noloc" } };
        }
    }

    /// <summary>"Change request": the request goes back into the bottom bar to be edited.</summary>
    public event EventHandler<string>? RequestEdit;
}
