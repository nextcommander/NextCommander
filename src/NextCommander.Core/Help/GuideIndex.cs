using System.Text;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Help;

/// <summary>
/// A section of a user guide (docs/guide/*.md): the guide's title, the heading, its anchor on the page and its text.
/// <see cref="Index"/> counts the sections of the guide in order: a translated guide keeps the same headings in the same
/// order, so the same index is the same section there.
/// </summary>
public sealed record GuideSection(string Guide, string GuideTitle, string Title, string Anchor, string Text, int Index, string? Parent = null)
{
    /// <summary>"Tools › Find files (Alt+F7)"; a ### section with its ## heading between.</summary>
    public string Place => GuideTitle + (Parent is { } parent ? " › " + parent : string.Empty) + " › " + Title;
}

/// <summary>
/// The user guides cut into sections (## and ### headings) and searched by words, for the assistant's how-to answers
/// (user's request, 5 December 2026): only the few sections that match go with the question.
/// </summary>
public sealed partial class GuideIndex
{
    /// <summary>A section longer than this is cut (with a note) when it is sent.</summary>
    public const int SectionLimit = 6000;

    private readonly List<GuideSection> _sections = [];

    public IReadOnlyList<GuideSection> Sections => _sections;

    /// <summary>Adds a guide; <paramref name="name"/> is its file name without .md ("tools").</summary>
    public void Add(string name, string markdown)
    {
        foreach (var section in Parse(name, markdown))
        {
            _sections.Add(section);
        }
    }

    /// <summary>The sections of one guide: the text before the first ## (title, contents) is left out.</summary>
    public static IReadOnlyList<GuideSection> Parse(string name, string markdown)
    {
        var lines = markdown.ReplaceLineEndings("\n").Split('\n');
        var guideTitle = lines.FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim() ?? name;
        var sections = new List<GuideSection>();
        string? title = null;
        string? parent = null;
        string? sectionParent = null;
        var text = new StringBuilder();
        var inCode = false;
        void Close()
        {
            if (title is not null)
            {
                sections.Add(new GuideSection(name, guideTitle, title, Anchor(title), text.ToString().Trim(), sections.Count, sectionParent));
            }
            text.Clear();
        }
        foreach (var line in lines)
        {
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                inCode = !inCode;
            }
            var level = inCode ? 0 : line.StartsWith("### ", StringComparison.Ordinal) ? 3 : line.StartsWith("## ", StringComparison.Ordinal) ? 2 : 0;
            if (level > 0)
            {
                Close();
                var heading = line[(level + 1)..].Trim();
                title = heading;
                if (level == 2)
                {
                    parent = heading;
                }
                sectionParent = level == 3 ? parent : null;
                continue;
            }
            if (title is not null && !line.StartsWith("![", StringComparison.Ordinal) && !line.StartsWith("[Back to", StringComparison.Ordinal))
            {
                text.AppendLine(line);
            }
        }
        Close();
        return sections;
    }

    /// <summary>The anchor GitHub and the site give a heading: lower case, punctuation dropped, spaces as '-'.</summary>
    public static string Anchor(string heading)
    {
        var text = new StringBuilder();
        foreach (var c in heading.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
            {
                text.Append(c);
            }
            else if (c == ' ')
            {
                text.Append('-');
            }
        }
        return text.ToString();
    }

    /// <summary>
    /// The sections that match the words best, best first, together at most <paramref name="characters"/> long. A word
    /// in a heading counts more than one in the text; common words are left out; a word matches the start of a longer one
    /// ("sync" → "synchronize").
    /// </summary>
    public IReadOnlyList<GuideSection> Search(string words, int count = 6, int characters = 16_000)
    {
        var terms = Terms(words);
        if (terms.Count == 0)
        {
            return [];
        }
        var scored = new List<(GuideSection Section, double Score)>();
        foreach (var section in _sections)
        {
            var titleWords = Words(section.Place);
            var textWords = Words(section.Text);
            double score = 0;
            var found = 0;
            foreach (var term in terms)
            {
                var inTitle = titleWords.Count(w => Matches(w, term));
                var inText = textWords.Count(w => Matches(w, term));
                if (inTitle + inText > 0)
                {
                    found++;
                    score += inTitle * 4 + Math.Log2(1 + inText);
                }
            }
            if (found > 0)
            {
                // sections holding more of the words first; long sections do not win by length alone
                scored.Add((section, score * found / Math.Log2(16 + textWords.Count)));
            }
        }
        var picked = new List<GuideSection>();
        var total = 0;
        foreach (var (section, _) in scored.OrderByDescending(s => s.Score))
        {
            var length = Math.Min(section.Text.Length, SectionLimit);
            if (picked.Count >= count || (picked.Count > 0 && total + length > characters))
            {
                break;
            }
            picked.Add(section);
            total += length;
        }
        return picked;
    }

    private static bool Matches(string word, string term) =>
        word.Equals(term, StringComparison.Ordinal) || (term.Length >= 4 && word.StartsWith(term, StringComparison.Ordinal))
        || (word.Length >= 4 && term.StartsWith(word, StringComparison.Ordinal));

    private static List<string> Terms(string words) => [.. Words(words).Where(w => w.Length >= 2 && !s_common.Contains(w)).Distinct()];

    private static List<string> Words(string text) => [.. WordPattern().Matches(text.ToLowerInvariant()).Select(m => m.Value)];

    private static readonly HashSet<string> s_common = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "how", "can", "do", "does", "to", "of", "in", "on", "at", "is", "are", "a", "an", "it", "its",
        "with", "from", "by", "or", "be", "this", "that", "what", "where", "which", "when", "my", "me", "you", "your", "use",
        "using", "into", "as", "not", "there", "nextcommander",
    };

    [GeneratedRegex(@"[\p{L}\p{N}_+]+")]
    private static partial Regex WordPattern();
}
