using NextCommander.Core.Ai;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Services;

/// <summary>Where a card of the assistant stands.</summary>
public enum AssistantCardStatus
{
    /// <summary>Shows something (selected files, the biggest ones ...); nothing to run.</summary>
    Info,
    /// <summary>A change waits for the user: Run / Change request / Cancel.</summary>
    Pending,
    Running,
    Done,
    Cancelled,
    Undone,
}

/// <summary>A button under a card or a message (Select these, Copy..., Go back ...).</summary>
public sealed record AssistantAction(string Text, Func<Task> Run, bool Primary = false, bool Danger = false);

/// <summary>
/// One plan shown in the assistant's panel: what it does, on which files, where; its state and how it is undone.
/// </summary>
public sealed class AssistantCard
{
    public required AssistantPlan Plan { get; set; }

    /// <summary>The folder the files are in.</summary>
    public required VfsPath Folder { get; init; }

    public List<VfsEntry> Files { get; set; } = [];

    /// <summary>The files were chosen (the selection, a follow-up of another card), not matched by the criteria.</summary>
    public bool FixedFiles { get; init; }

    /// <summary>Copy / move: the target folder; go: the folder opened.</summary>
    public VfsPath? Target { get; init; }

    /// <summary>The names already in the target (copy / move replace them; asked when they run).</summary>
    public IReadOnlyCollection<string> TargetNames { get; init; } = [];

    /// <summary>The target folder does not exist yet (copy / move make it).</summary>
    public bool TargetIsNew { get; init; }

    /// <summary>A zip's archive name or a new folder's name (editable while pending).</summary>
    public string? Name { get; set; }

    public AssistantCardStatus Status { get; set; }

    /// <summary>What was done ("Moved 3 files to D:\x"), or why it did not happen.</summary>
    public string? Result { get; set; }

    /// <summary>How the change is undone; null: it cannot be.</summary>
    public Func<Task<bool>>? Undo { get; set; }

    /// <summary>For an info card: what can be done next.</summary>
    public IReadOnlyList<AssistantAction> Actions { get; set; } = [];

    /// <summary>For an info card: a heading and a line under it.</summary>
    public string? InfoTitle { get; set; }

    public string? InfoText { get; set; }

    /// <summary>A remark on how the files were found (creation dates missing ...), shown under the conditions.</summary>
    public string? Note { get; set; }

    /// <summary>Organize: the subfolders and their files (a new one is made when it runs).</summary>
    public IReadOnlyList<AssistantGroup> Groups { get; init; } = [];

    /// <summary>A rename's new names, by the old name.</summary>
    public Func<VfsEntry, string>? NewName { get; init; }
}

/// <summary>A subfolder of an organizing card: its name, its files, and whether it is made new.</summary>
public sealed record AssistantGroup(string Folder, IReadOnlyList<VfsEntry> Files, bool IsNew);

/// <summary>A line of the conversation: the user's request, the assistant's answer (text, a card, suggestions).</summary>
public sealed class AssistantMessage
{
    public bool FromUser { get; init; }

    public string Text { get; set; } = string.Empty;

    public AssistantCard? Card { get; set; }

    /// <summary>The assistant is working on it (dots).</summary>
    public bool Thinking { get; set; }

    /// <summary>The model, tokens and price of the answer.</summary>
    public string? Usage { get; set; }

    /// <summary>Requests to try (help, the welcome).</summary>
    public IReadOnlyList<string> Suggestions { get; init; } = [];

    public IReadOnlyList<AssistantAction> Actions { get; set; } = [];
}

/// <summary>The assistant's conversation; the panel draws it again on <see cref="Changed"/>.</summary>
public sealed class AssistantSession
{
    public List<AssistantMessage> Messages { get; } = [];

    public event EventHandler? Changed;

    public AssistantMessage Add(AssistantMessage message)
    {
        Messages.Add(message);
        Notify();
        return message;
    }

    public void Remove(AssistantMessage message)
    {
        Messages.Remove(message);
        Notify();
    }

    public void Clear()
    {
        Messages.Clear();
        Notify();
    }

    public void Notify() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The newest card that waits for the user (Enter runs it, Esc cancels it).</summary>
    public AssistantCard? Pending => Messages.Select(m => m.Card).LastOrDefault(c => c is { Status: AssistantCardStatus.Pending });

    /// <summary>The newest card whose change can still be undone.</summary>
    public AssistantCard? LastUndoable => Messages.Select(m => m.Card).LastOrDefault(c => c is { Status: AssistantCardStatus.Done, Undo: not null });
}
