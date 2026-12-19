using NextCommander.Core.Search;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>NextCommander's own file index: build, queries, folder sizes, saving and catching up, live changes.</summary>
[Collection("FileIndex")] // FileIndexes.Override is global (FileIndexTests)
public sealed class LocalFileIndexTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Root => Path.Combine(_dir.Root, "kök");

    private string IndexFile => Path.Combine(_dir.Root, "index", "files.idx");

    private void MakeTree()
    {
        _dir.Write(Path.Combine("kök", "rapor.txt"), new string('r', 100));
        _dir.Write(Path.Combine("kök", "Belgeler", "Rapor 2024.TXT"), new string('b', 1000));
        _dir.Write(Path.Combine("kök", "Belgeler", "ğüşİöç.txt"), "x");
        _dir.Write(Path.Combine("kök", "Belgeler", "Alt", "derin.bin"), new string('d', 5000));
        _dir.Write(Path.Combine("kök", "proje", "node_modules", "paket", "index.js"), "js"); // excluded by name
        _dir.Write(Path.Combine("kök", "proje", "kod.cs"), "cs");
    }

    private LocalFileIndex Create() => new([Root], IndexFile, ["node_modules"]) { WatchDelay = TimeSpan.FromMilliseconds(50) };

    private static List<string> Names(IEnumerable<string> paths) => paths.Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList()!;

    private static async Task WaitAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < until)
        {
            await Task.Delay(50);
        }
        Assert.True(condition());
    }

    [Fact]
    public async Task Builds_queries_and_sums_folder_sizes()
    {
        MakeTree();
        using var index = Create();
        Assert.False(index.IsReady);
        await index.StartAsync();
        Assert.True(index.IsReady);
        Assert.Equal(5, index.Files); // rapor, Rapor 2024, ğüşİöç, derin, kod (node_modules left out)
        Assert.Equal(["Rapor 2024.TXT", "rapor.txt", "ğüşİöç.txt"], Names(index.Query(Root, ["*.txt"])));
        Assert.Equal(["Rapor 2024.TXT", "rapor.txt"], Names(index.Query(Root, ["*rapor*"])));
        Assert.Equal(["derin.bin", "kod.cs"], Names(index.Query(Root, ["*.bin", "*.cs"])));
        Assert.Equal(["ğüşİöç.txt"], Names(index.Query(Root, ["*ĞÜŞ*"])));
        Assert.Equal(["Rapor 2024.TXT", "derin.bin", "ğüşİöç.txt", "Alt"], index.Query(Path.Combine(Root, "Belgeler"), []).Select(Path.GetFileName).OrderBy(n => n!.Contains('.') ? 0 : 1).ThenBy(n => n, StringComparer.Ordinal).ToList());
        Assert.DoesNotContain(index.Query(Root, []), p => p.Contains("node_modules", StringComparison.Ordinal));
        Assert.Equal(6000 + 1, index.FolderSize(Path.Combine(Root, "Belgeler")));
        Assert.Equal(6000 + 1 + 100 + 2, index.FolderSize(Root));
        Assert.Throws<IOException>(() => index.Query(_dir.Root, [])); // not under a root: the searcher walks instead
        Assert.Null(index.FolderSize(_dir.Root));
    }

    [Fact]
    public async Task Saved_index_catches_up_with_changes_made_while_closed()
    {
        MakeTree();
        using (var first = Create())
        {
            await first.StartAsync();
        }
        Assert.True(File.Exists(IndexFile));

        // while the program is closed: a new file, a folder removed, a file grown
        _dir.Write(Path.Combine("kök", "Belgeler", "yeni.txt"), "yeni");
        Directory.Delete(Path.Combine(Root, "Belgeler", "Alt"), recursive: true);
        Directory.CreateDirectory(Path.Combine(Root, "Yeni klasör", "iç"));
        _dir.Write(Path.Combine("kök", "Yeni klasör", "iç", "a.txt"), "a");

        using var second = Create();
        await second.StartAsync();
        var all = Names(second.Query(Root, []));
        Assert.Contains("yeni.txt", all);
        Assert.Contains("a.txt", all);
        Assert.DoesNotContain("derin.bin", all);
        Assert.DoesNotContain("Alt", all);
        Assert.Equal(1000 + 1 + 4, second.FolderSize(Path.Combine(Root, "Belgeler")));
    }

    /// <summary>While closed, a file grows but its folder keeps its time (only the contents changed).</summary>
    private void GrowFileKeepingFolderTime()
    {
        var folder = Path.Combine(Root, "Belgeler");
        var time = Directory.GetLastWriteTimeUtc(folder);
        File.AppendAllText(Path.Combine(folder, "Rapor 2024.TXT"), new string('+', 500));
        Directory.SetLastWriteTimeUtc(folder, time);
    }

    [Fact]
    public async Task Folder_times_alone_miss_contents_changed_while_closed()
    {
        MakeTree();
        using (var first = Create())
        {
            await first.StartAsync();
        }
        GrowFileKeepingFolderTime();
        using var second = Create();
        await second.StartAsync();
        Assert.Equal("times", second.StartMethods[Root]);
        Assert.Equal(1000 + 1 + 5000, second.FolderSize(Path.Combine(Root, "Belgeler"))); // the old size
    }

    [Fact]
    public async Task Full_check_reads_every_folder_when_due()
    {
        MakeTree();
        using (var first = Create())
        {
            first.FullCheckInterval = TimeSpan.FromDays(1);
            await first.StartAsync();
            Assert.NotNull(first.LastFullCheck); // the first build reads everything
        }
        GrowFileKeepingFolderTime();
        using (var notDue = Create())
        {
            notDue.FullCheckInterval = TimeSpan.FromDays(1);
            await notDue.StartAsync();
            Assert.Equal("times", notDue.StartMethods[Root]);
        }
        using var due = Create();
        due.FullCheckInterval = TimeSpan.FromMilliseconds(1);
        await due.StartAsync();
        Assert.Equal("full", due.StartMethods[Root]);
        Assert.Equal(1500 + 1 + 5000, due.FolderSize(Path.Combine(Root, "Belgeler")));
    }

    [Fact]
    public async Task Change_journal_finds_contents_changed_while_closed()
    {
        if (!OperatingSystem.IsWindows() || UsnJournal.VolumeOf(Root) is not { } volume || UsnJournal.Current(volume) is null)
        {
            return; // no NTFS journal here
        }
        MakeTree();
        using (var first = Create())
        {
            first.UseChangeJournal = true;
            await first.StartAsync();
        }
        Assert.True(File.Exists(IndexFile + ".state"));
        GrowFileKeepingFolderTime();
        _dir.Write(Path.Combine("kök", "proje", "yeni.cs"), "y");
        Directory.Delete(Path.Combine(Root, "Belgeler", "Alt"), recursive: true);

        using var second = Create();
        second.UseChangeJournal = true;
        await second.StartAsync();
        Assert.Equal("journal", second.StartMethods[Root]);
        Assert.Equal(1500 + 1, second.FolderSize(Path.Combine(Root, "Belgeler")));
        var all = Names(second.Query(Root, []));
        Assert.Contains("yeni.cs", all);
        Assert.DoesNotContain("derin.bin", all);

        // a journal place that is not valid any more (another journal): the folder times are compared
        File.WriteAllText(IndexFile + ".state", """{"Journals":{"X":[1,2]}}""".Replace("X", volume.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal));
        using var third = Create();
        third.UseChangeJournal = true;
        await third.StartAsync();
        Assert.Equal("times", third.StartMethods[Root]);
    }

    [Fact]
    public async Task Exit_leaves_unread_changes_to_the_next_start()
    {
        MakeTree();
        var limit = LocalFileIndex.ExitFlushLimit;
        try
        {
            LocalFileIndex.ExitFlushLimit = TimeSpan.Zero; // no time to read on exit
            using (var first = new LocalFileIndex([Root], IndexFile, ["node_modules"]) { WatchDelay = TimeSpan.FromHours(1) })
            {
                await first.StartAsync();
                // NTFS writes folder times from a coarse clock (~15 ms): a folder made in the same tick as the start read
                // its parent leaves the parent's time as it was, and the next start's time comparison would not see it
                await Task.Delay(50);
                Directory.CreateDirectory(Path.Combine(Root, "Yeni ağaç", "a", "b"));
                _dir.Write(Path.Combine("kök", "Yeni ağaç", "a", "b", "son.txt"), "s");
                await WaitAsync(() => first.PendingCount > 0); // reported, not read (the timer waits an hour)
                Assert.Empty(first.Query(Root, ["son.txt"]));
            }
            using var second = Create();
            await second.StartAsync();
            Assert.Single(second.Query(Root, ["son.txt"]));
        }
        finally
        {
            LocalFileIndex.ExitFlushLimit = limit;
        }
    }

    [Fact]
    public async Task A_folder_read_again_unchanged_does_not_make_the_index_be_saved_again()
    {
        // memory audit, 4 December 2026: every folder read marked the index changed, so it was written every 5 minutes
        MakeTree();
        using (var first = Create())
        {
            await first.StartAsync();
        }
        using var index = Create();
        index.WatchDelay = TimeSpan.FromHours(1); // only the reads asked for here
        await index.StartAsync();
        index.Save();
        Assert.False(index.IsDirty);

        var report = Path.Combine(Root, "rapor.txt");
        index.Touched(report);
        Assert.True(index.Flush(CancellationToken.None));
        Assert.False(index.IsDirty);

        File.AppendAllText(report, "more");
        index.Touched(report);
        Assert.True(index.Flush(CancellationToken.None));
        Assert.True(index.IsDirty);
    }

    [Fact]
    public async Task A_file_written_to_updates_only_itself_and_overflows_are_spaced()
    {
        // memory audit, 4 December 2026: a changed file listed its whole folder again; overflows checked the root each time
        MakeTree();
        // no watcher: it would report sessiz.txt's creation itself, and the flush below would read the folder for that
        using var index = new LocalFileIndex([Root], IndexFile, ["node_modules"]) { WatchDelay = TimeSpan.FromHours(1), UsesWatchers = false };
        await index.StartAsync();
        index.Save();

        var report = Path.Combine(Root, "rapor.txt");
        _dir.Write(Path.Combine("kök", "sessiz.txt"), "not reported");
        File.AppendAllText(report, "more");
        index.ContentChanged(report);
        Assert.True(index.Flush(CancellationToken.None));
        Assert.True(index.IsDirty); // its size changed
        Assert.DoesNotContain("sessiz.txt", Names(index.Query(Root, ["*.txt"]))); // the folder was not read again

        // a path the index does not know as a file: its folder is read
        var fresh = Path.Combine(Root, "yeni.txt");
        File.WriteAllText(fresh, "n");
        index.ContentChanged(fresh);
        Assert.True(index.Flush(CancellationToken.None));
        Assert.Contains("yeni.txt", Names(index.Query(Root, ["*.txt"])));
        Assert.Contains("sessiz.txt", Names(index.Query(Root, ["*.txt"])));

        // a second overflow within the interval waits for it
        index.OverflowInterval = TimeSpan.FromHours(1);
        index.Overflowed(Root);
        Assert.True(index.Flush(CancellationToken.None));
        index.Overflowed(Root);
        Assert.False(index.Flush(CancellationToken.None));
        Assert.Equal(1, index.PendingCount);
    }

    [Fact]
    public async Task Removed_entries_are_dropped_from_the_store_and_searches_keep_to_their_folder()
    {
        // memory audit, 4 December 2026: removed entries were only counted
        MakeTree();
        var junk = Path.Combine(Root, "çıktı");
        for (var i = 0; i < 300; i++)
        {
            _dir.Write(Path.Combine("kök", "çıktı", $"f{i}.o"), "o");
        }
        using var index = Create();
        index.WatchDelay = TimeSpan.FromHours(1);
        await index.StartAsync();
        Assert.Equal(300, index.Query(junk, ["*.o"]).Count);

        Directory.Delete(junk, recursive: true);
        index.Touched(junk);
        Assert.True(index.Flush(CancellationToken.None));
        Assert.True(index.Dead > 300);
        Assert.True(index.Compact(minimum: 1));
        Assert.Equal(0, index.Dead);

        Assert.Equal(["Rapor 2024.TXT", "derin.bin", "rapor.txt", "ğüşİöç.txt"],
            Names(index.Query(Root, ["*.txt", "*.bin"])));
        Assert.Equal(["Rapor 2024.TXT", "derin.bin", "ğüşİöç.txt"], Names(index.Query(Path.Combine(Root, "Belgeler"), ["*.txt", "*.bin"])));
        Assert.Empty(index.Query(Root, ["*.o"]));

        // it still follows changes after the store was made again
        _dir.Write(Path.Combine("kök", "Belgeler", "yeni.txt"), "n");
        index.Touched(Path.Combine(Root, "Belgeler", "yeni.txt"));
        Assert.True(index.Flush(CancellationToken.None));
        Assert.Contains("yeni.txt", Names(index.Query(Root, ["*.txt"])));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        Assert.Throws<OperationCanceledException>(() => index.Query(Root, [], cancelled.Token));
    }

    [Fact]
    public async Task Quick_open_finds_the_best_names_of_the_whole_index()
    {
        MakeTree();
        using var index = Create();
        Assert.Empty(index.FindFuzzy("rapor", 10)); // not ready
        await index.StartAsync();

        var found = index.FindFuzzy("rapor", 10);
        Assert.Equal(["rapor.txt", "Rapor 2024.TXT"], found.Select(f => Path.GetFileName(f.Path)));
        Assert.All(found, f => Assert.False(f.IsDirectory));

        Assert.Equal("kod.cs", Path.GetFileName(index.FindFuzzy("kdcs", 10).Single().Path)); // letters in order
        var folder = index.FindFuzzy("belge", 10).Single();
        Assert.True(folder.IsDirectory);
        Assert.Equal(Path.Combine(Root, "Belgeler"), folder.Path);

        Assert.Equal(["Rapor 2024.TXT"], index.FindFuzzy("belg/rapor", 10).Select(f => Path.GetFileName(f.Path))); // a folder part
        Assert.Single(index.FindFuzzy("rapor", 1));
        Assert.Empty(index.FindFuzzy("zzz", 10));
    }

    [Fact]
    public void The_index_leaves_its_own_folder_out()
    {
        // saving the index is no change of the index (its file lies under the home folder it indexes)
        Directory.CreateDirectory(Root);
        using var index = new LocalFileIndex([_dir.Root], IndexFile);
        index.Touched(IndexFile);
        Assert.Equal(0, index.PendingCount);
    }

    [Fact]
    public async Task Follows_changes_while_running()
    {
        MakeTree();
        using var index = Create();
        await index.StartAsync();

        _dir.Write(Path.Combine("kök", "Belgeler", "canlı.txt"), "canlı");
        await WaitAsync(() => Names(index.Query(Root, ["*canlı*"])).Count == 1);

        Directory.CreateDirectory(Path.Combine(Root, "Belgeler", "Yeni", "Daha"));
        _dir.Write(Path.Combine("kök", "Belgeler", "Yeni", "Daha", "iç.txt"), "i");
        await WaitAsync(() => index.Query(Root, ["iç.txt"]).Count == 1);

        // the watcher's last reports may still be read: Windows refuses to move a folder that is being listed, so again
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(Path.Combine(Root, "Belgeler", "Yeni"), Path.Combine(Root, "Belgeler", "Taşındı"));
                break;
            }
            catch (IOException) when (attempt < 40)
            {
                await Task.Delay(50);
            }
        }
        await WaitAsync(() => index.Query(Root, ["iç.txt"]).SingleOrDefault()?.Contains("Taşındı", StringComparison.Ordinal) == true);

        File.Delete(Path.Combine(Root, "Belgeler", "canlı.txt"));
        await WaitAsync(() => index.Query(Root, ["*canlı*"]).Count == 0);
    }

    [Fact]
    public async Task File_search_uses_it_and_finds_what_a_walk_finds()
    {
        MakeTree();
        using var index = Create();
        await index.StartAsync();
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        FileIndexes.Override = index;
        try
        {
            foreach (var mask in new[] { "*.txt", "rapor", "*.bin *.cs", "*" })
            {
                async Task<List<string>> Run(bool useIndex)
                {
                    var searcher = new FileSearcher(registry, new SearchOptions { SearchIn = Root, NameMask = mask, UseIndex = useIndex, Kind = SearchItemKind.Both });
                    var found = new List<string>();
                    await searcher.RunAsync(e => { lock (found) { found.Add(e.Path.Path); } }, CancellationToken.None);
                    if (useIndex)
                    {
                        Assert.Equal(index.Name, searcher.Progress.IndexUsed);
                    }
                    return found.Where(p => !p.Contains("node_modules", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
                }
                Assert.Equal(await Run(false), await Run(true));
            }
        }
        finally
        {
            FileIndexes.Override = null;
        }
    }

    [Theory]
    [InlineData("*.pdf", "Rapor.PDF", true)]
    [InlineData("*.pdf", "rapor.pdf.bak", false)]
    [InlineData("rapor*", "Rapor 2024.txt", true)]
    [InlineData("*rapor*", "yillik-RAPOR.docx", true)]
    [InlineData("a*b*c", "aXbYc", true)]
    [InlineData("a*b*c", "aXcYb", false)]
    [InlineData("ab*ba", "aba", false)]
    [InlineData("kod.cs", "KOD.CS", true)]
    [InlineData("r?por.txt", "rapor.txt", true)]
    [InlineData("*ğüş*", "ĞÜŞiöç.txt", true)]
    public void Name_matcher_like_the_wildcards(string pattern, string name, bool expected)
    {
        Assert.Equal(expected, LocalFileIndex.NameMatcher(pattern)(name));
        Assert.Equal(expected, LocalFileIndex.PatternRegex(pattern).IsMatch(name)); // the same as the regex it replaces
    }

    [Fact]
    public async Task Names_of_every_kind_survive_saving_and_loading()
    {
        // the names are kept as UTF-8 in pages: letters of several bytes, a surrogate pair, a name longer than the
        // stack buffer of an added name (more than 512 bytes); Linux file systems take at most 255 bytes in a name, so
        // there the longest names they allow
        var linux = OperatingSystem.IsLinux();
        var longName = new string('ş', linux ? 125 : 200) + ".txt"; // 254 / 404 bytes ...
        var longer = new string('文', linux ? 84 : 180) + ".md"; // ... and 255 / 543
        _dir.Write(Path.Combine("kök", "文件", "报告.txt"), "zh");
        _dir.Write(Path.Combine("kök", "文件", "😀 gülen.txt"), "emoji");
        _dir.Write(Path.Combine("kök", "文件", longName), "l");
        _dir.Write(Path.Combine("kök", "文件", longer), "m");
        _dir.Write(Path.Combine("kök", "Büyük Harf", "a.bin"), new string('a', 70));
        using (var first = Create())
        {
            await first.StartAsync();
            Assert.Equal([longName, "报告.txt", "😀 gülen.txt"], Names(first.Query(Root, ["*.txt"])));
        }
        using var second = Create();
        await second.StartAsync();
        Assert.Equal([longName, "报告.txt", "😀 gülen.txt"], Names(second.Query(Root, ["*.txt"])));
        Assert.Equal([longer], Names(second.Query(Root, ["*文文*"])));
        Assert.Equal(["😀 gülen.txt"], Names(second.Query(Root, ["*GÜLEN*"])));
        Assert.Equal(2 + 5 + 1 + 1, second.FolderSize(Path.Combine(Root, "文件")));
        if (!OperatingSystem.IsLinux())
        {
            Assert.Equal(70, second.FolderSize(Path.Combine(Root, "BÜYÜK HARF"))); // found name by name, any case
        }
    }

    [Fact]
    public async Task A_root_no_longer_chosen_is_dropped_when_loading()
    {
        MakeTree();
        _dir.Write(Path.Combine("öteki", "b.txt"), "b");
        var other = Path.Combine(_dir.Root, "öteki");
        using (var both = new LocalFileIndex([Root, other], IndexFile, ["node_modules"]))
        {
            await both.StartAsync();
            Assert.Equal(6, both.Files);
        }
        using var one = new LocalFileIndex([other], IndexFile);
        await one.StartAsync();
        Assert.Equal(1, one.Files);
        Assert.Equal(0, one.Folders);
        Assert.Equal(["b.txt"], Names(one.Query(other, [])));
        Assert.Throws<IOException>(() => one.Query(Root, []));
    }
}
