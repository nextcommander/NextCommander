using System.Text;
using NextCommander.Core.Ai;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// Copies in build output and caches marked with the AI's help (user's request, 29 November 2026): the folders holding
/// duplicates (with how many copies and how much) go to the AI, shown first; the copies inside the folders it names are
/// marked, one copy of every group always left unmarked. Deleting stays the user's (Move to trash, asked first).
/// </summary>
public sealed partial class DuplicatesView
{
    /// <summary>The folders the last request named, with the reasons (tests).</summary>
    public IReadOnlyList<CleanupFinding> CleanupFindings { get; private set; } = [];

    /// <summary>The folders holding duplicates, the most copied bytes first.</summary>
    private List<CleanupFolder> DuplicateFolders() =>
        [.. _groups.SelectMany(g => g).Where(e => e.Path.Parent is not null)
            .GroupBy(e => e.Path.Parent!.ToDisplayString(), StringComparer.Ordinal)
            .Select(g => new CleanupFolder(g.Key, g.Sum(e => e.Size), g.Count(), g.Max(e => e.LastWriteTime)))
            .OrderByDescending(f => f.Size).Take(AiTasks.CleanupFolderCount)];

    /// <summary>Asks the AI which folders are build output or caches and marks the copies in them.</summary>
    public async Task MarkCleanupAsync()
    {
        if (_request.Context.Ai is not { } ai || _groups.Count == 0)
        {
            return;
        }
        var folders = DuplicateFolders();
        if (await ai.AskAsync(AiTasks.FindCleanupFolders(folders, AiTasks.LanguageName(Localizer.CurrentLanguage))) is not { } answer)
        {
            return;
        }
        try
        {
            CleanupFindings = AiTasks.ReadCleanupFindings(answer.Text, folders);
        }
        catch (AiException ex)
        {
            _status.Text = ex.Message;
            return;
        }
        var marked = MarksIn(CleanupFindings.Select(f => f.Path).ToList());
        SetMarks(marked);
        var text = new StringBuilder();
        text.AppendLine(CleanupFindings.Count == 0
            ? Localizer.T("No folder looks like build output or a cache.")
            : Localizer.T($"{marked.Count} copies marked in {CleanupFindings.Count} folders; one copy of every group stays. Check the marks before deleting."));
        foreach (var finding in CleanupFindings)
        {
            text.AppendLine().Append("• ").Append(finding.Path).Append(" (").Append(finding.Kind).Append("): ").Append(finding.Reason);
        }
        await _request.Context.Dialogs.ShowAiAnswerAsync("Build output and caches", answer with { Text = text.ToString() });
    }

    /// <summary>The copies under <paramref name="folders"/>; in a group with every copy there, the one with the shortest path is kept.</summary>
    private List<VfsEntry> MarksIn(IReadOnlyList<string> folders)
    {
        bool InFound(VfsEntry entry)
        {
            var parent = entry.Path.Parent?.ToDisplayString() ?? string.Empty;
            return folders.Any(f => parent == f || (parent.Length > f.Length && parent.StartsWith(f, StringComparison.Ordinal) && parent[f.Length] is '/' or '\\'));
        }
        var result = new List<VfsEntry>();
        foreach (var group in _groups)
        {
            var inside = group.Where(InFound).ToList();
            if (inside.Count == group.Count)
            {
                inside.Remove(inside.MinBy(e => e.Path.ToDisplayString().Length)!);
            }
            result.AddRange(inside);
        }
        return result;
    }
}
