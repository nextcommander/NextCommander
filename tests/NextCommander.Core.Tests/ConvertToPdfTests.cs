using System.Text;
using NextCommander.Core.Documents;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Convert to PDF (user's request, 20 December 2026): soffice's arguments, the PDFs' names, taken names, batches, time limits.</summary>
[Collection("Documents")] // LibreOffice.ProgramOverride is shared with DocumentPreviewTests (the real conversion ran their fake soffice)
public sealed class ConvertToPdfTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-topdf-" + Guid.NewGuid().ToString("N"));
    private readonly LocalFileSystemProvider _local = new();

    public ConvertToPdfTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string P(params string[] parts) => Path.Combine([_root, .. parts]);

    private VfsEntry Local(string name, string text = "document")
    {
        var path = P(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return new VfsEntry { Name = Path.GetFileName(path), Path = VfsPath.Local(path), Size = text.Length };
    }

    /// <summary>A soffice that writes "PDF of &lt;contents&gt;" for each input; "bad" files give none, "slow" ones time out a call.</summary>
    private sealed class FakeOffice : IOfficeRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public List<TimeSpan> Timeouts { get; } = [];

        public Task<OfficeRun> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Calls.Add(arguments);
            Timeouts.Add(timeout);
            var outdir = arguments[arguments.ToList().IndexOf("--outdir") + 1];
            var inputs = arguments.Skip(arguments.ToList().IndexOf("--outdir") + 2).ToList();
            if (inputs.Any(i => Path.GetFileName(i).StartsWith("slow", StringComparison.Ordinal)))
            {
                foreach (var input in inputs.Where(i => !Path.GetFileName(i).StartsWith("slow", StringComparison.Ordinal)).Take(1))
                {
                    Write(input, outdir);
                }
                return Task.FromResult(new OfficeRun(-1, string.Empty, TimedOut: true));
            }
            foreach (var input in inputs.Where(i => !Path.GetFileName(i).StartsWith("bad", StringComparison.Ordinal)))
            {
                Write(input, outdir);
            }
            return Task.FromResult(new OfficeRun(0, inputs.Any(i => Path.GetFileName(i).StartsWith("bad", StringComparison.Ordinal)) ? "Error: source file could not be loaded\n" : string.Empty, false));
        }

        private static void Write(string input, string outdir) =>
            File.WriteAllText(Path.Combine(outdir, Path.GetFileNameWithoutExtension(input) + ".pdf"), "PDF of " + File.ReadAllText(input));
    }

    private sealed class FolderTrash(string folder) : ITrashService
    {
        public List<string> Moved { get; } = [];

        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Guid.NewGuid().ToString("N")));
            Moved.Add(nativePath);
            return Task.CompletedTask;
        }
    }

    private ConvertToPdfJob Job(IReadOnlyList<VfsEntry> sources, VfsPath? folder, PdfExisting existing, FakeOffice office,
        IFileSystemProvider? other = null, ITrashService? trash = null, int batch = PdfConversion.BatchSize) =>
        new(sources, folder, existing, p => p.IsLocal ? _local : other!, "soffice", trash)
        {
            Runner = office, ProfileFolder = P("profile"), BatchSize = batch, TimeoutPerFile = TimeSpan.FromSeconds(3),
        };

    [Fact]
    public void Knows_the_documents_and_the_names_of_their_pdfs()
    {
        Assert.True(PdfConversion.CanConvert("Report.DOCX"));
        Assert.True(PdfConversion.CanConvert("notes.txt"));
        Assert.True(PdfConversion.CanConvert("old.xls"));
        Assert.True(PdfConversion.CanConvert("slides.odp"));
        Assert.False(PdfConversion.CanConvert("file.pdf"));
        Assert.False(PdfConversion.CanConvert("picture.jpg"));
        Assert.False(PdfConversion.CanConvert("README"));
        Assert.Equal("a.b.pdf", PdfConversion.OutputName("a.b.docx"));
    }

    [Fact]
    public void The_command_line_has_its_own_profile_and_the_output_folder()
    {
        var profile = P("profile");
        var arguments = PdfConversion.Arguments(profile, P("out"), [P("a.docx"), P("b.xlsx")]);
        Assert.StartsWith("-env:UserInstallation=file://", arguments[0], StringComparison.Ordinal);
        Assert.EndsWith("/", arguments[0], StringComparison.Ordinal);
        Assert.Contains("--headless", arguments);
        Assert.Equal(["--convert-to", "pdf", "--outdir", P("out"), P("a.docx"), P("b.xlsx")], arguments.Skip(arguments.ToList().IndexOf("--convert-to")));
    }

    [Fact]
    public void Batches_keep_pdf_names_apart_and_their_size()
    {
        var batches = PdfConversion.Batches(["a.doc", "a.docx", "b.odt", "c.rtf", "A.txt"], n => n, size: 2);
        Assert.Equal([["a.doc", "b.odt"], ["a.docx", "c.rtf"], ["A.txt"]], batches.Select(b => b.ToList()).ToList());
    }

    [Fact]
    public void A_failure_says_why()
    {
        Assert.Equal("LibreOffice did not convert the file in time.", PdfConversion.FailureText(new OfficeRun(-1, string.Empty, true)));
        Assert.Equal("LibreOffice could not convert the file: Error: source file could not be loaded",
            PdfConversion.FailureText(new OfficeRun(1, "convert /x/a.doc -> /y/a.pdf\nError: source file could not be loaded\n", false)));
        Assert.Equal("LibreOffice could not convert the file.", PdfConversion.FailureText(new OfficeRun(1, string.Empty, false)));
    }

    [Fact]
    public async Task Converts_into_a_folder_in_one_call_with_a_time_for_each_file()
    {
        var office = new FakeOffice();
        var job = Job([Local("a.docx", "A"), Local("b.xlsx", "B"), Local("c.txt", "C")], VfsPath.Local(P("out")), PdfExisting.NewName, office);
        Directory.CreateDirectory(P("out"));
        await job.RunAsync();

        Assert.Equal(JobState.Completed, job.State);
        Assert.Single(office.Calls);
        Assert.Equal(TimeSpan.FromSeconds(9), office.Timeouts[0]);
        Assert.Equal("PDF of A", File.ReadAllText(P("out", "a.pdf")));
        Assert.Equal("PDF of C", File.ReadAllText(P("out", "c.pdf")));
        Assert.Equal([P("out", "a.pdf"), P("out", "b.pdf"), P("out", "c.pdf")], ((IFileMakingJob)job).Made);
        Assert.Equal(3, job.Progress.Snapshot().DoneFiles);
    }

    [Fact]
    public async Task Beside_each_file_with_skip_overwrite_and_new_names()
    {
        var a = Local(Path.Combine("one", "a.docx"), "A");
        var b = Local(Path.Combine("two", "b.odt"), "B");
        File.WriteAllText(P("one", "a.pdf"), "old A");
        File.WriteAllText(P("two", "b.pdf"), "old B");

        var skip = Job([a, b], null, PdfExisting.Skip, new FakeOffice());
        await skip.RunAsync();
        Assert.Equal(2, skip.Skipped.Count);
        Assert.Empty(skip.MadePaths);
        Assert.Equal("old A", File.ReadAllText(P("one", "a.pdf")));

        var renamed = Job([a, b], null, PdfExisting.NewName, new FakeOffice());
        await renamed.RunAsync();
        Assert.Equal("PDF of A", File.ReadAllText(P("one", "a (2).pdf")));
        Assert.Equal("PDF of B", File.ReadAllText(P("two", "b (2).pdf")));

        var trash = new FolderTrash(P("trash"));
        var over = Job([a], null, PdfExisting.Overwrite, new FakeOffice(), trash: trash);
        await over.RunAsync();
        Assert.Equal("PDF of A", File.ReadAllText(P("one", "a.pdf")));
        Assert.Equal([P("one", "a.pdf")], trash.Moved); // the old PDF went to the Recycle Bin first
        Assert.Equal([P("one", "a.pdf")], ((IFileMakingJob)over).TrashedOriginals);
        Assert.NotNull(over.TrashedSince);
    }

    [Fact]
    public async Task Two_documents_of_one_name_get_two_pdfs()
    {
        Directory.CreateDirectory(P("out"));
        var office = new FakeOffice();
        var job = Job([Local("a.doc", "1"), Local("a.docx", "2")], VfsPath.Local(P("out")), PdfExisting.Overwrite, office);
        await job.RunAsync();
        Assert.Equal(2, office.Calls.Count); // a call each: soffice would write a.pdf twice
        Assert.Equal("PDF of 1", File.ReadAllText(P("out", "a.pdf")));
        Assert.Equal("PDF of 2", File.ReadAllText(P("out", "a (2).pdf")));
    }

    [Fact]
    public async Task A_file_that_fails_is_tried_alone_then_reported()
    {
        Directory.CreateDirectory(P("out"));
        var office = new FakeOffice();
        var job = Job([Local("a.docx"), Local("bad.docx"), Local("c.docx")], VfsPath.Local(P("out")), PdfExisting.NewName, office);
        await job.RunAsync();
        Assert.Equal(2, office.Calls.Count); // the batch, then bad.docx alone
        Assert.Equal(JobState.CompletedWithErrors, job.State);
        var error = Assert.Single(job.Errors);
        Assert.Contains("bad.docx", error.Item, StringComparison.Ordinal);
        Assert.Contains("source file could not be loaded", error.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(P("out", "a.pdf")));
        Assert.True(File.Exists(P("out", "c.pdf")));
    }

    [Fact]
    public async Task A_call_that_runs_out_of_time_tries_the_rest_alone()
    {
        Directory.CreateDirectory(P("out"));
        var office = new FakeOffice();
        var job = Job([Local("a.docx"), Local("slow.docx"), Local("c.docx")], VfsPath.Local(P("out")), PdfExisting.NewName, office);
        await job.RunAsync();
        Assert.Equal([TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)], office.Timeouts);
        var error = Assert.Single(job.Errors);
        Assert.Equal("LibreOffice did not convert the file in time.", error.Message);
        Assert.True(File.Exists(P("out", "a.pdf")));
        Assert.True(File.Exists(P("out", "c.pdf")));
    }

    [Fact]
    public async Task Documents_of_another_place_are_copied_and_the_pdfs_written_back()
    {
        var memory = new MemoryProvider();
        memory.Files["/docs/a.docx"] = Encoding.UTF8.GetBytes("remote A");
        memory.Files["/docs/a.pdf"] = Encoding.UTF8.GetBytes("old");
        var source = new VfsEntry { Name = "a.docx", Path = VfsPath.Parse("mem://host/docs/a.docx"), Size = 8 };
        var office = new FakeOffice();
        var job = Job([source], null, PdfExisting.NewName, office, memory);
        await job.RunAsync();

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal("PDF of remote A", Encoding.UTF8.GetString(memory.Files["/docs/a (2).pdf"]));
        Assert.Equal("mem://host/docs/a (2).pdf", Assert.Single(job.MadePaths).ToString());
        Assert.Empty(((IFileMakingJob)job).Made); // only local files in the old list
        var input = office.Calls[0][^1];
        Assert.False(File.Exists(input)); // the copy is gone with the work folder
    }

    /// <summary>A place that is not this computer: files in a dictionary by path.</summary>
    private sealed class MemoryProvider : IFileSystemProvider
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public string Scheme => "mem";

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read | ProviderCapabilities.Write;

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult(Files.TryGetValue(path.Path, out var data) ? new VfsEntry { Name = path.Name, Path = path, Size = data.Length } : null);

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => Task.FromResult<Stream>(new MemoryStream(Files[path.Path]));

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new Written(bytes => Files[path.Path] = bytes));

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken)
        {
            Files.Remove(path.Path);
            return Task.CompletedTask;
        }

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => Task.CompletedTask;

        private sealed class Written(Action<byte[]> done) : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    done(ToArray());
                }
                base.Dispose(disposing);
            }
        }
    }

    [Fact]
    public async Task Converts_a_real_document_when_libreoffice_is_installed()
    {
        Assert.SkipWhen(LibreOffice.Program is null, "LibreOffice is not installed.");
        Directory.CreateDirectory(P("out"));
        var job = new ConvertToPdfJob([Local("hello.txt", "Hello from NextCommander"), Local("table.csv", "a,b\n1,2\n")], VfsPath.Local(P("out")),
            PdfExisting.NewName, _ => _local, LibreOffice.Program!, null) { ProfileFolder = P("profile") };
        await job.RunAsync();
        Assert.Equal(JobState.Completed, job.State);
        foreach (var name in new[] { "hello.pdf", "table.pdf" })
        {
            var bytes = File.ReadAllBytes(P("out", name));
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        }
    }
}
