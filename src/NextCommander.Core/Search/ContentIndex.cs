using System.Text;

namespace NextCommander.Core.Search;

/// <summary>
/// A file index of the system that knows the files' contents (user's request, 19 December 2026): Windows Search, GNOME's
/// LocalSearch (Tracker), KDE's Baloo, macOS Spotlight. Like <see cref="IFileIndex"/> it only proposes candidates (the
/// searcher reads every one); it finds whole words (and, where the index can, word starts), only in what the system
/// indexes, so it is a switch of its own in Find files, off by default.
/// </summary>
public interface IContentIndex
{
    string Name { get; }

    bool IsAvailable { get; }

    /// <summary>Full paths of the files below <paramref name="root"/> whose indexed contents hold the words of <paramref name="text"/>.</summary>
    /// <exception cref="IOException">The index cannot be queried.</exception>
    IAsyncEnumerable<string> QueryAsync(string root, string text, CancellationToken cancellationToken);
}

public static class ContentIndexes
{
    private static IContentIndex? s_default;
    private static bool s_searched;

    /// <summary>Overrides the system's content index (tests).</summary>
    public static IContentIndex? Override { get; set; }

    /// <summary>The system's content index, or null when there is none.</summary>
    public static IContentIndex? Default
    {
        get
        {
            if (Override is not null)
            {
                return Override;
            }
            if (!s_searched)
            {
                IContentIndex[] candidates = OperatingSystem.IsWindows() ? [new WindowsSearchIndex()]
                    : OperatingSystem.IsMacOS() ? [new SpotlightContentIndex()]
                    : [new BalooIndex(), new TrackerIndex()];
                s_default = candidates.FirstOrDefault(c => c.IsAvailable);
                s_searched = true;
            }
            return s_default;
        }
    }

    /// <summary>The words of a search text for an index (quotes and the query languages' operators left out).</summary>
    public static IReadOnlyList<string> Words(string text) =>
        [.. text.Split([' ', '\t', '"', '\'', '(', ')', '*', ':', '='], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 0)];

    /// <summary>The local paths of an index's file:// URIs (others left out).</summary>
    public static string? PathOfUri(string text)
    {
        var at = text.IndexOf("file://", StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }
        var uri = text[at..].Trim();
        var end = uri.IndexOfAny([' ', '\t']);
        if (end > 0)
        {
            uri = uri[..end];
        }
        return Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile ? Uri.UnescapeDataString(parsed.AbsolutePath) : null;
    }
}

/// <summary>macOS Spotlight's contents (mdfind with the words: names and contents).</summary>
public sealed class SpotlightContentIndex : IContentIndex
{
    private readonly string? _exe = OperatingSystem.IsMacOS() ? FileIndexes.FindExecutable("mdfind") : null;

    public string Name => "Spotlight";

    public bool IsAvailable => _exe is not null;

    public IAsyncEnumerable<string> QueryAsync(string root, string text, CancellationToken cancellationToken) =>
        FileIndexes.RunAsync(_exe!, ["-0", "-onlyin", root, string.Join(' ', ContentIndexes.Words(text))], '\0', Encoding.UTF8, cancellationToken);
}

/// <summary>KDE's Baloo (baloosearch6 / baloosearch -d folder words): one path a line, then the time it took.</summary>
public sealed class BalooIndex(string? executable = null) : IContentIndex
{
    private readonly string? _exe = executable ?? (OperatingSystem.IsLinux() ? FileIndexes.FindExecutable("baloosearch6", "baloosearch") : null);

    public string Name => "Baloo";

    public bool IsAvailable => _exe is not null;

    public async IAsyncEnumerable<string> QueryAsync(string root, string text, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var line in FileIndexes.RunAsync(_exe!, ["-d", root, .. ContentIndexes.Words(text)], '\n', Encoding.UTF8, cancellationToken).ConfigureAwait(false))
        {
            if (line.StartsWith('/'))
            {
                yield return line; // not "Elapsed: ..."
            }
        }
    }
}

/// <summary>GNOME's LocalSearch (localsearch search, GNOME 47+; tracker3 search before): the file:// URI of each hit.</summary>
public sealed class TrackerIndex(string? executable = null) : IContentIndex
{
    private readonly string? _exe = executable ?? (OperatingSystem.IsLinux() ? FileIndexes.FindExecutable("localsearch", "tracker3") : null);

    public string Name => "LocalSearch";

    public bool IsAvailable => _exe is not null;

    public async IAsyncEnumerable<string> QueryAsync(string root, string text, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var line in FileIndexes.RunAsync(_exe!, ["search", "--disable-color", "--limit", "100000", .. ContentIndexes.Words(text)], '\n', Encoding.UTF8,
            cancellationToken).ConfigureAwait(false))
        {
            if (ContentIndexes.PathOfUri(line) is { } path)
            {
                yield return path; // the searcher keeps those below the folder
            }
        }
    }
}

/// <summary>
/// Windows Search through its OLE DB provider, from Windows PowerShell's ADODB (no OLE DB package in the program): the
/// words as a CONTAINS of word starts, below the folder (SCOPE). Not yet tried on a real Windows.
/// </summary>
public sealed class WindowsSearchIndex : IContentIndex
{
    /// <summary>The script; the folder and the words come in NC_SEARCH_ROOT / NC_SEARCH_WORDS (never in the command).</summary>
    public const string Script = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = [Text.Encoding]::UTF8
        $root = $env:NC_SEARCH_ROOT.TrimEnd('\') + '\'
        $words = ($env:NC_SEARCH_WORDS -split "`n" | Where-Object { $_ } | ForEach-Object { '"' + $_.Replace('"', '').Replace("'", "''") + '*"' }) -join ' AND '
        $sql = "SELECT System.ItemPathDisplay FROM SYSTEMINDEX WHERE SCOPE='file:" + $root.Replace("'", "''") + "' AND CONTAINS(*, '" + $words + "')"
        $connection = New-Object -ComObject ADODB.Connection
        $connection.Open("Provider=Search.CollatorDSO;Extended Properties='Application=Windows';")
        $records = New-Object -ComObject ADODB.Recordset
        $records.Open($sql, $connection)
        while (-not $records.EOF) { [Console]::Out.WriteLine($records.Fields.Item('System.ItemPathDisplay').Value); $records.MoveNext() }
        $records.Close(); $connection.Close()
        """;

    private readonly string? _powerShell = OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe")
        : null;

    public string Name => "Windows Search";

    public bool IsAvailable => _powerShell is not null && File.Exists(_powerShell);

    public IAsyncEnumerable<string> QueryAsync(string root, string text, CancellationToken cancellationToken) =>
        FileIndexes.RunAsync(_powerShell!,
            ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(Script))],
            '\n', Encoding.UTF8, cancellationToken,
            new Dictionary<string, string> { ["NC_SEARCH_ROOT"] = root, ["NC_SEARCH_WORDS"] = string.Join('\n', ContentIndexes.Words(text)) });
}
