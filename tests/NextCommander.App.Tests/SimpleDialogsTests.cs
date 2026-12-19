using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The small dialogs on the shared skeleton (docs/design.md): header, key hints, validation, results.</summary>
[Collection("Appearance")]
public sealed class SimpleDialogsTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        Localizer.Current = null;
        UiLocalization.Untranslated = null;
        App.ApplyColorTheme(null);
        _fx.Dispose();
    }

    private static void Release(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, PhysicalKey.None, null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static List<Button> Buttons(Control root) => [.. root.GetLogicalDescendants().OfType<Button>().Where(b => b is not Avalonia.Controls.Primitives.ToggleButton)];

    private static Button Named(Control root, string text) => Buttons(root).Single(b => b.Content as string == text);

    private static List<string> Texts(Control root) => [.. root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    private async Task<T> ShowAsync<T>(T dialog) where T : Window
    {
        await _fx.OpenAsync();
        _fx.Track(dialog);
        dialog.Show();
        await SettleAsync(4);
        return dialog;
    }

    [AvaloniaFact]
    public async Task The_input_dialog_has_the_header_the_hints_and_the_confirm_text()
    {
        var options = new PromptOptions(NextCommander.App.Services.Design.Nc.Icons.FolderPlus, Meta: @"N:\Projects", ConfirmText: "Create");
        var dialog = await ShowAsync(new InputDialog("New folder", "Folder name:", "Docs", false, options));

        var texts = Texts(dialog);
        Assert.Contains("New folder", texts);
        Assert.Contains(@"N:\Projects", texts);
        Assert.Contains("Folder name:", texts);
        var create = Named(dialog, "Create");
        Assert.True(create.IsDefault);
        Assert.True(Named(dialog, "Cancel").IsCancel);
        Assert.Contains("Enter", texts);
        Assert.Contains("Esc", texts);
        Assert.Equal("Docs", dialog.Box.Text);

        create.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("Docs", dialog.Result);
    }

    [AvaloniaFact]
    public async Task Key_hints_that_do_not_fit_beside_the_buttons_are_left_out()
    {
        // user's report, 19 December 2026: "Esc Cancel" ran under "Open privacy settings"
        var dialog = await ShowAsync(new ChoiceDialog<bool>("Permission needed", "macOS lets applications read the Trash only with Full Disk Access.\n\nTurn NextCommander on there.",
            [("Open privacy settings", true), ("Cancel", false)], false));
        foreach (var (width, expected) in new[] { (440.0, -1), (760.0, 2) })
        {
            dialog.Width = width;
            await SettleAsync(4);
            var buttons = Buttons(dialog).Select(b => new Avalonia.Rect(b.TranslatePoint(default, dialog)!.Value, b.Bounds.Size)).ToList();
            var shown = dialog.GetVisualDescendants().OfType<HintRow>().Single().Children
                .Where(h => h.Opacity > 0 && h.Bounds.Width > 0)
                .Select(h => new Avalonia.Rect(h.TranslatePoint(default, dialog)!.Value, h.Bounds.Size)).ToList();
            Assert.All(shown, hint => Assert.DoesNotContain(buttons, b => b.Intersects(hint)));
            if (expected >= 0)
            {
                Assert.Equal(expected, shown.Count); // wide enough: Enter and Esc
            }
        }
    }

    [AvaloniaFact]
    public async Task The_input_dialog_without_options_keeps_OK_and_Cancel()
    {
        var dialog = await ShowAsync(new InputDialog("Rename", "New name:", "a.txt", true));
        Assert.True(Named(dialog, "OK").IsDefault);
        Assert.True(Named(dialog, "Cancel").IsCancel);
        Release(dialog, Key.Escape);
        await SettleAsync(2);
        Assert.Null(dialog.Result);
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_name_that_does_not_pass_the_check_turns_the_field_red_and_the_button_off()
    {
        const string message = "The name cannot contain a folder separator. Use F6 to move.";
        var options = new PromptOptions(ConfirmText: "Rename", Validate: name => name.Contains('/') ? message : null);
        var dialog = await ShowAsync(new InputDialog("Rename", "New name:", "a.txt", true, options));
        var confirm = dialog.ConfirmButton;
        Assert.True(confirm.IsEnabled);
        Assert.Null(dialog.Problem);

        dialog.Box.Text = "sub/a.txt";
        await SettleAsync(2);
        Assert.Equal(message, dialog.Problem);
        Assert.False(confirm.IsEnabled);
        Assert.Contains(message, Texts(dialog));
        Assert.Contains(dialog.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("nc-combo") && b.Classes.Contains("err"));

        dialog.Box.Text = "b.txt";
        await SettleAsync(2);
        Assert.Null(dialog.Problem);
        Assert.True(confirm.IsEnabled);
        Assert.DoesNotContain(dialog.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("nc-combo") && b.Classes.Contains("err"));
        confirm.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("b.txt", dialog.Result);
    }

    [AvaloniaFact]
    public async Task The_choice_dialog_returns_the_clicked_value_and_the_cancel_value_on_Escape()
    {
        var dialog = await ShowAsync(new ChoiceDialog<int>("Unsaved changes", "a.txt changed. Save it?", [("Save", 1), ("Don't save", 2), ("Cancel", 0)], cancelValue: 0));
        Assert.True(Named(dialog, "Save").IsDefault);
        Assert.True(Named(dialog, "Cancel").IsCancel);
        Assert.Contains("a.txt changed. Save it?", Texts(dialog));
        Named(dialog, "Don't save").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(2, dialog.Result);

        var second = await ShowAsync(new ChoiceDialog<int>("Edit", "A long question\nover two lines", [("Yes", 1), ("No", 0)], cancelValue: 0));
        Release(second, Key.Escape);
        await SettleAsync(2);
        Assert.Equal(0, second.Result);
        Assert.Contains("A long question\nover two lines", Texts(second));
    }

    [AvaloniaFact]
    public async Task A_destructive_question_lists_the_items_and_makes_its_default_button_red()
    {
        var items = new[] { "one.txt", "two.txt", "three.txt" };
        var dialog = await ShowAsync(new ChoiceDialog<bool>("Delete", "Move 8 items to the Recycle Bin?", [("Delete", true), ("Cancel", false)], cancelValue: false,
            tone: DialogTone.Bad, icon: NextCommander.App.Services.Design.Nc.Icons.Trash, items: items, moreItems: 5, dangerDefault: true));
        var texts = Texts(dialog);
        Assert.All(items, name => Assert.Contains(name, texts));
        Assert.Contains("and 5 more", texts);
        var delete = Named(dialog, "Delete");
        Assert.True(delete.IsDefault);
        Assert.Contains("danger", delete.Classes);
        Assert.DoesNotContain("danger", Named(dialog, "Cancel").Classes);
        Assert.Contains(dialog.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("nc-dlg-badge") && b.Classes.Contains("bad"));
        delete.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.True(dialog.Result);
    }

    [AvaloniaFact]
    public async Task A_message_with_one_button_shows_no_key_hints()
    {
        var dialog = await ShowAsync(new ChoiceDialog<bool>("Edit", "The name cannot contain a folder separator. Use F6 to move.", [("OK", true)], cancelValue: false));
        Assert.DoesNotContain("Enter", Texts(dialog));
        Assert.Single(Buttons(dialog));
    }

    [AvaloniaFact]
    public async Task The_comment_dialog_saves_with_Ctrl_Enter_and_closes_on_Escape()
    {
        var dialog = await ShowAsync(new CommentDialog("README.md", "old"));
        Assert.Equal("old", dialog.Box.Text);
        dialog.Box.Text = "new\nsecond line";
        Release(dialog, Key.Enter, RawInputModifiers.Control);
        await SettleAsync(2);
        Assert.Equal("new\nsecond line", dialog.Result);

        var other = await ShowAsync(new CommentDialog("a.txt", null));
        Release(other, Key.Escape);
        await SettleAsync(2);
        Assert.Null(other.Result);
    }

    [AvaloniaFact]
    public async Task The_properties_dialog_shows_the_name_in_its_header_and_the_values_in_a_card()
    {
        var entry = new VfsEntry
        {
            Name = "README.md",
            Path = VfsPath.Local(Path.Combine(_fx.L(), "README.md")),
            Size = 448,
            LastWriteTime = new DateTime(2026, 10, 30, 10, 12, 0),
            Attributes = EntryAttributes.ReadOnly | EntryAttributes.Archive,
        };
        var dialog = await ShowAsync(new PropertiesDialog(entry, null));
        var texts = Texts(dialog);
        Assert.Contains("README.md", texts);
        Assert.Contains("MD file", texts);
        Assert.Contains("read-only", texts);
        Assert.Contains("448", dialog.SizeText);
        Assert.Contains(dialog.GetLogicalDescendants().OfType<Border>(), b => b.Classes.Contains("nc-card"));
        Assert.True(Named(dialog, "Close").IsDefault);
    }

    [AvaloniaFact]
    public async Task The_dialogs_are_translated_in_both_themes()
    {
        await _fx.OpenAsync();
        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        UiLocalization.Install();
        var turkish = UiLocalization.Read("tr")!;
        var entry = new VfsEntry { Name = "README.md", Path = VfsPath.Local(Path.Combine(_fx.L(), "README.md")), Size = 448, LastWriteTime = new DateTime(2026, 10, 30, 10, 12, 0), Attributes = EntryAttributes.ReadOnly };
        var names = new[] { "one.txt", "two.txt", "three.txt", "four.txt", "five.txt" };
        foreach (var (theme, language) in new[] { ((string?)null, "en"), ("dark", "tr"), ((string?)null, "tr") })
        {
            App.ApplyColorTheme(theme);
            Localizer.Current = language == "tr" ? turkish : null;
            UiLocalization.Untranslated = language == "tr" ? t => missing.Add(t) : null;
            var dialogs = new (string Name, Window Window)[]
            {
                ("new-folder", new InputDialog("New folder", "Folder name — nested: a/b/c, multiple: a|b, range: dir<1-10>:", "Docs", false,
                    new PromptOptions(NextCommander.App.Services.Design.Nc.Icons.FolderPlus, NextCommander.App.Services.Design.Nc.Icons.Folder, @"N:\Projects", "Create"))),
                ("rename-error", new InputDialog("Rename", "New name:", "sub/README.md", true,
                    new PromptOptions(NextCommander.App.Services.Design.Nc.Icons.Pencil, Meta: @"N:\Projects", ConfirmText: "Rename",
                        Validate: n => n.Contains('/') ? "The name cannot contain a folder separator. Use F6 to move." : null))),
                ("delete", new ChoiceDialog<bool>("Delete", "Move 8 items to the Recycle Bin?", [("Delete", true), ("Cancel", false)], false,
                    tone: DialogTone.Bad, icon: NextCommander.App.Services.Design.Nc.Icons.Trash, items: names, moreItems: 3, dangerDefault: true)),
                ("overwrite", new ChoiceDialog<bool>("Pack", "robots.txt already exists. Overwrite it?", [("Overwrite", true), ("Cancel", false)], false, tone: DialogTone.Warn)),
                ("conflict", new ChoiceDialog<int>("File already exists", "A file with the same name exists in the target:\nN:\\Projects\\robots.txt\n\nNew:      23 bytes\nExisting:  54 bytes",
                    [("Overwrite", 1), ("Overwrite all", 2), ("Overwrite older", 3), ("Skip", 4), ("Skip all", 5), ("Auto-rename", 6), ("New name...", 7), ("Cancel", 0)], 0, width: 860, tone: DialogTone.Warn)),
                ("message", new ChoiceDialog<bool>("Edit", "The name cannot contain a folder separator. Use F6 to move.", [("OK", true)], false)),
                ("comment", new CommentDialog("README.md", "Project readme")),
                ("properties", new PropertiesDialog(entry, null)),
            };
            foreach (var (name, dialog) in dialogs)
            {
                _fx.Track(dialog);
                dialog.Show();
                await SettleAsync(4);
                if (shots is { Length: > 0 })
                {
                    Directory.CreateDirectory(shots);
                    dialog.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, $"dialog-{name}-{theme ?? "light"}-{language}.png"));
                }
                dialog.Close();
            }
            UiLocalization.Untranslated = null;
        }
        Localizer.Current = null;

        string[] data = ["README.md", "one.txt", "two.txt", "three.txt", "four.txt", "five.txt", "Docs", "Project readme", "robots.txt", "MD file", @"N:\Projects", "sub/README.md", "Enter", "Esc", "fm-ui-", "2026"];
        var languages = Path.Combine(AppContext.BaseDirectory, "Languages");
        var english = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(languages, "en.json")))!;
        var kept = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(languages, "tr.json")))!
            .Where(p => english.TryGetValue(p.Key, out var en) && en == p.Value).Select(p => p.Value).ToHashSet(StringComparer.Ordinal);
        var words = missing.Where(t => t.Count(char.IsLetter) > 1 && !data.Any(d => t.Contains(d, StringComparison.Ordinal))
            && !turkish.IsTranslation(t) && !kept.Contains(t)).ToList();
        Assert.True(words.Count == 0, "Not translated:\n" + string.Join("\n", words));
    }
}

