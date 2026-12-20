using NextCommander.App.Services;
using NextCommander.Core.Ai;
using NextCommander.Core.Localization;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The assistant's "organize this folder" (user's request, 5 December 2026: the Downloads folder first): the AI puts the
/// folder's files into subfolders (<see cref="AiTasks.OrganizeFolder"/>), the card shows them as a tree of folders and
/// files; Run makes the new folders and moves the files, one undo step puts everything back and removes the folders it
/// made (when they are empty again).
/// </summary>
public sealed partial class MainWindowViewModel
{
    private async Task OrganizeAsync(string request, AssistantPlan plan, string? usage)
    {
        if (AssistantFolder(plan.Source) is not { } folder)
        {
            Say("Which folder? For example “organize my Downloads folder”.", usage);
            return;
        }
        var listed = await ListForAssistantAsync(folder);
        var files = listed.Where(e => !e.IsDirectory && !e.Name.Equals(Core.Tools.Descriptions.FileName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            Say(T($"There are no files to put in order in {folder.ToDisplayString()}."), usage);
            return;
        }
        if (files.Count > AiTasks.OrganizeFileCount)
        {
            files = [.. files.OrderByDescending(f => f.LastWriteTime).Take(AiTasks.OrganizeFileCount)]; // the newest ones
        }
        var subfolders = listed.Where(e => e.IsDirectory).Select(e => e.Name).ToList();
        var thinking = Assistant.Add(new AssistantMessage { Thinking = true, Text = "Planning the folders..." });
        AiAnswer? answer;
        try
        {
            answer = await Ai.AskAsync(AiTasks.OrganizeFolder(request, folder.ToDisplayString(), [.. files.Select(f => new VfsEntryInfo(f.Name, f.Size, f.LastWriteTime))],
                subfolders, AiTasks.LanguageName(Localizer.CurrentLanguage)));
        }
        finally
        {
            Assistant.Remove(thinking);
        }
        if (answer is null)
        {
            Say("Nothing was sent.", usage);
            return;
        }
        OrganizePlan organize;
        try
        {
            organize = AiTasks.ReadOrganizePlan(answer.Text, files.Count, subfolders);
        }
        catch (AiException ex)
        {
            Say(ex.Message, answer.UsageText);
            return;
        }
        var groups = organize.Groups.Select(g => new AssistantGroup(g.Folder, [.. g.Files.Select(i => files[i])],
            !subfolders.Contains(g.Folder, StringComparer.OrdinalIgnoreCase))).ToList();
        if (groups.Count == 0)
        {
            Say(organize.Reply.Length > 0 ? organize.Reply : T("No folders were suggested."), CombinedUsage(usage, answer.UsageText));
            return;
        }
        var card = new AssistantCard
        {
            Plan = plan,
            Folder = folder,
            Files = [.. groups.SelectMany(g => g.Files)],
            FixedFiles = true,
            Groups = groups,
            Status = AssistantCardStatus.Pending,
        };
        ShowCard(card, organize.Reply.Length > 0 ? organize.Reply : plan.Reply, CombinedUsage(usage, answer.UsageText));
        await PreviewAsync(folder, card.Files);
    }

    /// <summary>Makes the new folders and moves the files; the moves become one undo step.</summary>
    private async Task RunOrganizeAsync(AssistantCard card)
    {
        var before = Undo.Next;
        var created = new List<VfsPath>();
        foreach (var group in card.Groups)
        {
            var target = card.Folder.Combine(group.Folder);
            var provider = _registry.Resolve(target);
            if (await provider.GetEntryAsync(target, CancellationToken.None) is null)
            {
                await provider.CreateDirectoryAsync(target, CancellationToken.None);
                created.Add(target);
            }
            await RunJobAsync(new CopyMoveJob(_registry, group.Files, target, move: true, Configured(new CopyOptions { ConflictPolicy = ConflictPolicy.Ask }))
                { Interaction = new UiJobInteraction(_dialogs) }, false, ActivePanel, group.Files);
        }
        // the moves' steps (the latest first) as one: undone together, then the folders made here go when empty
        var steps = new List<UndoStep>();
        while (Undo.Next is { } step && !ReferenceEquals(step, before))
        {
            steps.Add(Undo.Pop()!);
        }
        var moved = card.Groups.Sum(g => g.Files.Count);
        Undo.Push(new UndoStep($"Organizing {card.Folder.ToDisplayString()}", async token =>
        {
            var done = 0;
            var problems = new List<string>();
            foreach (var step in steps)
            {
                var result = await step.RunAsync(token);
                done += result.Done;
                problems.AddRange(result.Problems);
            }
            foreach (var folder in created)
            {
                try
                {
                    await _registry.Resolve(folder).DeleteAsync(folder, recursive: false, token);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // something else is in it now: it stays
                }
            }
            return new UndoResult(done, problems);
        })
        {
            Plan = [.. card.Groups.Take(8).Select(g => T($"{g.Files.Count} files back from {g.Folder}"))],
            Files = [.. steps.SelectMany(s => s.Files).Distinct()],
        });
        card.Result = T($"Moved {moved} files into {card.Groups.Count} folders");
    }
}
