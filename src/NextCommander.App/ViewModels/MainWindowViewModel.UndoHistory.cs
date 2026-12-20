using System.Globalization;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_UndoHistory (user's request, 20 December 2026): the operations Ctrl+Z can undo in a window, the newest first;
/// "Undo to here" undoes the chosen one and every newer one, the newest first, as Ctrl+Z would one by one, and stops at
/// the first one with a problem. The window is the confirmation (it shows the chosen operation's plan and files).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private async Task UndoHistoryAsync()
    {
        if (Undo.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Undo", "There is nothing to undo.");
            return;
        }
        if (await _dialogs.ShowUndoHistoryAsync(new UndoHistoryRequest(Undo.Steps)) is not { } target)
        {
            return;
        }
        var batch = await Undo.UndoThroughAsync(target);
        foreach (var step in batch.Undone)
        {
            OperationLog.Single(_settings, OperationLog.Kind.CopyMove, "Undo", step.Title, failed: false);
        }
        if (batch.Failed is { } failed)
        {
            OperationLog.Single(_settings, OperationLog.Kind.CopyMove, "Undo", failed.Title, failed: true);
        }
        await _registry.FlushAsync();
        await Task.WhenAll(Left.RefreshAsync(), Right.RefreshAsync());
        if (batch.Failed is not null)
        {
            await _dialogs.ShowMessageAsync("Undo", UndoStoppedMessage(batch));
        }
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    /// <summary>Where "Undo to here" stopped, how many were undone before, the problems (at most 20).</summary>
    internal static string UndoStoppedMessage(UndoBatchResult batch)
    {
        string T(string text) => Core.Localization.Localizer.T(text);
        var text = new System.Text.StringBuilder(string.Format(CultureInfo.CurrentCulture, T("Undo stopped at: {0}"), T(batch.Failed?.Title ?? string.Empty)));
        text.Append('\n').Append(batch.Undone.Count switch
        {
            0 => T("Nothing was undone before it."),
            1 => T("1 newer operation was undone before it."),
            var n => string.Format(CultureInfo.CurrentCulture, T("{0} newer operations were undone before it."), n),
        });
        text.Append("\n\n").AppendJoin('\n', batch.Problems.Take(20));
        if (batch.Problems.Count > 20)
        {
            text.Append($"\n... ({batch.Problems.Count - 20} more)");
        }
        return text.ToString();
    }
#pragma warning restore CA1863
}
