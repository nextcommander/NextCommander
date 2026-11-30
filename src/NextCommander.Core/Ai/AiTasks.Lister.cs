using System.Globalization;

namespace NextCommander.Core.Ai;

/// <summary>
/// The Lister (user's request, 29 November 2026): the text of the file shown summarized, translated or asked about, and a
/// picture described with the text in it. The file's name and its text (or the picture) leave the computer, shown first.
/// </summary>
public static partial class AiTasks
{
    /// <summary>At most this much of a file's text goes with a summary or a question.</summary>
    public const int FileTextChars = 60000;

    /// <summary>At most this much goes with a translation (the answer is as long as the text).</summary>
    public const int TranslateChars = 20000;

    /// <summary>The text cut to <paramref name="limit"/> at a whole line, with a note of what was left out.</summary>
    private static string FileText(string name, string text, int limit)
    {
        text = text.Trim();
        var head = $"File: {name}\n";
        if (text.Length <= limit)
        {
            return head + "\n" + text;
        }
        var cut = text.LastIndexOf('\n', limit);
        var part = text[..(cut > limit / 2 ? cut : limit)];
        return head + string.Create(CultureInfo.InvariantCulture, $"(only the first {part.Length:N0} of {text.Length:N0} characters)\n\n") + part;
    }

    /// <summary>The file's text summed up in <paramref name="languageName"/>.</summary>
    public static AiRequest Summarize(string name, string text, string languageName) =>
        new($"""
            You summarize a file a user is looking at in a file manager's viewer: what it is and its main points, the most
            important first; numbers, dates, names and decisions that matter; a short list where it helps. Be short (at
            most about 200 words). When only the first part was sent, say that the summary covers that part. Answer in
            {languageName}.
            """,
            FileText(name, text, FileTextChars), MaxTokens: 2500);

    /// <summary>The file's text translated into <paramref name="languageName"/>.</summary>
    public static AiRequest Translate(string name, string text, string languageName) =>
        new($"""
            You translate the text of a file into {languageName}. Keep its structure: paragraphs, lists, headings, line
            breaks, code, numbers, names and markup stay as they are; translate only the words meant for people. Answer
            with the translation only, no remarks. When the text is already in {languageName}, say so in one sentence.
            """,
            FileText(name, text, TranslateChars), MaxTokens: 12000);

    /// <summary>A question about the file's text, answered from it in <paramref name="languageName"/>.</summary>
    public static AiRequest AskAboutFile(string name, string text, string question, string languageName) =>
        new($"""
            You answer a user's question about a file they are looking at in a file manager's viewer, only from its text.
            Quote or point to the part the answer comes from; when the text does not tell, say so. Be short. Answer in
            {languageName}.
            """,
            $"Question: {question.Trim()}\n\n" + FileText(name, text, FileTextChars), MaxTokens: 2500);

    /// <summary>
    /// A picture described: what it shows and the text in it, word for word (OCR); <paramref name="question"/> instead
    /// when the user asks something about it.
    /// </summary>
    public static AiRequest DescribePicture(string name, int width, int height, byte[] image, string mediaType, string? question, string languageName) =>
        new($"""
            You look at a picture a user opened in a file manager's viewer. {(string.IsNullOrWhiteSpace(question)
                ? "Describe briefly what it shows; then, when there is text in it, give that text word for word (as it is written, its own language) under a line \"Text:\"."
                : "Answer the user's question about it from what you see; say so when the picture does not tell.")}
            Be short. Answer in {languageName}.
            """,
            (string.IsNullOrWhiteSpace(question) ? string.Empty : $"Question: {question.Trim()}\n")
            + string.Create(CultureInfo.InvariantCulture, $"Picture: {name} ({width} × {height}, sent as {mediaType}, {image.Length / 1024.0:0} KB)"),
            MaxTokens: 2500)
        {
            Image = image,
            ImageMediaType = mediaType,
        };
}
