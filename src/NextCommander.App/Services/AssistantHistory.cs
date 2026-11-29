using System.Text.Json;
using System.Text.Json.Serialization;

namespace NextCommander.App.Services;

/// <summary>A line of a kept conversation: who said it and the text (a card as its title and what became of it).</summary>
public sealed record AssistantHistoryLine(bool FromUser, string Text);

/// <summary>A kept conversation of the assistant.</summary>
public sealed record AssistantConversation
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public DateTime Started { get; init; } = DateTime.Now;

    public DateTime Updated { get; set; } = DateTime.Now;

    /// <summary>The first request.</summary>
    public string Title { get; set; } = string.Empty;

    public List<AssistantHistoryLine> Lines { get; set; } = [];
}

/// <summary>
/// The assistant's conversations kept on this computer (user's request, 29 November 2026): assistant/history.json in the
/// settings folder, the newest first, at most <see cref="MaxConversations"/>. Nothing of it is sent anywhere.
/// </summary>
public sealed class AssistantHistory(string? folder)
{
    public const int MaxConversations = 50;

    public const int MaxLines = 400;

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private List<AssistantConversation>? _conversations;

    private string? File => folder is null ? null : Path.Combine(folder, "assistant", "history.json");

    /// <summary>The kept conversations, the newest first.</summary>
    public IReadOnlyList<AssistantConversation> Conversations => Load();

    private List<AssistantConversation> Load()
    {
        if (_conversations is not null)
        {
            return _conversations;
        }
        _conversations = [];
        if (File is { } file && System.IO.File.Exists(file))
        {
            try
            {
                _conversations = JsonSerializer.Deserialize<List<AssistantConversation>>(System.IO.File.ReadAllText(file), s_json) ?? [];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // an unreadable file: started anew
            }
        }
        return _conversations;
    }

    /// <summary>Keeps a conversation (new or changed), the newest first; the oldest beyond the limit go.</summary>
    public void Keep(AssistantConversation conversation)
    {
        var list = Load();
        list.RemoveAll(c => c.Id == conversation.Id);
        if (conversation.Lines.Count == 0)
        {
            Save();
            return;
        }
        conversation.Updated = DateTime.Now;
        if (conversation.Lines.Count > MaxLines)
        {
            conversation.Lines = conversation.Lines[^MaxLines..];
        }
        list.Insert(0, conversation);
        if (list.Count > MaxConversations)
        {
            list.RemoveRange(MaxConversations, list.Count - MaxConversations);
        }
        Save();
    }

    public void Delete(string id)
    {
        Load().RemoveAll(c => c.Id == id);
        Save();
    }

    public void Clear()
    {
        Load().Clear();
        Save();
    }

    private void Save()
    {
        if (File is not { } file)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            System.IO.File.WriteAllText(file, JsonSerializer.Serialize(Load(), s_json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // kept in memory for this session
        }
    }
}
