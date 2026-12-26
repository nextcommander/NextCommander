using NextCommander.Core.Documents;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The PDF tools (user's request, 19 December 2026): page ranges, merge, split, rotate, delete pages.</summary>
public sealed class PdfToolsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string MakePdf(string name, int pages, string prefix)
    {
        var path = Path.Combine(_dir.Root, name);
        File.WriteAllBytes(path, NextCommander.Tests.Shared.TestDocuments.Pdf(pages, text: i => $"{prefix} {i + 1}"));
        return path;
    }

    private static List<string> Texts(string path)
    {
        using var document = PdfDocument.Open(File.ReadAllBytes(path));
        return [.. Enumerable.Range(0, document.PageCount).Select(i => document.PageText(i).Trim())];
    }

    private sealed class FakeTrash : ITrashService
    {
        public List<string> Moved { get; } = [];

        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Moved.Add(nativePath);
            File.Move(nativePath, nativePath + ".trashed");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void Page_ranges_are_read_as_people_write_them()
    {
        Assert.Equal([0, 1, 2, 4, 7, 8, 9], PdfPages.Parse("1-3, 5, 8-", 10, out var error));
        Assert.Null(error);
        Assert.Equal([0, 1, 2, 3], PdfPages.Parse("-4", 10, out _));
        Assert.Equal(10, PdfPages.Parse("", 10, out _).Count);
        Assert.Equal(10, PdfPages.Parse("all", 10, out _).Count);
        Assert.Equal(3, PdfPages.ParseGroups("1-3, 5, 8-", 10, out _).Count);
        Assert.Empty(PdfPages.Parse("11", 10, out error));
        Assert.Contains("outside the pages 1-10", error, StringComparison.Ordinal);
        Assert.Empty(PdfPages.Parse("a-b", 10, out error));
        Assert.Contains("is not a page", error, StringComparison.Ordinal);
        Assert.Empty(PdfPages.Parse("5-3", 10, out error));
        Assert.Equal("2-4", PdfPages.Describe([1, 2, 3]));
        Assert.Null(PdfPages.SyntaxProblem("1-3, 5, 8-"));
        Assert.Null(PdfPages.SyntaxProblem(""));
        Assert.NotNull(PdfPages.SyntaxProblem("x"));
        Assert.NotNull(PdfPages.SyntaxProblem("0"));
        Assert.NotNull(PdfPages.SyntaxProblem("4-2"));
    }

    [Fact]
    public async Task Merges_and_splits()
    {
        var a = MakePdf("a.pdf", 2, "A");
        var b = MakePdf("b.pdf", 3, "B");
        var output = Path.Combine(_dir.Root, "merged.pdf");
        var merge = new PdfJob(PdfOperation.Merge, [a, b], null) { Output = output };
        await merge.RunAsync();
        Assert.Equal(JobState.Completed, merge.State);
        Assert.Equal(["A 1", "A 2", "B 1", "B 2", "B 3"], Texts(output));
        Assert.Equal([output], merge.Created);

        var split = new PdfJob(PdfOperation.Split, [output], null) { Pages = "1-2, 5" };
        await split.RunAsync();
        Assert.Equal(JobState.Completed, split.State);
        Assert.Equal(["A 1", "A 2"], Texts(Path.Combine(_dir.Root, "merged - 1-2.pdf")));
        Assert.Equal(["B 3"], Texts(Path.Combine(_dir.Root, "merged - 5.pdf")));

        var everyPage = new PdfJob(PdfOperation.Split, [b], null);
        await everyPage.RunAsync();
        Assert.Equal(3, everyPage.Created.Count);
        Assert.Equal(["B 2"], Texts(Path.Combine(_dir.Root, "b - 2.pdf")));

        await new PdfJob(PdfOperation.Split, [b], null).RunAsync(); // names taken: "(2)"
        Assert.True(File.Exists(Path.Combine(_dir.Root, "b - 2 (2).pdf")));
    }

    [Fact]
    public async Task Rotates_and_deletes_pages_in_place_with_the_original_in_the_trash()
    {
        var path = MakePdf("doc.pdf", 4, "P");
        var trash = new FakeTrash();
        var rotate = new PdfJob(PdfOperation.Rotate, [path], trash) { Pages = "2-3", QuarterTurns = -1 };
        await rotate.RunAsync();
        Assert.Equal(JobState.Completed, rotate.State);
        using (var document = PdfDocument.Open(File.ReadAllBytes(path)))
        {
            Assert.Equal([0, 3, 3, 0], Enumerable.Range(0, 4).Select(document.Rotation));
            Assert.Equal((100, 200), document.PageSize(1)); // shown turned
        }
        Assert.Equal([path], trash.Moved);
        Assert.Equal([path], rotate.Trashed);
        Assert.Equal([path], rotate.Created);

        var delete = new PdfJob(PdfOperation.DeletePages, [path], null) { Pages = "1, 4" };
        await delete.RunAsync();
        Assert.Equal(["P 2", "P 3"], Texts(path));
        Assert.Equal([path], delete.Deleted);

        var all = new PdfJob(PdfOperation.DeletePages, [path], null) { Pages = "all" };
        await all.RunAsync();
        Assert.Equal(JobState.CompletedWithErrors, all.State);
        Assert.Contains(all.Errors, e => e.Message.Contains("without pages", StringComparison.Ordinal));
        Assert.Equal(2, Texts(path).Count); // left as it was
        Assert.Empty(Directory.GetFiles(_dir.Root, ".*nc~*"));
    }

    [Fact]
    public async Task A_protected_pdf_is_changed_with_its_password_and_stays_protected()
    {
        // user's request, 20 December 2026: the password asked once, the result keeps the protection; a merge has none
        var path = Path.Combine(_dir.Root, "secret.pdf");
        File.WriteAllBytes(path, NextCommander.Tests.Shared.TestDocuments.Pdf(3, password: "s3cret", text: i => $"S {i + 1}"));
        var other = MakePdf("other.pdf", 1, "O");

        var refused = new PdfJob(PdfOperation.DeletePages, [path], null) { Pages = "1" };
        await refused.RunAsync();
        Assert.Contains(refused.Errors, e => e.Message.Contains("protected by a password", StringComparison.Ordinal));

        var passwords = new Dictionary<string, string> { [path] = "s3cret" };
        var delete = new PdfJob(PdfOperation.DeletePages, [path], null) { Pages = "1", Passwords = passwords };
        await delete.RunAsync();
        Assert.Equal(JobState.Completed, delete.State);
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(File.ReadAllBytes(path)).Dispose());
        using (var document = PdfDocument.Open(File.ReadAllBytes(path), "s3cret"))
        {
            Assert.Equal(["S 2", "S 3"], Enumerable.Range(0, document.PageCount).Select(i => document.PageText(i).Trim()));
        }

        var split = new PdfJob(PdfOperation.Split, [path], null) { Pages = "2", Passwords = passwords };
        await split.RunAsync();
        Assert.Equal(JobState.Completed, split.State);
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(File.ReadAllBytes(split.Created[0])).Dispose());

        var merged = Path.Combine(_dir.Root, "merged.pdf");
        var merge = new PdfJob(PdfOperation.Merge, [path, other], null) { Output = merged, Passwords = passwords };
        await merge.RunAsync();
        Assert.Equal(JobState.Completed, merge.State);
        Assert.Equal(["S 2", "S 3", "O 1"], Texts(merged)); // opens without a password
    }
}
