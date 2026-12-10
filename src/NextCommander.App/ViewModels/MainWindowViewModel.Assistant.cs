using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using NextCommander.App.Services;
using NextCommander.Core.Ai;
using NextCommander.Core.Config;
using NextCommander.Core.Formatting;
using NextCommander.Core.Operations;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Archive;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The assistant (user's request, 29 November 2026; the main window's AI template): a request in words, typed in the
/// bottom bar's Ask mode or in the panel, becomes a plan. The AI sees only the panels' folders and the active folder's
/// names, sizes and dates (shown before they go). The program finds the files itself, marks them in the panel, shows the
/// change in a card and runs it only after the user agrees (by the settings: every change, or deleting and moving);
/// changes run through the usual jobs and can be undone from the card.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The conversation of the assistant's panel.</summary>
    public AssistantSession Assistant { get; } = new();

    /// <summary>The assistant's panel is shown.</summary>
    [ObservableProperty]
    private bool _assistantOpen;

    /// <summary>The assistant is offered: the AI features and the assistant are on (its panel, menu item and toolbar button).</summary>
    public bool AssistantAvailable => Ai.Enabled && _settings.AiAssistantEnabled;

    /// <summary>The prompt box of the assistant's panel should take the focus (nc_AskAssistant, Ctrl+K).</summary>
    public event EventHandler? AssistantFocusRequested;

    /// <summary>The kept conversations (assistant/history.json in the settings folder).</summary>
    public AssistantHistory AssistantHistory => _assistantHistory ??= new AssistantHistory(_store.Directory);

    private AssistantHistory? _assistantHistory;
    private AssistantConversation _conversation = new();
    private bool _historyHooked;

    /// <summary>Tests: the time the conditions are measured from.</summary>
    public Func<DateTime> AssistantNow { get; set; } = () => DateTime.Now;

    private static string T(string text) => Core.Localization.Localizer.T(text);

    private string SideOf(PanelViewModel panel) => ReferenceEquals(panel, Left) ? "left" : "right";

    /// <summary>nc_ToggleAssistant: the panel shown or hidden.</summary>
    private async Task ToggleAssistantAsync()
    {
        if (await AssistantOffAsync())
        {
            return;
        }
        AssistantOpen = !AssistantOpen;
    }

    /// <summary>nc_AskAssistant: the panel opened with the focus in its prompt box (a parameter: asked at once).</summary>
    private async Task AskAssistantCommandAsync(string? text)
    {
        if (await AssistantOffAsync())
        {
            return;
        }
        if (!string.IsNullOrWhiteSpace(text))
        {
            await AskAssistantAsync(text);
            return;
        }
        AssistantOpen = true;
        AssistantFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> AssistantOffAsync()
    {
        if (AssistantAvailable)
        {
            return false;
        }
        await _dialogs.ShowMessageAsync("AI", Ai.Enabled
            ? "The assistant is off: Configuration > Operation > AI."
            : "The AI features are off: Configuration > Operation > AI.");
        return true;
    }

    /// <summary>A new conversation: the panel empties, the last one stays in the history.</summary>
    public void NewAssistantConversation()
    {
        _conversation = new AssistantConversation();
        Assistant.Clear();
        WelcomeAssistant();
    }

    /// <summary>Keeps the conversation in the history whenever it changes (when the setting keeps it).</summary>
    private void HookAssistantHistory()
    {
        if (_historyHooked)
        {
            return;
        }
        _historyHooked = true;
        Assistant.Changed += (_, _) => KeepConversation();
    }

    private void KeepConversation()
    {
        if (!_settings.AiAssistantKeepsHistory)
        {
            return;
        }
        var messages = Assistant.Messages.SkipWhile(m => !m.FromUser).Where(m => !m.Thinking).ToList();
        if (messages.Count == 0)
        {
            return;
        }
        _conversation.Title = messages[0].Text;
        _conversation.Lines = [.. messages.Select(m => new AssistantHistoryLine(m.FromUser, HistoryText(m))).Where(l => l.Text.Length > 0)];
        AssistantHistory.Keep(_conversation);
    }

    /// <summary>A message as kept: its text, and a card's heading with what became of it.</summary>
    internal static string HistoryText(AssistantMessage message)
    {
        var parts = new List<string>();
        if (message.Text.Length > 0)
        {
            parts.Add(message.Text);
        }
        if (message.Card is { } card)
        {
            var files = card.Files.Count == 1 ? $"“{card.Files[0].Name}”" : T($"{card.Files.Count} items");
            parts.Add(card.Status switch
            {
                AssistantCardStatus.Info => string.Join(" · ", new[] { card.InfoTitle, card.InfoText }.Where(t => !string.IsNullOrEmpty(t))),
                AssistantCardStatus.Done => "✓ " + card.Result,
                AssistantCardStatus.Undone => "↶ " + T("Undone — everything is back as it was."),
                AssistantCardStatus.Cancelled => card.Result ?? T("Cancelled — nothing was changed."),
                _ => T($"Waiting: {card.Plan.Intent} {files}"),
            });
        }
        return string.Join("\n", parts);
    }

    /// <summary>Sends a request, shows what was understood and does it (changes after the user agrees).</summary>
    public async Task AskAssistantAsync(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || await AssistantOffAsync())
        {
            return;
        }
        AssistantOpen = true;
        HookAssistantHistory();
        Assistant.Add(new AssistantMessage { FromUser = true, Text = text });
        var thinking = Assistant.Add(new AssistantMessage { Thinking = true, Text = "Understanding..." });
        var panel = ActivePanel;
        var entries = panel.Items.Where(i => i.Entry is not null).Select(i => i.Entry!).ToList();
        var context = new AssistantContext(panel.CurrentPath?.ToDisplayString() ?? string.Empty, OtherPanel.CurrentPath?.ToDisplayString() ?? string.Empty,
            SideOf(panel), panel.Items.Count(i => i.IsMarked), entries, AssistantNow(), RecentTurns());
        AiAnswer? answer;
        try
        {
            answer = await Ai.AskAsync(AiTasks.Assistant(text, context, AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage)));
        }
        finally
        {
            Assistant.Remove(thinking);
        }
        if (answer is null)
        {
            Assistant.Add(new AssistantMessage { Text = "Nothing was sent." });
            return;
        }
        AssistantPlan plan;
        try
        {
            plan = AiTasks.ReadAssistantPlan(answer.Text);
        }
        catch (AiException ex)
        {
            Assistant.Add(new AssistantMessage { Text = ex.Message, Usage = answer.UsageText });
            return;
        }
        await RespondAsync(plan, answer.UsageText, text);
    }

    /// <summary>A folder named in a plan: the active panel's, the other's, a known place or a path.</summary>
    internal VfsPath? AssistantFolder(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ActivePanel.CurrentPath;
        }
        var known = text.Trim().ToLowerInvariant() switch
        {
            "other" => OtherPanel.CurrentPath?.ToDisplayString(),
            "downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            "home" => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            _ => null,
        };
        var path = known ?? text.Trim();
        return VfsPath.TryParse(path, out var parsed) ? parsed : Path.IsPathRooted(path) ? VfsPath.Local(path) : null;
    }

    private async Task<IReadOnlyList<VfsEntry>> ListForAssistantAsync(VfsPath folder)
    {
        try
        {
            var all = await _registry.Resolve(folder).ListListableAsync(folder, CancellationToken.None);
            return [.. all.Where(e => _settings.ShowHidden || !e.IsHidden)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Marks the files in a panel showing <paramref name="folder"/> (the active one goes there when neither does).</summary>
    private async Task PreviewAsync(VfsPath folder, IReadOnlyCollection<VfsEntry> files, bool always = false)
    {
        if (!always && !_settings.AiAssistantPreview)
        {
            return;
        }
        var panel = OtherPanel.CurrentPath == folder && ActivePanel.CurrentPath != folder ? OtherPanel : ActivePanel;
        if (panel.CurrentPath != folder)
        {
            await panel.NavigateAsync(folder);
        }
        panel.MarkNames([.. files.Select(f => f.Name)]);
    }

    private void Say(string text, string? usage = null, IReadOnlyList<AssistantAction>? actions = null) =>
        Assistant.Add(new AssistantMessage { Text = text, Usage = usage, Actions = actions ?? [] });

    private AssistantCard ShowCard(AssistantCard card, string? reply, string? usage)
    {
        Assistant.Add(new AssistantMessage { Text = reply ?? string.Empty, Card = card, Usage = usage });
        return card;
    }

    private async Task RespondAsync(AssistantPlan plan, string? usage, string request = "")
    {
        var reply = plan.Reply.Length > 0 ? plan.Reply : null;
        switch (plan.Intent)
        {
            case AssistantIntent.Help:
                Assistant.Add(new AssistantMessage { Text = reply ?? T("Tell me what to do with your files, in your own words:"), Usage = usage, Suggestions = HelpSuggestions });
                return;
            case AssistantIntent.HowTo:
                await AnswerHowToAsync(request, plan, usage);
                return;
            case AssistantIntent.Organize:
                await OrganizeAsync(request, plan, usage);
                return;
            case AssistantIntent.Answer:
                Say(reply ?? "...", usage);
                return;
            case AssistantIntent.Undo:
                if (Assistant.LastUndoable is { } last)
                {
                    await UndoCardAsync(last);
                }
                else
                {
                    Say("There is nothing to undo yet.", usage);
                }
                return;
            case AssistantIntent.Go:
                await GoAsync(plan, reply, usage);
                return;
            case AssistantIntent.Sort:
                var column = plan.SortBy switch { "size" => SortColumn.Size, "date" => SortColumn.Date, "extension" => SortColumn.Extension, _ => SortColumn.Name };
                if (ActivePanel.SortColumn != column)
                {
                    ActivePanel.SetSort(column);
                }
                Say(reply ?? T("Sorted."), usage);
                return;
            case AssistantIntent.View:
                ActivePanel.ViewMode = plan.View switch { "brief" => PanelViewMode.Brief, "thumbnails" => PanelViewMode.Thumbnails, _ => PanelViewMode.Full };
                Say(reply ?? T("The view is changed."), usage);
                return;
            case AssistantIntent.Space:
                SaySpace(AssistantFolder(plan.Source), usage);
                return;
            case AssistantIntent.Select:
            case AssistantIntent.Biggest:
            case AssistantIntent.OldVersions:
                await ShowFilesAsync(plan, reply, usage);
                return;
            case AssistantIntent.Compare:
                await CompareAsync(reply, usage);
                return;
            case AssistantIntent.NewFolder:
            case AssistantIntent.Delete:
            case AssistantIntent.Move:
            case AssistantIntent.Copy:
            case AssistantIntent.Zip:
            case AssistantIntent.Rename:
                await PlanChangeAsync(plan, null, reply, usage);
                return;
            default:
                Assistant.Add(new AssistantMessage { Text = reply ?? T("I am not sure what to do with that."), Usage = usage, Suggestions = ["help"] });
                return;
        }
    }

    private static readonly string[] HelpSuggestions =
    [
        "Select installers older than 1 year",
        "What are the biggest files here?",
        "Find old versions of the same program",
        "Move the selected files to the other panel",
        "Zip the selected files",
        "Rename: replace spaces with dashes",
        "Compare with the other panel",
        "Go to the Downloads folder",
    ];

    private async Task GoAsync(AssistantPlan plan, string? reply, string? usage)
    {
        if (AssistantFolder(plan.Destination ?? plan.Source) is not { } folder)
        {
            Say("Which folder? For example “go to D:\\Programs”.", usage);
            return;
        }
        var panel = ActivePanel;
        var before = panel.CurrentPath;
        if (!await panel.NavigateAsync(folder))
        {
            Say(T($"That folder could not be opened: {folder.ToDisplayString()}"), usage);
            return;
        }
        var message = Assistant.Add(new AssistantMessage { Text = (reply is null ? string.Empty : reply + "\n") + T($"Opened: {folder.ToDisplayString()}"), Usage = usage });
        if (before is not null)
        {
            message.Actions = [new AssistantAction("Go back", async () =>
            {
                await panel.NavigateAsync(before);
                message.Actions = [];
                Assistant.Notify();
            })];
            Assistant.Notify();
        }
    }

    private void SaySpace(VfsPath? folder, string? usage)
    {
        if (folder is { IsLocal: true } && Path.GetPathRoot(folder.Path) is { Length: > 0 } root)
        {
            try
            {
                var drive = new DriveInfo(root);
                Say(T($"{drive.Name} has {SizeFormatter.Human(drive.AvailableFreeSpace)} free of {SizeFormatter.Human(drive.TotalSize)}."), usage);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // below
            }
        }
        Say("The free space of this place is not known.", usage);
    }

    /// <summary>Select / biggest / older versions: the files shown in a card and marked in the panel.</summary>
    private async Task ShowFilesAsync(AssistantPlan plan, string? reply, string? usage)
    {
        if (AssistantFolder(plan.Source) is not { } folder)
        {
            Say("That folder could not be found.", usage);
            return;
        }
        var all = await ListForAssistantAsync(folder);
        var now = AssistantNow();
        List<VfsEntry> files;
        string title;
        if (plan.Intent == AssistantIntent.Biggest)
        {
            // the ten largest of the request's kinds, or as many as it said ("the 3 biggest files")
            var count = plan.Criteria.Groups.FirstOrDefault(g => g.Pick == FilePick.Largest)?.PickCount ?? 10;
            files = [.. all.Where(e => !e.IsDirectory && (plan.Criteria.IsEmpty || plan.Criteria.Matches(e, now))).OrderByDescending(e => e.Size).Take(count)];
            title = T("The biggest files");
        }
        else if (plan.Intent == AssistantIntent.OldVersions)
        {
            var groups = AssistantFiles.OldVersionGroups(all);
            files = [.. groups.SelectMany(g => g.Skip(1))];
            title = groups.Count == 0 ? T("No program with more than one version") : T($"{groups.Count} programs with older versions");
        }
        else
        {
            if (plan.Criteria.IsEmpty && !plan.UseSelection)
            {
                Say("What should I select? For example “zip files larger than 100 MB” or “files from 2025”.", usage);
                return;
            }
            files = plan.UseSelection ? [.. ActivePanel.GetSelectedEntries()] : [.. plan.Criteria.Apply(all, now)];
            title = files.Count == 0 ? T("Nothing matches") : T($"Selected {files.Count} items");
        }
        var card = new AssistantCard { Plan = plan, Folder = folder, Files = files, Status = AssistantCardStatus.Info, InfoTitle = title, Note = CreationNote(plan, all) };
        card.InfoText = files.Count > 0 ? SizeFormatter.Human(files.Sum(f => f.Size)) + " · " + folder.ToDisplayString() : folder.ToDisplayString();
        card.Actions = FollowUps(card);
        ShowCard(card, reply, usage);
        if (files.Count > 0 && plan.Intent == AssistantIntent.Select)
        {
            await PreviewAsync(folder, files, always: true); // selecting is what was asked
        }
    }

    /// <summary>What can be done with the files of an info card.</summary>
    private List<AssistantAction> FollowUps(AssistantCard card)
    {
        if (card.Files.Count == 0)
        {
            return [];
        }
        Task Follow(AssistantIntent intent) =>
            PlanChangeAsync(card.Plan with { Intent = intent, Destination = intent is AssistantIntent.Copy or AssistantIntent.Move ? "other" : null, Name = null }, card, null, null);
        var actions = new List<AssistantAction>();
        if (card.Plan.Intent != AssistantIntent.Select)
        {
            actions.Add(new AssistantAction("Select these", () => PreviewAsync(card.Folder, card.Files, always: true), Primary: true));
        }
        actions.Add(new AssistantAction("Copy...", () => Follow(AssistantIntent.Copy)));
        actions.Add(new AssistantAction("Move...", () => Follow(AssistantIntent.Move)));
        actions.Add(new AssistantAction("Zip...", () => Follow(AssistantIntent.Zip)));
        actions.Add(new AssistantAction("Delete...", () => Follow(AssistantIntent.Delete), Danger: true));
        return actions;
    }

    private async Task CompareAsync(string? reply, string? usage)
    {
        if (Left.CurrentPath is not { } left || Right.CurrentPath is not { } right)
        {
            return;
        }
        var l = await ListForAssistantAsync(left);
        var r = await ListForAssistantAsync(right);
        var rightNames = r.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var leftNames = l.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var onlyLeft = l.Where(e => !rightNames.Contains(e.Name)).ToList();
        var onlyRight = r.Count(e => !leftNames.Contains(e.Name));
        var card = new AssistantCard
        {
            Plan = new AssistantPlan { Intent = AssistantIntent.Compare },
            Folder = left,
            Files = onlyLeft,
            Status = AssistantCardStatus.Info,
            InfoTitle = left.ToDisplayString() + "  ⇄  " + right.ToDisplayString(),
            InfoText = T($"Only on the left: {onlyLeft.Count} · only on the right: {onlyRight} · in both: {l.Count - onlyLeft.Count}"),
        };
        var actions = new List<AssistantAction>();
        if (onlyLeft.Count > 0)
        {
            actions.Add(new AssistantAction("Copy what is only on the left to the right...", () =>
                PlanChangeAsync(new AssistantPlan { Intent = AssistantIntent.Copy, Destination = right.ToDisplayString() }, card, null, null)));
        }
        actions.Add(new AssistantAction("Synchronize directories", () => ExecuteAsync("nc_SyncDirs")));
        card.Actions = actions;
        ShowCard(card, reply, usage);
    }

    /// <summary>
    /// A change: the files (the selection, the criteria or another card's), the target, what it will replace; shown in a
    /// card and marked in the panel; run at once only when the settings do not ask for it.
    /// </summary>
    internal async Task PlanChangeAsync(AssistantPlan plan, AssistantCard? from, string? reply, string? usage)
    {
        var folder = from?.Folder ?? AssistantFolder(plan.Source);
        if (folder is null)
        {
            Say("That folder could not be found.", usage);
            return;
        }
        List<VfsEntry> files = [];
        IReadOnlyList<VfsEntry> listed = [];
        if (plan.Intent != AssistantIntent.NewFolder)
        {
            if (from is not null)
            {
                files = [.. from.Files];
            }
            else if (plan.UseSelection || plan.Criteria.IsEmpty)
            {
                if (ActivePanel.Items.Any(i => i.IsMarked) || !plan.Criteria.IsEmpty || ActivePanel.CursorItem?.Entry is not null)
                {
                    files = [.. ActivePanel.GetSelectedEntries()];
                    folder = ActivePanel.CurrentPath ?? folder;
                }
                if (files.Count == 0)
                {
                    Say("Which files? Describe them — for example “zip files larger than 1 GB” — or select them first.", usage);
                    return;
                }
            }
            else
            {
                var now = AssistantNow();
                listed = await ListForAssistantAsync(folder);
                files = [.. plan.Criteria.Apply(listed, now)];
                if (files.Count == 0)
                {
                    Say("No file matches that here.", usage);
                    return;
                }
            }
        }
        VfsPath? target = null;
        IReadOnlyCollection<string> targetNames = [];
        var targetIsNew = false;
        if (plan.Intent is AssistantIntent.Copy && IsSameFolder(plan.Destination))
        {
            target = folder; // a copy beside each file: "name (2).ext" (CopyMoveJob's AutoRenameSource)
        }
        else if (plan.Intent is AssistantIntent.Copy or AssistantIntent.Move)
        {
            target = AssistantFolder(string.IsNullOrWhiteSpace(plan.Destination) ? "other" : plan.Destination);
            if (target is null)
            {
                Say("Where to? For example “to D:\\Archive” or “to the other panel”.", usage);
                return;
            }
            if (target == folder)
            {
                Say("The files are already in that folder.", usage);
                return;
            }
            var existing = await _registry.Resolve(target).GetEntryAsync(target, CancellationToken.None);
            targetIsNew = existing is null;
            targetNames = targetIsNew ? [] : (await ListForAssistantAsync(target)).Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        var name = plan.Intent switch
        {
            AssistantIntent.NewFolder => plan.Name ?? T("New folder"),
            AssistantIntent.Zip => plan.Name is { } n ? (n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? n : n + ".zip")
                : files.Count == 1 ? Path.GetFileNameWithoutExtension(files[0].Name) + ".zip"
                : "Archive " + AssistantNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip",
            _ => null,
        };
        var card = new AssistantCard
        {
            Plan = plan,
            Folder = folder,
            Files = files,
            FixedFiles = from is not null || plan.UseSelection || plan.Criteria.IsEmpty,
            Target = target,
            TargetNames = targetNames,
            TargetIsNew = targetIsNew,
            Name = name,
            Status = AssistantCardStatus.Pending,
            NewName = plan.Intent == AssistantIntent.Rename ? e => AssistantFiles.NewName(e, plan) : null,
            Note = CreationNote(plan, listed),
        };
        if (plan.Intent == AssistantIntent.Rename && plan.Rename == AssistantRename.None)
        {
            Say("How should the names change? For example “replace spaces with dashes” or “add the date in front”.", usage);
            return;
        }
        ShowCard(card, reply, usage);
        if (files.Count > 0)
        {
            await PreviewAsync(folder, files);
        }
        var overwrites = files.Any(f => targetNames.Contains(f.Name));
        if (!_settings.AiAssistantAsksEveryChange && !plan.IsRisky && !overwrites && (files.Count > 0 || plan.Intent == AssistantIntent.NewFolder))
        {
            await RunCardAsync(card);
        }
    }

    /// <summary>A card's note when its conditions look at creation times some files do not have (their last change is used).</summary>
    private static string? CreationNote(AssistantPlan plan, IEnumerable<VfsEntry> listed) =>
        !plan.UseSelection && plan.Criteria.UsesCreationTime && listed.Any(e => !e.IsDirectory && e.CreationTime is null)
            ? "Some files here have no creation date: their last change is used."
            : null;

    /// <summary>The plan's "same" destination: copies made in the files' own folder.</summary>
    private static bool IsSameFolder(string? destination) => string.Equals(destination?.Trim(), "same", StringComparison.OrdinalIgnoreCase);

    /// <summary>The conversation's last turns for the next request ("copy that file" after an answer naming it).</summary>
    private List<string> RecentTurns()
    {
        var lines = new List<string>();
        foreach (var m in Assistant.Messages.Where(m => !m.Thinking && m.Suggestions.Count == 0).TakeLast(9).SkipLast(1))
        {
            var text = m.Text.ReplaceLineEndings(" ").Trim();
            if (m.Card is { } card && card.Files.Count > 0)
            {
                text += $" [files in {card.Folder.ToDisplayString()}: {string.Join(", ", card.Files.Take(10).Select(f => f.Name))}{(card.Files.Count > 10 ? ", ..." : string.Empty)}]";
            }
            if (text.Length > 0)
            {
                lines.Add((m.FromUser ? "User: " : "Assistant: ") + (text.Length > 600 ? text[..600] + "…" : text));
            }
        }
        return lines;
    }

    /// <summary>The criteria of a pending card with one condition less (a chip's ×): matched and marked again.</summary>
    public async Task WidenCardAsync(AssistantCard card, string key)
    {
        if (card.FixedFiles || card.Status is not (AssistantCardStatus.Pending or AssistantCardStatus.Info))
        {
            return;
        }
        card.Plan = card.Plan with { Criteria = card.Plan.Criteria.Without(key) };
        var now = AssistantNow();
        card.Files = card.Plan.Criteria.IsEmpty ? [] : [.. card.Plan.Criteria.Apply(await ListForAssistantAsync(card.Folder), now)];
        if (card.Status == AssistantCardStatus.Info)
        {
            card.InfoTitle = card.Files.Count == 0 ? T("Nothing matches") : T($"Selected {card.Files.Count} items");
            card.InfoText = SizeFormatter.Human(card.Files.Sum(f => f.Size)) + " · " + card.Folder.ToDisplayString();
            card.Actions = FollowUps(card);
        }
        Assistant.Notify();
        await PreviewAsync(card.Folder, card.Files, always: card.Status == AssistantCardStatus.Info);
    }

    /// <summary>Cancels a pending card; the panel's marks go.</summary>
    public void CancelCard(AssistantCard card)
    {
        if (card.Status != AssistantCardStatus.Pending)
        {
            return;
        }
        card.Status = AssistantCardStatus.Cancelled;
        ActivePanel.MarkNames([]);
        Assistant.Notify();
    }

    /// <summary>Runs a pending card's change through the usual job (the undo is kept on the card).</summary>
    public async Task RunCardAsync(AssistantCard card)
    {
        if (card.Status != AssistantCardStatus.Pending || (card.Files.Count == 0 && card.Plan.Intent != AssistantIntent.NewFolder))
        {
            return;
        }
        card.Status = AssistantCardStatus.Running;
        Assistant.Notify();
        var before = Undo.Next;
        var what = card.Files.Count == 1 ? $"“{card.Files[0].Name}”" : T($"{card.Files.Count} items");
        try
        {
            switch (card.Plan.Intent)
            {
                case AssistantIntent.NewFolder:
                    var folder = card.Folder.Combine(card.Name!.Trim());
                    var provider = _registry.Resolve(folder);
                    await provider.CreateDirectoryAsync(folder, CancellationToken.None);
                    card.Result = T($"Created: {folder.ToDisplayString()}");
                    card.Undo = async () =>
                    {
                        await provider.DeleteAsync(folder, recursive: false, CancellationToken.None);
                        return true;
                    };
                    break;
                case AssistantIntent.Delete:
                    await RunJobAsync(new DeleteJob(_registry, card.Files, _platform.IsAvailable ? _platform : null) { Interaction = new UiJobInteraction(_dialogs) }, false, ActivePanel, card.Files);
                    card.Result = T($"{what} moved to the Recycle Bin");
                    break;
                case AssistantIntent.Copy:
                case AssistantIntent.Move:
                    var move = card.Plan.Intent == AssistantIntent.Move;
                    if (card.TargetIsNew)
                    {
                        await _registry.Resolve(card.Target!).CreateDirectoryAsync(card.Target!, CancellationToken.None);
                    }
                    await RunJobAsync(new CopyMoveJob(_registry, card.Files, card.Target!, move, Configured(new CopyOptions { ConflictPolicy = card.Target == card.Folder && !move ? ConflictPolicy.AutoRenameSource : ConflictPolicy.Ask }))
                        { Interaction = new UiJobInteraction(_dialogs) }, false, ActivePanel, card.Files);
                    card.Result = move ? T($"Moved {what} to {card.Target!.ToDisplayString()}") : T($"Copied {what} to {card.Target!.ToDisplayString()}");
                    break;
                case AssistantIntent.Zip:
                    var archive = card.Folder.Combine(card.Name!.Trim());
                    await RunJobAsync(new PackJob(_registry, card.Files, archive, new PackOptions { Format = PackFormat.Zip }) { Interaction = new UiJobInteraction(_dialogs) },
                        false, ActivePanel, card.Files);
                    card.Result = T($"Created: {archive.ToDisplayString()}");
                    card.Undo = async () =>
                    {
                        await _registry.Resolve(archive).DeleteAsync(archive, recursive: false, CancellationToken.None);
                        return true;
                    };
                    break;
                case AssistantIntent.Organize:
                    await RunOrganizeAsync(card);
                    break;
                case AssistantIntent.Rename:
                    var items = card.Files.Select(f => new RenamePlanItem(f, card.NewName!(f), RenameIssue.None)).Where(i => i.Changes).ToList();
                    await RunJobAsync(new MultiRenameJob(_registry, items), false, ActivePanel, card.Files);
                    card.Result = T($"Renamed {items.Count} items");
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            card.Status = AssistantCardStatus.Cancelled;
            card.Result = ex.Message;
            Assistant.Notify();
            return;
        }
        // a job's undo is the step it put on the undo list
        if (card.Undo is null && Undo.Next is { } step && !ReferenceEquals(step, before))
        {
            card.Undo = async () =>
            {
                if (!ReferenceEquals(Undo.Next, step))
                {
                    await _dialogs.ShowMessageAsync("Undo", "Other changes came after this one; undo them first (Ctrl+Z).");
                    return false;
                }
                Undo.Pop();
                var result = await step.RunAsync(CancellationToken.None);
                if (result.Problems.Count > 0)
                {
                    await _dialogs.ShowMessageAsync("Undo", string.Join("\n", result.Problems.Take(20)));
                }
                return true;
            };
        }
        card.Status = AssistantCardStatus.Done;
        await _registry.FlushAsync();
        await Task.WhenAll(Left.RefreshAsync(), Right.RefreshAsync());
        Assistant.Notify();
    }

    /// <summary>Undoes a card's change (the panels are read again).</summary>
    public async Task UndoCardAsync(AssistantCard card)
    {
        if (card.Status != AssistantCardStatus.Done || card.Undo is not { } undo)
        {
            return;
        }
        try
        {
            if (!await undo())
            {
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            await _dialogs.ShowMessageAsync("Undo", ex.Message);
            return;
        }
        card.Status = AssistantCardStatus.Undone;
        card.Undo = null;
        await _registry.FlushAsync();
        await Task.WhenAll(Left.RefreshAsync(), Right.RefreshAsync());
        Assistant.Notify();
    }

    /// <summary>The first message: what the assistant is looking at and requests to try.</summary>
    public void WelcomeAssistant()
    {
        if (Assistant.Messages.Count > 0)
        {
            return;
        }
        Assistant.Add(new AssistantMessage
        {
            Text = T("Tell me what to do with your files. I show exactly what will change before anything happens.")
                + "\n" + (ReferenceEquals(ActivePanel, Left)
                    ? T($"Looking at {ActivePanel.CurrentPath?.ToDisplayString()} in the left panel.")
                    : T($"Looking at {ActivePanel.CurrentPath?.ToDisplayString()} in the right panel.")),
            Suggestions = [.. HelpSuggestions.Take(5)],
        });
    }
}
