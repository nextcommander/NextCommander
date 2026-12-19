using System.Text.Json.Serialization;

namespace NextCommander.Core.Config;

/// <summary>What an entry of the clipboard history holds.</summary>
public enum ClipboardEntryKind
{
    /// <summary>Files copied or cut (Ctrl+C / Ctrl+X): their local paths.</summary>
    Files,

    /// <summary>Text the program put on the clipboard (names, paths, details).</summary>
    Text,
}

/// <summary>One entry of Edit > Clipboard history.</summary>
public sealed class ClipboardHistoryEntry
{
    public ClipboardEntryKind Kind { get; set; }

    /// <summary>The files were cut (a paste moves them).</summary>
    public bool Cut { get; set; }

    /// <summary>The local paths (<see cref="ClipboardEntryKind.Files"/>) or the text as one item.</summary>
    public List<string> Items { get; set; } = [];

    /// <summary>When it was put on the clipboard (UTC).</summary>
    public DateTime Time { get; set; }

    public static ClipboardHistoryEntry ForFiles(IEnumerable<string> paths, bool cut, DateTime time) =>
        new() { Kind = ClipboardEntryKind.Files, Cut = cut, Items = [.. paths], Time = time };

    public static ClipboardHistoryEntry ForText(string text, DateTime time) =>
        new() { Kind = ClipboardEntryKind.Text, Items = [text], Time = time };

    /// <summary>The text of a text entry.</summary>
    [JsonIgnore]
    public string Text => Items.Count > 0 ? Items[0] : string.Empty;

    /// <summary>Holds the same thing as <paramref name="other"/> (the kind and the items; cut or not counts for files).</summary>
    public bool SameAs(ClipboardHistoryEntry other) =>
        Kind == other.Kind && Cut == other.Cut && Items.SequenceEqual(other.Items, StringComparer.Ordinal);
}

/// <summary>
/// The clipboard history (user's request, 19 December 2026): what the program put on the clipboard, the latest first;
/// the same content again moves to the top instead of being kept twice.
/// </summary>
public static class ClipboardHistory
{
    /// <summary>A longer text is kept cut to this many characters.</summary>
    public const int MaxTextLength = 100_000;

    /// <summary>A file list longer than this is kept cut (the history is a convenience, not a store).</summary>
    public const int MaxPaths = 10_000;

    /// <summary>Puts <paramref name="entry"/> first, drops an earlier entry with the same content, cuts the list to <paramref name="limit"/>.</summary>
    public static void Add(List<ClipboardHistoryEntry> history, ClipboardHistoryEntry entry, int limit)
    {
        if (entry.Items.Count == 0 || (entry.Kind == ClipboardEntryKind.Text && entry.Text.Length == 0))
        {
            return;
        }
        if (entry.Kind == ClipboardEntryKind.Text && entry.Text.Length > MaxTextLength)
        {
            entry.Items = [entry.Text[..MaxTextLength]];
        }
        if (entry.Items.Count > MaxPaths)
        {
            entry.Items = entry.Items.Take(MaxPaths).ToList();
        }
        history.RemoveAll(e => e.SameAs(entry));
        if (limit <= 0)
        {
            return;
        }
        history.Insert(0, entry);
        if (history.Count > limit)
        {
            history.RemoveRange(limit, history.Count - limit);
        }
    }
}
