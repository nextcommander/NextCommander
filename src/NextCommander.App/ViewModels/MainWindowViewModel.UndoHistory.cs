using System.Globalization;
using NextCommander.Core.Commands;
using L = NextCommander.Core.Localization.Localizer;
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
        var count = Undo.Steps.TakeWhile(step => !ReferenceEquals(step, target)).Count() + 1;
        using var stop = new CancellationTokenSource();
        _undoStop = stop;
        UndoBatchResult batch;
        try
        {
            batch = await Undo.UndoThroughAsync(target, count > 1 ? (done, step) =>
                Notice = new NoticeMessage(Format("Undoing {0} of {1}: {2}", done + 1, count, L.T(step.Title)), L.T("Stop"), "nc_StopUndo") : null, stop.Token);
        }
        finally
        {
            _undoStop = null;
            if (Notice?.Command == "nc_StopUndo")
            {
                Notice = null;
            }
        }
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
        else if (batch.Stopped)
        {
            Notice = new NoticeMessage(Format("Undo stopped: {0} of {1} operations were undone; the others can still be undone.", batch.Undone.Count, count));
        }
    }

    /// <summary>The running "Undo to here" (nc_StopUndo stops it after the operation underway).</summary>
    private CancellationTokenSource? _undoStop;

    private void RegisterUndoHistory(CommandRegistry c)
    {
        c.Register("nc_StopUndo", "Stop undoing several operations after the one underway", _ =>
        {
            _undoStop?.Cancel();
            return Task.CompletedTask;
        });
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
