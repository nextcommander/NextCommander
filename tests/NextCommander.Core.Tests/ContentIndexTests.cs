using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>The system's content index as the candidates of a content search (user's request, 19 December 2026).</summary>
[Collection("FileIndex")] // the index overrides are global
public sealed class ContentIndexTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly ProviderRegistry _registry = new([new LocalFileSystemProvider()]);

    public void Dispose()
    {
        ContentIndexes.Override = null;
        _tmp.Dispose();
    }

    private sealed class FakeIndex(params string[] paths) : IContentIndex
    {
        public List<(string Root, string Text)> Queries { get; } = [];

        public string Name => "Fake";

        public bool IsAvailable => true;

        public async IAsyncEnumerable<string> QueryAsync(string root, string text, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Queries.Add((root, text));
            await Task.Yield();
            foreach (var path in paths)
            {
                yield return path;
            }
        }
    }

    [Fact]
    public async Task The_index_proposes_and_the_searcher_reads()
    {
        var hit = _tmp.Write("a.txt", "the quarterly report");
        var stale = _tmp.Write("b.txt", "nothing here any more"); // the index is behind
        var missed = _tmp.Write("c.txt", "quarterly report too");  // not in the index: not found (whole words, indexed files only)
        var index = new FakeIndex(hit, stale, "/elsewhere/x.txt");
        ContentIndexes.Override = index;

        var options = new SearchOptions { SearchIn = _tmp.Root, ContainingText = "quarterly report", UseContentIndex = true };
        var searcher = new FileSearcher(_registry, options);
        var hits = new List<string>();
        await searcher.RunAsync(e => hits.Add(e.Path.Path), CancellationToken.None);
        Assert.Equal([hit], hits);
        Assert.Equal("Fake", searcher.Progress.IndexUsed);
        Assert.Equal((Path.TrimEndingDirectorySeparator(_tmp.Root), "quarterly report"), Assert.Single(index.Queries));

        // a regex, "not containing" (other files) or the switch off: the folder is walked, the index not asked
        var regex = options.Clone();
        regex.ContentIsRegex = true;
        var off = options.Clone();
        off.UseContentIndex = false;
        foreach (var other in new[] { regex, off })
        {
            hits.Clear();
            await new FileSearcher(_registry, other).RunAsync(e => hits.Add(e.Path.Path), CancellationToken.None);
            Assert.Equal([hit, missed], hits.Order(StringComparer.Ordinal));
        }
        var not = options.Clone();
        not.NotContaining = true;
        hits.Clear();
        await new FileSearcher(_registry, not).RunAsync(e => hits.Add(e.Path.Path), CancellationToken.None);
        Assert.Equal([stale], hits);
        Assert.Single(index.Queries);

        // an index answering nothing (a folder it does not cover): walked
        ContentIndexes.Override = new FakeIndex();
        hits.Clear();
        await new FileSearcher(_registry, options).RunAsync(e => hits.Add(e.Path.Path), CancellationToken.None);
        Assert.Equal([hit, missed], hits.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Words_and_uris_are_read()
    {
        Assert.Equal(["quarterly", "report", "2026"], ContentIndexes.Words("\"quarterly report\" (2026)*"));
        Assert.Equal("/home/ali/Belgeler/rapor 1.odt", ContentIndexes.PathOfUri("  file:///home/ali/Belgeler/rapor%201.odt"));
        Assert.Null(ContentIndexes.PathOfUri("Results:"));
    }

    private string Script(string name, string body)
    {
        var path = Path.Combine(_tmp.Root, name);
        File.WriteAllText(path, "#!/bin/sh\n" + body);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
        }
        return path;
    }

    [Fact]
    public async Task Baloo_and_localsearch_output_is_read()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // shell scripts stand for the programs
        }
        var baloo = new BalooIndex(Script("baloosearch", "echo /home/ali/a.txt\necho \"$1 $2 $3 $4\" > \"$0.args\"\necho /home/ali/b c.odt\necho 'Elapsed: 1.2 msecs'\n"));
        var found = new List<string>();
        await foreach (var path in baloo.QueryAsync("/home/ali", "quarterly report", CancellationToken.None))
        {
            found.Add(path);
        }
        Assert.Equal(["/home/ali/a.txt", "/home/ali/b c.odt"], found);
        Assert.Equal("-d /home/ali quarterly report", File.ReadAllText(Path.Combine(_tmp.Root, "baloosearch.args")).Trim());

        var tracker = new TrackerIndex(Script("localsearch", "echo 'Files:'\necho '  file:///home/ali/a%20b.txt'\necho '    the quarterly report ...'\n"));
        found.Clear();
        await foreach (var path in tracker.QueryAsync("/home/ali", "quarterly", CancellationToken.None))
        {
            found.Add(path);
        }
        Assert.Equal(["/home/ali/a b.txt"], found);
    }

    [Fact]
    public async Task The_windows_search_script_parses_in_powershell()
    {
        var pwsh = new[] { "/opt/homebrew/bin/pwsh", "/usr/local/bin/pwsh", "/usr/bin/pwsh", @"C:\Program Files\PowerShell\7\pwsh.exe" }.FirstOrDefault(File.Exists);
        if (pwsh is null)
        {
            return;
        }
        var file = Path.Combine(_tmp.Root, "search.ps1");
        File.WriteAllText(file, WindowsSearchIndex.Script, Encoding.UTF8);
        var info = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add("$e = $null; $null = [System.Management.Automation.Language.Parser]::ParseFile($env:NC_FILE, [ref]$null, [ref]$e); $e.Count");
        info.Environment["NC_FILE"] = file;
        using var process = Process.Start(info)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal("0", output.Trim());
    }
}
