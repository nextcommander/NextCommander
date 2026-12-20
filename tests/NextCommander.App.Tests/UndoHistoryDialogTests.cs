using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The undo history window (nc_UndoHistory): the steps newest first, the chosen one's plan and files, ↑ / ↓ / Enter / Esc.</summary>
public sealed class UndoHistoryDialogTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static UndoStep Step(string title, params string[] files) =>
        new(title, _ => Task.FromResult(new UndoResult(0, []))) { Files = files, Plan = [$"plan of {title}"], Time = new DateTime(2026, 12, 1, 10, 30, 0) };

    private static readonly UndoHistoryRequest s_request = new(
    [
        Step("New folder “made”", "/home/me/made"),
        Step("Rename of “a.txt” to “b.txt”", "/home/me/b.txt"),
        Step("Copy of 2 items to /home/me/backup", "/home/me/backup/x.txt", "/home/me/backup/y.txt"),
    ]);

    private async Task<UndoHistoryDialog> ShowAsync()
    {
        await _fx.OpenAsync();
        var dialog = new UndoHistoryDialog(s_request);
        _fx.Track(dialog);
        dialog.Show();
        await SettleAsync(4);
        return dialog;
    }

    private static List<string> Texts(Control root) => [.. root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    private static void Press(Window w, Key key)
    {
        w.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task The_steps_are_listed_with_their_files_and_enter_undoes_to_the_chosen_one()
    {
        var dialog = await ShowAsync();
        Assert.Equal(s_request.Steps.Select(s => s.Title), dialog.RowTitles);
        var texts = Texts(dialog);
        Assert.Contains("3 operations can be undone", texts);
        Assert.Contains("2 files", texts);
        Assert.Contains("1 file", texts);
        Assert.Contains(UndoHistoryDialog.TimeText(new DateTime(2026, 12, 1, 10, 30, 0), DateTime.Now), texts);
        Assert.Equal(0, dialog.Active);
        Assert.Contains("Only this operation is undone.", dialog.DetailTexts);
        Assert.Contains("/home/me/made", dialog.DetailTexts);
        Assert.Contains("plan of New folder “made”", dialog.DetailTexts);

        Press(dialog, Key.Down);
        Press(dialog, Key.Down);
        Press(dialog, Key.Down); // stays at the last
        Assert.Equal(2, dialog.Active);
        Assert.Contains("3 operations are undone, the newest first; the first one that fails stops it.", dialog.DetailTexts);
        Assert.Contains("/home/me/backup/y.txt", dialog.DetailTexts);
        Press(dialog, Key.Up);
        Assert.Equal(1, dialog.Active);
        Press(dialog, Key.Enter);
        Assert.Same(s_request.Steps[1], dialog.Result);
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public async Task Escape_closes_without_a_choice()
    {
        var dialog = await ShowAsync();
        Press(dialog, Key.Down);
        Press(dialog, Key.Escape);
        Assert.Null(dialog.Result);
        Assert.False(dialog.IsVisible);
    }

    [AvaloniaFact]
    public void Times_of_today_show_only_the_time()
    {
        var now = new DateTime(2026, 12, 20, 15, 0, 0);
        Assert.Equal(new DateTime(2026, 12, 20, 9, 5, 0).ToString("t", System.Globalization.CultureInfo.CurrentCulture),
            UndoHistoryDialog.TimeText(new DateTime(2026, 12, 20, 9, 5, 0), now));
        Assert.Equal(new DateTime(2026, 12, 19, 9, 5, 0).ToString("g", System.Globalization.CultureInfo.CurrentCulture),
            UndoHistoryDialog.TimeText(new DateTime(2026, 12, 19, 9, 5, 0), now));
    }
}
