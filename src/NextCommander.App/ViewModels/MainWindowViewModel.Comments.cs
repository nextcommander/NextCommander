using Avalonia;
using Avalonia.Media.Imaging;
using NextCommander.Core.Ai;
using NextCommander.Core.Localization;
using NextCommander.Core.Text;
using NextCommander.Core.Tools;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_SuggestComments (user's request, 5 December 2026): comments for the selected files from the AI: their names, sizes,
/// dates, the comments they have, the first KB of the text files and, for one picture, the picture. The suggestions are
/// shown in a list to change; the ones kept go to descript.ion and Ctrl+Z puts the earlier comments back.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The start of a text file read for its comment.</summary>
    private const int CommentSampleBytes = 4096;

    /// <summary>A picture is sent at most this large on its longer side.</summary>
    private const int CommentPictureSide = 1024;

    private static readonly HashSet<string> s_textExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "", ".txt", ".md", ".markdown", ".csv", ".tsv", ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".conf", ".log", ".nfo",
        ".srt", ".vtt", ".html", ".htm", ".css", ".sql", ".cs", ".js", ".ts", ".py", ".sh", ".ps1", ".bat", ".cmd", ".java",
        ".c", ".cpp", ".h", ".hpp", ".go", ".rs", ".rb", ".php", ".swift", ".kt", ".toml", ".tex", ".rtf", ".eml", ".ics", ".vcf",
    };

    private static readonly HashSet<string> s_pictureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp",
    };

    private async Task SuggestCommentsAsync()
    {
        if (!AiOffered)
        {
            await _dialogs.ShowMessageAsync("AI", "The AI features are off: Configuration > Operation > AI.");
            return;
        }
        var panel = ActivePanel;
        if (panel.CurrentPath is not { IsLocal: true } folder)
        {
            await _dialogs.ShowMessageAsync("Comment", "Comments are only kept for local files (descript.ion).");
            return;
        }
        var entries = panel.GetSelectedEntries().Where(e => !e.Name.Equals(Descriptions.FileName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (entries.Count == 0)
        {
            return;
        }
        if (entries.Count > AiTasks.CommentFileCount)
        {
            await _dialogs.ShowMessageAsync("Suggested comments", T($"Comments are suggested for the first {AiTasks.CommentFileCount} of the {entries.Count} selected files."));
            entries = entries[..AiTasks.CommentFileCount];
        }
        var existing = Descriptions.Read(folder.Path);
        var files = new List<CommentFile>();
        foreach (var e in entries)
        {
            files.Add(new CommentFile(e.Name, e.Size, e.LastWriteTime, e.IsDirectory, existing.GetValueOrDefault(e.Name), e.IsDirectory ? null : await TextStartAsync(e)));
        }
        var picture = entries is [{ IsDirectory: false } only] && s_pictureExtensions.Contains(Path.GetExtension(only.Name)) ? PictureForComment(only) : null;

        var answer = await Ai.AskAsync(AiTasks.SuggestComments(files, AiTasks.LanguageName(Localizer.CurrentLanguage), picture));
        if (answer is null)
        {
            return;
        }
        IReadOnlyDictionary<int, string> comments;
        try
        {
            comments = AiTasks.ReadComments(answer.Text, files.Count);
        }
        catch (AiException ex)
        {
            await _dialogs.ShowMessageAsync("AI", ex.Message);
            return;
        }
        var suggestions = comments.OrderBy(c => c.Key).Select(c => new Views.Dialogs.CommentSuggestion(files[c.Key].Name, files[c.Key].Existing, c.Value)).ToList();
        if (suggestions.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Suggested comments", "The AI suggested no comments.");
            return;
        }
        if (await _dialogs.ChooseCommentsAsync(suggestions, answer) is not { Count: > 0 } chosen)
        {
            return;
        }
        if (!SaveComments(folder.Path, chosen, out var before, out var problem))
        {
            await _dialogs.ShowMessageAsync("Comment", problem!);
            return;
        }
        Undo.Push(new Services.UndoStep(chosen.Count == 1 ? $"Comment of “{chosen[0].Name}”" : $"Comments of {chosen.Count} files", token =>
        {
            var undone = SaveComments(folder.Path, [.. before.Select(b => (b.Key, b.Value ?? string.Empty))], out _, out var error);
            return Task.FromResult(new Services.UndoResult(undone ? before.Count : 0, error is null ? [] : [error]));
        })
        {
            Plan = [.. chosen.Take(8).Select(c => before[c.Name] is { } old ? T($"{c.Name}: back to “{old}”") : T($"{c.Name}: comment removed"))],
            Files = [.. chosen.Select(c => Path.Combine(folder.Path, c.Name))],
        });
        await panel.RefreshAsync();
    }

    /// <summary>Writes comments (an empty one removes it) and gives the comments they replaced (null: none).</summary>
    private static bool SaveComments(string folder, IReadOnlyList<(string Name, string Comment)> comments, out Dictionary<string, string?> before, out string? problem)
    {
        before = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        problem = null;
        try
        {
            var all = Descriptions.Read(folder);
            foreach (var (name, comment) in comments)
            {
                before[name] = all.GetValueOrDefault(name);
                if (string.IsNullOrWhiteSpace(comment))
                {
                    all.Remove(name);
                }
                else
                {
                    all[name] = comment.Trim();
                }
            }
            Descriptions.Save(folder, all);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = ex.Message;
            return false;
        }
    }

    /// <summary>The start of a text file (null: not a text file, or unreadable).</summary>
    private async Task<string?> TextStartAsync(VfsEntry entry)
    {
        if (entry.Size == 0 || !s_textExtensions.Contains(Path.GetExtension(entry.Name)))
        {
            return null;
        }
        try
        {
            await using var stream = await _registry.Resolve(entry.Path).OpenReadAsync(entry.Path, CancellationToken.None);
            var buffer = new byte[CommentSampleBytes];
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
            var sample = buffer.AsSpan(0, read);
            if (sample.Contains((byte)0))
            {
                return null; // binary after all
            }
            var encoding = EncodingDetector.Detect(sample, out var bom);
            return encoding.GetString(sample[bom..]).TrimEnd('�');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>A picture as PNG, at most <see cref="CommentPictureSide"/> on its longer side (null: it does not load).</summary>
    private static byte[]? PictureForComment(VfsEntry entry)
    {
        try
        {
            using var bitmap = new Bitmap(entry.Path.Path);
            var size = bitmap.PixelSize;
            var scale = Math.Min(1.0, (double)CommentPictureSide / Math.Max(size.Width, size.Height));
            using var memory = new MemoryStream();
            if (scale < 1)
            {
                using var scaled = bitmap.CreateScaledBitmap(new PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale))));
                scaled.Save(memory, new PngBitmapEncoderOptions());
            }
            else
            {
                bitmap.Save(memory, new PngBitmapEncoderOptions());
            }
            return memory.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }
}
