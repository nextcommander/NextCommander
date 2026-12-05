using System.Reflection;
using NextCommander.Core.Help;

namespace NextCommander.App.Services;

/// <summary>
/// The user guides built into the program (docs/guide in English, web/content/guides/tr in Turkish), for the assistant's
/// how-to answers (user's request, 5 December 2026). English is searched and sent; a section is shown in Turkish when
/// the program is: the Turkish guide has the same headings in the same order, so the same index is the same section.
/// </summary>
public static class Guides
{
    private const string Prefix = "NextCommander.App.Guides.";

    private static readonly Lazy<GuideIndex> s_english = new(() => Load("en"));
    private static readonly Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<GuideSection>>> s_translated = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every section of the English guides.</summary>
    public static GuideIndex English => s_english.Value;

    /// <summary>The section in <paramref name="language"/> when the program has that guide with the same sections; else itself.</summary>
    public static GuideSection In(GuideSection section, string language)
    {
        if (language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return section;
        }
        var guides = Translated(language.Split('-')[0]);
        return guides.TryGetValue(section.Guide, out var sections)
            && sections.Count == English.Sections.Count(s => s.Guide == section.Guide)
            && section.Index < sections.Count
            ? sections[section.Index]
            : section;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<GuideSection>> Translated(string language)
    {
        lock (s_translated)
        {
            if (!s_translated.TryGetValue(language, out var guides))
            {
                guides = Read(language).ToDictionary(g => g.Name, g => GuideIndex.Parse(g.Name, g.Text), StringComparer.Ordinal);
                s_translated[language] = guides;
            }
            return guides;
        }
    }

    private static GuideIndex Load(string language)
    {
        var index = new GuideIndex();
        foreach (var (name, text) in Read(language).OrderBy(g => g.Name, StringComparer.Ordinal))
        {
            index.Add(name, text);
        }
        return index;
    }

    private static IEnumerable<(string Name, string Text)> Read(string language)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var prefix = Prefix + language + ".";
        foreach (var resource in assembly.GetManifestResourceNames().Where(r => r.StartsWith(prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream is null)
            {
                continue;
            }
            using var reader = new StreamReader(stream);
            yield return (resource[prefix.Length..^".md".Length], reader.ReadToEnd());
        }
    }
}
