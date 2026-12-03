using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using NextCommander.Core.Ai;
using NextCommander.Core.Compare;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Lister;

/// <summary>
/// The AI in the Lister (user's request, 29 November 2026), from its right-click menu while the AI features are on:
/// the text of the file shown (a document's text through <see cref="DocumentText"/>) summarized, translated into the
/// program's language or asked about, and a picture described with its text read out. What goes is shown first.
/// </summary>
public sealed partial class ListerView
{
    /// <summary>Pictures are sent at most this wide or high (larger ones scaled down; what Claude reads at full detail).</summary>
    private const int MaxPictureSide = 1568;

    /// <summary>Documents larger than this are not read for the AI.</summary>
    private const long MaxDocumentBytes = 64L << 20;

    private MenuItem[] _aiTextItems = [];
    private MenuItem? _aiPicture;

    /// <summary>The menu's AI items (shown when the menu opens, by what is shown).</summary>
    private IEnumerable<Control> AiMenuItems()
    {
        MenuItem Item(string header, Func<Task> run)
        {
            var item = new MenuItem { Header = header, IsVisible = false };
            item.Click += (_, _) => _ = run();
            return item;
        }
        _aiTextItems =
        [
            Item("Summarize (AI)", SummarizeAsync),
            Item("Translate (AI)", TranslateAsync),
            Item("Ask about this file (AI)...", () => AskAsync(null)),
        ];
        _aiPicture = Item("Describe the picture (AI)", () => DescribePictureAsync(null));
        var separator = new Separator { IsVisible = false };
        _aiSeparator = separator;
        return [separator, .. _aiTextItems, _aiPicture];
    }

    private Separator? _aiSeparator;

    /// <summary>Which AI items the menu shows now: none while the AI is off, the picture's for a picture.</summary>
    private void UpdateAiMenu()
    {
        var on = _context.Ai is { Enabled: true } && Entry is { IsDirectory: false };
        var picture = on && Entry is { } entry && IsImage(entry);
        if (_aiSeparator is not null)
        {
            _aiSeparator.IsVisible = on;
        }
        foreach (var item in _aiTextItems)
        {
            item.IsVisible = on && (!picture || item.Header is "Ask about this file (AI)...");
        }
        if (_aiPicture is not null)
        {
            _aiPicture.IsVisible = picture;
        }
    }

    /// <summary>The text of the file shown: a document's text, otherwise the file read as text; null (said) when there is none.</summary>
    private async Task<string?> TextForAiAsync()
    {
        if (Entry is not { } entry || _context.Ai is null)
        {
            return null;
        }
        try
        {
            if (DocumentText.Supports(entry.Extension))
            {
                if (entry.Size > MaxDocumentBytes)
                {
                    await _context.Dialogs.ShowMessageAsync("AI", "The document is too large to be read for the AI.");
                    return null;
                }
                var data = await ReadAllAsync(entry);
                return string.Join('\n', await Task.Run(() => DocumentText.Lines(entry.Extension, data)));
            }
            if (_binary || _source is null)
            {
                await _context.Dialogs.ShowMessageAsync("AI", "This file has no text to send (it looks like binary data).");
                return null;
            }
            var bytes = _source.ReadBytes(0, (int)Math.Min(_source.Length, AiTasks.FileTextChars * 4L));
            return CurrentEncoding.GetString(bytes);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await _context.Dialogs.ShowMessageAsync("AI", ex.Message);
            return null;
        }
    }

    private async Task<byte[]> ReadAllAsync(VfsEntry entry)
    {
        await using var stream = await _context.Registry.Resolve(entry.Path).OpenReadAsync(entry.Path, CancellationToken.None);
        return await Core.Text.LimitedRead.ReadAllAsync(stream, Math.Max(MaxDocumentBytes, Core.Text.LimitedRead.TextLimit), entry.Name);
    }

    private static string Language => AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage);

    private async Task AskAndShowAsync(string title, AiRequest request)
    {
        if (_context.Ai is { } ai && await ai.AskAsync(request) is { } answer)
        {
            await _context.Dialogs.ShowAiAnswerAsync(title, answer);
        }
    }

    /// <summary>The file's text summed up.</summary>
    public async Task SummarizeAsync()
    {
        if (Entry is { } entry && await TextForAiAsync() is { Length: > 0 } text)
        {
            await AskAndShowAsync("Summary", AiTasks.Summarize(entry.Name, text, Language));
        }
    }

    /// <summary>The file's text translated into the program's language.</summary>
    public async Task TranslateAsync()
    {
        if (Entry is { } entry && await TextForAiAsync() is { Length: > 0 } text)
        {
            await AskAndShowAsync("Translation", AiTasks.Translate(entry.Name, text, Language));
        }
    }

    /// <summary>A question about the file (a picture: about what it shows).</summary>
    public async Task AskAsync(string? question)
    {
        if (Entry is not { } entry)
        {
            return;
        }
        question = string.IsNullOrWhiteSpace(question)
            ? await _context.Dialogs.PromptAsync("Ask about this file (AI)", "Your question:", string.Empty)
            : question;
        if (string.IsNullOrWhiteSpace(question))
        {
            return;
        }
        if (IsImage(entry))
        {
            await DescribePictureAsync(question);
        }
        else if (await TextForAiAsync() is { Length: > 0 } text)
        {
            await AskAndShowAsync("Answer", AiTasks.AskAboutFile(entry.Name, text, question, Language));
        }
    }

    /// <summary>The picture shown (scaled down when large) described, its text read out; or a question about it.</summary>
    public async Task DescribePictureAsync(string? question)
    {
        if (Entry is not { } entry || _context.Ai is null)
        {
            return;
        }
        Bitmap? loaded = null;
        try
        {
            var bitmap = _image.Bitmap;
            if (bitmap is null)
            {
                await using var stream = new MemoryStream(await ReadAllAsync(entry));
                bitmap = loaded = new Bitmap(stream);
            }
            var (png, width, height) = PictureForAi(bitmap);
            await AskAndShowAsync(string.IsNullOrWhiteSpace(question) ? "Picture" : "Answer",
                AiTasks.DescribePicture(entry.Name, width, height, png, "image/png", question, Language));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            await _context.Dialogs.ShowMessageAsync("AI", ex.Message);
        }
        finally
        {
            loaded?.Dispose();
        }
    }

    /// <summary>The picture as PNG, at most <see cref="MaxPictureSide"/> on its longer side.</summary>
    private static (byte[] Png, int Width, int Height) PictureForAi(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var scale = Math.Min(1.0, (double)MaxPictureSide / Math.Max(size.Width, size.Height));
        var target = new PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
        using var memory = new MemoryStream();
        if (scale < 1)
        {
            using var scaled = bitmap.CreateScaledBitmap(target);
            scaled.Save(memory, new PngBitmapEncoderOptions());
        }
        else
        {
            bitmap.Save(memory, new PngBitmapEncoderOptions());
        }
        return (memory.ToArray(), target.Width, target.Height);
    }
}
