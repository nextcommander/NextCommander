using System.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Text;

/// <summary>
/// Folder notes: the file of a folder that describes it (README.md, README, readme.txt, notes.md), shown under the
/// panel's file list. Which file is the note, whether it is Markdown, and reading at most <see cref="MaxBytes"/> of it.
/// </summary>
public static class FolderNotes
{
    /// <summary>The note's names, the first one a folder has wins; compared without case.</summary>
    public static readonly IReadOnlyList<string> Names = ["README.md", "README.markdown", "README", "readme.txt", "notes.md"];

    /// <summary>The name of a note made by nc_NewFolderNote.</summary>
    public const string NewNoteName = "notes.md";

    /// <summary>At most this much of a note is read.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>The folder's note among its entries (files only), or null.</summary>
    public static VfsEntry? Find(IEnumerable<VfsEntry> entries)
    {
        VfsEntry? best = null;
        var bestRank = int.MaxValue;
        foreach (var entry in entries)
        {
            if (entry.IsDirectory)
            {
                continue;
            }
            var rank = RankOf(entry.Name);
            if (rank < bestRank)
            {
                best = entry;
                bestRank = rank;
                if (rank == 0)
                {
                    break;
                }
            }
        }
        return best;
    }

    /// <summary>The place of a name in <see cref="Names"/>; <see cref="int.MaxValue"/> when it is not a note's name.</summary>
    public static int RankOf(string name)
    {
        for (var i = 0; i < Names.Count; i++)
        {
            if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return int.MaxValue;
    }

    /// <summary>A Markdown note (rendered); the others are shown as plain text.</summary>
    public static bool IsMarkdown(string name) =>
        name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads at most <see cref="MaxBytes"/> of a note (a byte order mark decides the encoding, else UTF-8).</summary>
    public static async Task<(string Text, bool Truncated)> ReadAsync(Stream stream, CancellationToken cancellationToken, int maxBytes = MaxBytes)
    {
        var buffer = new byte[maxBytes + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        var truncated = length > maxBytes;
        length = Math.Min(length, maxBytes);
        using var reader = new StreamReader(new MemoryStream(buffer, 0, length), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        return (text, truncated);
    }
}
