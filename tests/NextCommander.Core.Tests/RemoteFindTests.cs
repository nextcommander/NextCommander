using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using NextCommander.Core.Config;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;
using NextCommander.Vfs.Remote.Rsync;

namespace NextCommander.Core.Tests;

/// <summary>Find files run by an SSH server: the find command, its output, the search through it (a local shell as the server).</summary>
public sealed class RemoteFindTests : IDisposable
{
    private static readonly DateTime s_now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Local);

    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    // ---------------------------------------------------------------- the command

    [Fact]
    public void A_plain_name_search_with_gnu_find_prints_with_printf()
    {
        var plan = RemoteFind.Plan("/srv/data/", new SearchOptions { NameMask = "*.cs *.xaml | obj\\ bin\\", MaxDepth = 2 }, RemoteFindTools.Gnu, s_now);

        Assert.Equal(
            "find '/srv/data' -mindepth 1 -maxdepth 3 \\( -type d \\( -iname 'obj' -o -iname 'bin' \\) -prune \\) -o " +
            "\\( \\( -iname '*.cs' -o -iname '*.xaml' \\) -printf '%Y/%y/%s/%T@/%p\\0' \\)",
            plan.Command);
        Assert.False(plan.ContentOnServer);
    }

    [Fact]
    public void Every_typed_word_is_single_quoted()
    {
        var plan = RemoteFind.Plan("/home/o'neil/my docs; rm -rf ~", new SearchOptions
        {
            NameMask = "\"it's $(x).txt\"",
            ContainingText = "a'b `c` $HOME",
            OfficeDocuments = false,
        }, RemoteFindTools.Gnu, s_now);

        Assert.StartsWith("find '/home/o'\\''neil/my docs; rm -rf ~' -mindepth 1 ", plan.Command);
        Assert.Contains("-iname 'it'\\''s $(x).txt'", plan.Command);
        Assert.Contains("-exec sh -c 'grep \"$@\" >&2' sh -s -F -i -H -Z -n -m 1 -e 'a'\\''b `c` $HOME' {} \\;", plan.Command);
        Assert.True(plan.ContentOnServer);
    }

    [Fact]
    public void Size_dates_kind_links_and_hidden_folders_narrow_the_search()
    {
        var plan = RemoteFind.Plan("/", new SearchOptions
        {
            MinSize = 1024,
            MaxSize = 2048,
            ModifiedAfter = s_now.AddDays(-2),
            ModifiedBefore = s_now.AddDays(-1.5),
            Kind = SearchItemKind.Files,
            FollowLinks = true,
            SkipHiddenDirectories = true,
        }, RemoteFindTools.Gnu, s_now);

        Assert.StartsWith("find -L '/' -mindepth 1 \\( ", plan.Command);
        Assert.Contains("\\( ! -type d -o ! -name '.*' -o -prune \\)", plan.Command);
        Assert.Contains("! -type d", plan.Command);
        Assert.Contains("\\( -type d -o -type l -o -size +1023c -size -2049c \\)", plan.Command);
        // a day to spare each way: 2 days + 1 day = 4320 minutes, 1.5 days - 1 day = 720 minutes
        Assert.Contains("\\( -type l -o -mmin -4321 -mmin +719 \\)", plan.Command);
    }

    [Fact]
    public void Masks_find_cannot_match_as_the_program_does_are_left_to_the_check_here()
    {
        Assert.DoesNotContain("-iname", RemoteFind.Plan("/x", new SearchOptions { NameMask = "*.*" }, RemoteFindTools.Gnu, s_now).Command);
        Assert.DoesNotContain("-iname", RemoteFind.Plan("/x", new SearchOptions { NameMask = "[ab]*.txt" }, RemoteFindTools.Gnu, s_now).Command);
        Assert.DoesNotContain("-iname", RemoteFind.Plan("/x", new SearchOptions { NameMask = "çiçek*" }, RemoteFindTools.Gnu, s_now).Command);
        Assert.DoesNotContain("-iname", RemoteFind.Plan("/x", new SearchOptions { NameMask = "^a.*", NameIsRegex = true }, RemoteFindTools.Gnu, s_now).Command);
        Assert.DoesNotContain("-iname", RemoteFind.Plan("/x", new SearchOptions { NameMask = "src\\ *.cs" }, RemoteFindTools.Gnu, s_now).Command);
    }

    [Fact]
    public void Content_options_become_grep_flags()
    {
        var regex = RemoteFind.Plan("/x", new SearchOptions
        {
            ContainingText = "id\\d+\\b",
            ContentIsRegex = true,
            CaseSensitive = true,
            WholeWords = true,
            SkipBinary = true,
            OfficeDocuments = false,
        }, RemoteFindTools.Gnu, s_now);
        Assert.Contains("-exec sh -c 'grep \"$@\" >&2' sh -s -E -w -I -H -Z -n -m 1 -e 'id[0-9]+\\b' {} \\;", regex.Command);

        var not = RemoteFind.Plan("/x", new SearchOptions { ContainingText = "TODO", NotContaining = true, OfficeDocuments = false }, RemoteFindTools.Gnu, s_now);
        Assert.Contains("-exec sh -c 'grep \"$@\"; [ $? -eq 1 ]' sh -q -s -F -i -e 'TODO' {} \\;", not.Command);

        var office = RemoteFind.Plan("/x", new SearchOptions { ContainingText = "TODO" }, RemoteFindTools.Gnu, s_now);
        Assert.Contains("\\( -iname '*.docm' -o ", office.Command);
        Assert.Contains(" -o -exec sh -c 'grep ", office.Command);
        Assert.Contains("docx", office.LocalContentExtensions);
    }

    [Theory]
    [InlineData("a(?=b)")] // lookahead
    [InlineData("a+?")] // lazy
    [InlineData("[\\d]")] // escape in brackets
    [InlineData("\\p{L}")]
    public void Text_grep_cannot_search_as_the_program_does_is_read_here(string pattern)
    {
        var plan = RemoteFind.Plan("/x", new SearchOptions { ContainingText = pattern, ContentIsRegex = true }, RemoteFindTools.Gnu, s_now);

        Assert.False(plan.ContentOnServer);
        Assert.DoesNotContain("grep", plan.Command);
        Assert.Contains("! -type d", plan.Command); // still only files
    }

    [Fact]
    public void Regular_expressions_are_translated_for_grep()
    {
        Assert.Equal("[0-9]{3}-[^0-9]", RemoteFind.ServerRegex("\\d{3}-\\D", gnuGrep: false));
        Assert.Equal("\\bfoo\\s", RemoteFind.ServerRegex("\\bfoo\\s", gnuGrep: true));
        Assert.Null(RemoteFind.ServerRegex("\\bfoo", gnuGrep: false));
        Assert.Equal("a\\.b[]x]", RemoteFind.ServerRegex("a\\.b[]x]", gnuGrep: false));
        Assert.Null(RemoteFind.ServerRegex("[abc", gnuGrep: true));
    }

    [Fact]
    public void Skip_binary_without_grep_I_or_with_not_containing_is_read_here()
    {
        Assert.False(RemoteFind.Plan("/x", new SearchOptions { ContainingText = "a", SkipBinary = true }, RemoteFindTools.Portable, s_now).ContentOnServer);
        Assert.False(RemoteFind.Plan("/x", new SearchOptions { ContainingText = "a", SkipBinary = true, NotContaining = true }, RemoteFindTools.Gnu, s_now).ContentOnServer);
        Assert.False(RemoteFind.Plan("/x", new SearchOptions { ContainingText = "a" }, RemoteFindTools.Gnu with { HasGrep = false }, s_now).ContentOnServer);
    }

    [Fact]
    public void Without_printf_each_item_is_described_by_stat()
    {
        var plan = RemoteFind.Plan("/x", new SearchOptions(), RemoteFindTools.Portable, s_now);

        Assert.DoesNotContain("-printf", plan.Command);
        Assert.Contains("-exec sh -c 'for f; do", plan.Command);
        Assert.EndsWith(" sh {} +", plan.Command);
    }

    [Fact]
    public void The_probe_tells_what_the_server_has()
    {
        Assert.Equal(RemoteFindTools.Gnu, RemoteFind.ParseProbe("find\ngnufind\ngrep\ngrepbinary\ngnugrep\n"));
        Assert.Equal(new RemoteFindTools(true, false, true, true, false), RemoteFind.ParseProbe("find\r\ngrep\r\ngrepbinary\r\n"));
        Assert.False(RemoteFind.ParseProbe("").HasFind);
    }

    // ---------------------------------------------------------------- the output

    [Fact]
    public void Gnu_records_are_read_with_odd_names()
    {
        var file = RemoteFind.ParseRecord("f/f/1234/1700000000.2500000000//home/a b/it's\nnew.txt", gnu: true)!.Value;
        Assert.Equal("/home/a b/it's\nnew.txt", file.Path);
        Assert.False(file.IsDirectory);
        Assert.False(file.IsLink);
        Assert.Equal(1234, file.Size);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_250).LocalDateTime, file.Modified);

        var link = RemoteFind.ParseRecord("d/l/7/1700000000//home/to dir", gnu: true)!.Value;
        Assert.True(link.IsDirectory);
        Assert.True(link.IsLink);
        Assert.Equal(0, link.Size);

        Assert.Null(RemoteFind.ParseRecord("garbage", gnu: true));
        Assert.Null(RemoteFind.ParseRecord("f/f/x/1/a", gnu: true));
    }

    [Fact]
    public void Stat_records_are_read_with_gnu_and_bsd_types()
    {
        var gnu = RemoteFind.ParseRecord("0/12/1700000000/regular file//srv/x/a \"q\".txt", gnu: false)!.Value;
        Assert.Equal("/srv/x/a \"q\".txt", gnu.Path);
        Assert.Equal(12, gnu.Size);
        Assert.False(gnu.IsLink);

        var bsd = RemoteFind.ParseRecord("1/96/1700000000/Symbolic Link//srv/x/link", gnu: false)!.Value;
        Assert.True(bsd.IsDirectory);
        Assert.True(bsd.IsLink);

        var entry = RemoteFind.ToEntry(VfsPath.Create("sftp", "me@host", "/srv"), RemoteFind.ParseRecord("0/1/1/regular file//srv/.hidden", false)!.Value)!;
        Assert.Equal(".hidden", entry.Name);
        Assert.Equal("sftp://me@host/srv/.hidden", entry.Path.ToString());
        Assert.True(entry.IsHidden);
    }

    [Fact]
    public async Task Records_split_across_reads_come_whole()
    {
        var bytes = Encoding.UTF8.GetBytes("f/f/1/1//a/ç x\0f/f/2/2//a/b\nc\0f/f/3/3//cut");
        var records = new List<string>();
        await foreach (var record in RemoteFind.ReadRecordsAsync(new TrickleStream(bytes), CancellationToken.None))
        {
            records.Add(record);
        }

        Assert.Equal(["f/f/1/1//a/ç x", "f/f/2/2//a/b\nc"], records); // the last one has no NUL: cut off
    }

    [Fact]
    public void Permission_denied_lines_are_counted_others_kept()
    {
        var report = RemoteFind.Report("find: '/root': Permission denied\nfind: '/x': Permission denied\nfind: bad option -foo\n");

        Assert.Equal(2, report.Denied);
        Assert.Equal("find: bad option -foo", report.Error);
    }

    // ---------------------------------------------------------------- the search, with this computer's shell as the server

    [Fact]
    public async Task The_server_finds_names_with_spaces_quotes_and_line_breaks()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // the "server" is a POSIX shell
        }
        _dir.Write(Path.Combine("tree", "a b.txt"), "hello world");
        _dir.Write(Path.Combine("tree", "it's.txt"), "nothing here");
        _dir.Write(Path.Combine("tree", "line\nbreak.txt"), "hello again");
        _dir.Write(Path.Combine("tree", "obj", "skip.txt"), "hello");
        _dir.Write(Path.Combine("tree", "sub", "deep.log"), "hello");
        _dir.Write(Path.Combine("tree", "sub", "deeper", "x.txt"), "hello");

        var found = await SearchAsync(new SearchOptions { NameMask = "*.txt | obj\\", ContainingText = "HELLO", MaxDepth = 1 });

        Assert.Equal(["a b.txt", "line\nbreak.txt"], found.Select(e => e.Name).Order(StringComparer.Ordinal));

        var notContaining = await SearchAsync(new SearchOptions { NameMask = "*.txt", ContainingText = "hello", NotContaining = true });
        Assert.Equal(["it's.txt"], notContaining.Select(e => e.Name));

        var all = await SearchAsync(new SearchOptions { NameMask = "*" });
        Assert.Contains(all, e => e.Name == "deeper" && e.IsDirectory);
        Assert.Equal(11, all.Single(e => e.Name == "a b.txt").Size);
    }

    [Fact]
    public async Task Office_documents_are_read_here_and_the_rest_by_grep()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        File.WriteAllBytes(Path.Combine(_dir.Root, "report.docx"), Docx("the needle is here"));
        _dir.Write("plain.txt", "a needle");
        _dir.Write("other.txt", "nothing");

        var provider = new ShellProvider(_dir.Root);
        var found = await SearchAsync(new SearchOptions { ContainingText = "needle" }, provider);

        Assert.Equal(["plain.txt", "report.docx"], found.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["/report.docx"], provider.Read.Select(p => p[_dir.Root.Length..]));
        Assert.Equal(0, provider.Listed);
    }

    [Fact]
    public async Task A_server_without_find_is_walked()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        _dir.Write("a.txt", "x");
        var provider = new ShellProvider(_dir.Root) { Exec = new FakeExec("grep\n") };
        var searcher = new FileSearcher(new ProviderRegistry([provider]), new SearchOptions { SearchIn = provider.Root.ToString(), NameMask = "*.txt" });
        var found = new List<VfsEntry>();

        await searcher.RunAsync(found.Add, CancellationToken.None);

        Assert.Equal(["a.txt"], found.Select(e => e.Name));
        Assert.Equal(1, provider.Listed);
        Assert.Equal("The server has no find command.", searcher.Progress.ServerError);
        Assert.False(provider.CanSearchOnServer(provider.Root)); // not asked again
    }

    [Fact]
    public async Task The_switch_off_walks_the_folders()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        _dir.Write("a.txt", "x");
        var provider = new ShellProvider(_dir.Root);

        var found = await SearchAsync(new SearchOptions { NameMask = "*.txt", SearchOnServer = false }, provider);

        Assert.Equal(["a.txt"], found.Select(e => e.Name));
        Assert.Equal(1, provider.Listed);
        Assert.Equal(0, provider.Exec.Started);
    }

    [Fact]
    public async Task Stopping_the_search_ends_the_command()
    {
        var exec = new FakeExec(RemoteFindTools.Gnu);
        var runner = new RemoteFindRunner();
        using var cts = new CancellationTokenSource();
        var root = VfsPath.Create("fake", "host", "/x");

        var search = Task.Run(async () =>
        {
            await foreach (var _ in runner.SearchAsync(exec, null, root, new SearchOptions(), null, cts.Token))
            {
                await cts.CancelAsync();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => search.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(exec.Process!.Cancelled);
        Assert.True(exec.Process.Disposed);
    }

    [Fact]
    public async Task Real_sftp_server_searches_itself()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_SFTP") is not { Length: > 0 } url)
        {
            return; // no test server configured
        }
        var uri = new Uri(url);
        var userInfo = uri.UserInfo.Split(':', 2);
        var hooks = new RemoteHooks
        {
            GetPassword = (_, retry) => Task.FromResult<string?>(retry ? null : Uri.UnescapeDataString(userInfo[1])),
            ConfirmFingerprint = (_, _, _, _) => Task.FromResult(true),
        };
        await using var sftp = new SftpFileSystemProvider(hooks);
        var authority = Uri.EscapeDataString(Uri.UnescapeDataString(userInfo[0])) + "@" + uri.Host + (uri.IsDefaultPort ? "" : ":" + uri.Port);
        var root = VfsPath.Create("sftp", authority, uri.AbsolutePath.TrimEnd('/') + "/fm-find-" + Guid.NewGuid().ToString("N")[..6]);
        await sftp.CreateDirectoryAsync(root.Combine("sub"), CancellationToken.None);
        try
        {
            await using (var stream = await sftp.OpenWriteAsync(root.Combine("sub").Combine("needle file.txt"), true, CancellationToken.None))
            {
                await stream.WriteAsync("a needle"u8.ToArray());
            }
            var searcher = new FileSearcher(new ProviderRegistry([sftp]), new SearchOptions { SearchIn = root.ToString(), NameMask = "*.txt", ContainingText = "NEEDLE" });
            var found = new List<VfsEntry>();
            await searcher.RunAsync(found.Add, CancellationToken.None);

            Assert.Equal(["needle file.txt"], found.Select(e => e.Name));
            Assert.True(searcher.Progress.ServerSearches == 1, searcher.Progress.ServerError);
        }
        finally
        {
            await sftp.DeleteAsync(root, recursive: true, CancellationToken.None);
        }
    }

    // ---------------------------------------------------------------- helpers

    private static byte[] Docx(string text)
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open(), new UTF8Encoding(false));
            writer.Write($"<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>{text}</w:t></w:r></w:p></w:body></w:document>");
        }
        return stream.ToArray();
    }

    private async Task<List<VfsEntry>> SearchAsync(SearchOptions options, ShellProvider? provider = null)
    {
        provider ??= new ShellProvider(Path.Combine(_dir.Root, "tree"));
        options.SearchIn = provider.Root.ToString();
        var searcher = new FileSearcher(new ProviderRegistry([provider]), options);
        var found = new List<VfsEntry>();
        await searcher.RunAsync(found.Add, CancellationToken.None);
        if (options.SearchOnServer)
        {
            Assert.True(searcher.Progress.ServerSearches == 1, searcher.Progress.ServerError);
        }
        return found;
    }

    /// <summary>A "server" whose files are this computer's, searched by this computer's shell; listing and reading counted.</summary>
    private sealed class ShellProvider(string folder) : IFileSystemProvider, IRemoteSearch
    {
        private readonly RemoteFindRunner _runner = new();

        public VfsPath Root { get; } = VfsPath.Create("shell", "host", folder);

        public IRemoteExecCounting Exec { get; init; } = new ShellExec();

        public int Listed { get; private set; }

        public List<string> Read { get; } = [];

        public string Scheme => "shell";

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read;

        public bool CanSearchOnServer(VfsPath root) => _runner.MayTry(root);

        public IAsyncEnumerable<RemoteSearchMatch> SearchAsync(VfsPath root, SearchOptions options, IProgress<RemoteSearchReport>? progress,
            CancellationToken cancellationToken) => _runner.SearchAsync(Exec, null, root, options, progress, cancellationToken);

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken)
        {
            Listed++;
            return Task.FromResult<IReadOnlyList<VfsEntry>>([.. new DirectoryInfo(directory.Path).EnumerateFileSystemInfos().Select(i => new VfsEntry
            {
                Name = i.Name,
                Path = VfsPath.Create("shell", "host", i.FullName),
                IsDirectory = i is DirectoryInfo,
                Size = i is FileInfo f ? f.Length : 0,
                LastWriteTime = i.LastWriteTime,
            })]);
        }

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) => Task.FromResult<VfsEntry?>(null);

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
        {
            lock (Read)
            {
                Read.Add(path.Path);
            }
            return Task.FromResult<Stream>(new MemoryStream(File.ReadAllBytes(path.Path)));
        }

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private interface IRemoteExecCounting : IRemoteExec
    {
        int Started { get; }
    }

    /// <summary>Commands run by /bin/sh on this computer.</summary>
    private sealed class ShellExec : IRemoteExecCounting
    {
        public int Started { get; private set; }

        public async Task<(int? ExitCode, string Output)> RunAsync(string command, CancellationToken cancellationToken)
        {
            using var process = Process.Start(Info(command))!;
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return (process.ExitCode, output);
        }

        public IRemoteProcess Start(string command)
        {
            Started++;
            return new Running(Process.Start(Info(command))!);
        }

        private static ProcessStartInfo Info(string command)
        {
            var info = new ProcessStartInfo("/bin/sh") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false };
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add(command);
            return info;
        }

        private sealed class Running : IRemoteProcess
        {
            private readonly Process _process;
            private readonly Task<string> _error;

            public Running(Process process)
            {
                _process = process;
                _error = process.StandardError.ReadToEndAsync();
                Completion = WaitAsync();
            }

            private async Task<int?> WaitAsync()
            {
                await _process.WaitForExitAsync();
                await _error;
                return _process.ExitCode;
            }

            public Stream Input => _process.StandardInput.BaseStream;

            public Stream Output => _process.StandardOutput.BaseStream;

            public Task<int?> Completion { get; }

            public string Error => _error.IsCompleted ? _error.Result : string.Empty;

            public void Cancel()
            {
                try
                {
                    _process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
            }

            public async ValueTask DisposeAsync()
            {
                Cancel();
                await _process.WaitForExitAsync();
                _process.Dispose();
            }
        }
    }

    /// <summary>A server answering the probe with fixed lines; its search runs until it is stopped.</summary>
    private sealed class FakeExec : IRemoteExecCounting
    {
        private readonly string _probe;

        public FakeExec(string probe) => _probe = probe;

        public FakeExec(RemoteFindTools tools) => _probe = "find\n" + (tools.GnuFind ? "gnufind\n" : "") + "grep\n";

        public int Started { get; private set; }

        public FakeProcess? Process { get; private set; }

        public Task<(int? ExitCode, string Output)> RunAsync(string command, CancellationToken cancellationToken) =>
            Task.FromResult<(int?, string)>((0, _probe));

        public IRemoteProcess Start(string command)
        {
            Started++;
            return Process = new FakeProcess();
        }
    }

    /// <summary>Gives one record, then nothing until it is stopped (a long search).</summary>
    private sealed class FakeProcess : IRemoteProcess
    {
        private readonly EndlessOutput _output = new();

        public bool Cancelled { get; private set; }

        public bool Disposed { get; private set; }

        public Stream Input => Stream.Null;

        public Stream Output => _output;

        public Task<int?> Completion => _output.Ended.Task.ContinueWith(_ => (int?)null, TaskScheduler.Default);

        public string Error => string.Empty;

        public void Cancel()
        {
            Cancelled = true;
            _output.Ended.TrySetResult();
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }

        private sealed class EndlessOutput : Stream
        {
            private bool _first = true;

            public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (_first)
                {
                    _first = false;
                    var record = "f/f/1/1//x/a.txt\0"u8;
                    record.CopyTo(buffer.Span);
                    return record.Length;
                }
                await Ended.Task; // as SSH.NET's channel stream: the token is not watched, closing the channel ends it
                return 0;
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    /// <summary>Gives its bytes three at a time.</summary>
    private sealed class TrickleStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(3, buffer.Length)], cancellationToken);
    }

    [Fact]
    public void The_lines_gnu_grep_found_come_with_the_report()
    {
        var report = RemoteFind.Report("/srv/a b.txt\u000012:  the TODO line\nfind: '/srv/x': Permission denied\nBinary file /srv/c.bin matches\n");
        Assert.Equal(1, report.Denied);
        Assert.Null(report.Error);
        var hit = Assert.Single(report.Hits!);
        Assert.Equal("/srv/a b.txt", hit.Key);
        Assert.Equal(new ContentHit(12, "the TODO line"), hit.Value);
    }
}
