using NextCommander.App.Services;
using NextCommander.Core.Commands;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Quick open (Ctrl+Shift+O; user's request, 19 December 2026): type a few letters of a name in their order and go to
/// the file or folder. The places the user knows come first (recent files, frequent and hotlist folders, the active
/// folder's items), then the program's own file index (<see cref="LocalFileIndex.FindFuzzy"/>), or, while that is off,
/// the system's index for names holding the text.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>How many rows quick open shows.</summary>
    internal const int QuickOpenRows = 50;

    /// <summary>A quick open row's place.</summary>
    internal sealed record QuickOpenTarget(VfsPath Path, bool IsDirectory);

    private void RegisterQuickOpenCommands(CommandRegistry c) =>
        c.Register("nc_QuickOpen", "Quick open: type letters of a file or folder name and go to it", _ => QuickOpenAsync());

    public async Task QuickOpenAsync()
    {
        var known = KnownPlaces();
        var first = known.Where(k => k.Bonus >= KnownBonus).Take(20).Select(k => Row(k.Target)).ToList();
        var choice = await _dialogs.SearchQuickListAsync("Quick open", first, (text, ct) => QuickOpenSearchAsync(text, known, ct), ["Open"]);
        if (choice?.Item.Value is not QuickOpenTarget target)
        {
            return;
        }
        if (target.IsDirectory)
        {
            await ActivePanel.NavigateAsync(target.Path);
            return;
        }
        if (target.Path.Parent is not { } folder)
        {
            return;
        }
        await ActivePanel.NavigateAsync(folder, target.Path.Name);
        if (choice.Action == 0)
        {
            await ActivePanel.OpenCursorAsync();
        }
    }

    private const int KnownBonus = 3_000;

    /// <summary>Answers for the index (tests; null: the program's own index, else the system's).</summary>
    internal Func<string, IReadOnlyList<LocalFileIndex.FuzzyResult>>? QuickOpenIndexOverride { get; set; }

    /// <summary>The places the user knows, each once: recent files and frequent / hotlist folders (a bonus), the active folder's items (a smaller one).</summary>
    private List<(QuickOpenTarget Target, int Bonus)> KnownPlaces()
    {
        var result = new List<(QuickOpenTarget, int)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(VfsPath? path, bool isDirectory, int bonus)
        {
            if (path is not null && seen.Add(path.ToString()))
            {
                result.Add((new QuickOpenTarget(path, isDirectory), bonus));
            }
        }
        foreach (var path in RecentFiles)
        {
            Add(path, false, KnownBonus);
        }
        foreach (var folder in _settings.FrequentDirectories.OrderByDescending(f => f.Score))
        {
            Add(TryParsePath(folder.Path), true, KnownBonus);
        }
        foreach (var entry in _settings.Hotlist.Where(h => !string.IsNullOrWhiteSpace(h.Path)))
        {
            Add(TryParsePath(Environment.ExpandEnvironmentVariables(entry.Path)), true, KnownBonus);
        }
        foreach (var item in ActivePanel.Items)
        {
            if (item.Entry is { } entry && entry.Name != "..")
            {
                Add(entry.Path, entry.IsDirectory, KnownBonus / 3);
            }
        }
        return result;
    }

    /// <summary>The rows for a text: the known places matching it, then the index's, the best first.</summary>
    internal async Task<IReadOnlyList<QuickListItem>> QuickOpenSearchAsync(string text, IReadOnlyList<(QuickOpenTarget Target, int Bonus)> known, CancellationToken ct)
    {
        var query = FuzzyMatch.Parse(text);
        if (query.Name.Length == 0)
        {
            return [];
        }
        var scored = new Dictionary<string, (QuickOpenTarget Target, int Score)>(StringComparer.Ordinal);
        void Add(QuickOpenTarget target, int score)
        {
            var key = target.Path.ToString();
            if (!scored.TryGetValue(key, out var old) || old.Score < score)
            {
                scored[key] = (target, score);
            }
        }
        foreach (var (target, bonus) in known)
        {
            if (FuzzyMatch.ScorePath(query, target.Path.ToDisplayString()) is { } score)
            {
                Add(target, score + bonus);
            }
        }
        foreach (var (target, score) in await IndexMatchesAsync(text, query, ct))
        {
            Add(target, score);
        }
        ct.ThrowIfCancellationRequested();
        return [.. scored.Values.OrderByDescending(s => s.Score).ThenBy(s => s.Target.Path.ToString(), StringComparer.Ordinal)
            .Take(QuickOpenRows).Select(s => Row(s.Target))];
    }

    /// <summary>The index's matches: the program's own when it is ready, else the system's for names holding the text.</summary>
    private async Task<IReadOnlyList<(QuickOpenTarget Target, int Score)>> IndexMatchesAsync(string text, FuzzyMatch.Query query, CancellationToken ct)
    {
        if (QuickOpenIndexOverride is { } fake)
        {
            return [.. fake(text).Select(f => (new QuickOpenTarget(VfsPath.Local(f.Path), f.IsDirectory), f.Score))];
        }
        if (FileIndexes.Local is { IsReady: true } local)
        {
            var found = await Task.Run(() => local.FindFuzzy(text, QuickOpenRows, ct), ct);
            return [.. found.Select(f => (new QuickOpenTarget(VfsPath.Local(f.Path), f.IsDirectory), f.Score))];
        }
        if (query.Name.Length < 2 || FileIndexes.Default is not { } index)
        {
            return [];
        }
        var result = new List<(QuickOpenTarget, int)>();
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var count = 0;
            await foreach (var path in index.QueryAsync(home, [$"*{query.Name}*"], ct))
            {
                if (FuzzyMatch.ScorePath(query, path) is { } score)
                {
                    result.Add((new QuickOpenTarget(VfsPath.Local(path), Directory.Exists(path)), score));
                }
                if (++count >= 2_000)
                {
                    break;
                }
            }
        }
        catch (IOException)
        {
            // the system's index does not answer: the known places only
        }
        return result;
    }

    private static QuickListItem Row(QuickOpenTarget target)
    {
        var display = target.Path.ToDisplayString().TrimEnd('/', '\\');
        var name = target.Path.Name is { Length: > 0 } n ? n : display;
        var folder = target.Path.Parent?.ToDisplayString() ?? string.Empty;
        return new QuickListItem(target.IsDirectory ? name + Path.DirectorySeparatorChar : name, folder, target);
    }
}
