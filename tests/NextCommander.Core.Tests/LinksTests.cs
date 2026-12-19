using NextCommander.Platform;

namespace NextCommander.Core.Tests;

/// <summary>Creating links (user's request, 19 December 2026).</summary>
public sealed class LinksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nc-links-" + Guid.NewGuid().ToString("N")[..8]);

    public LinksTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Symbolic_relative_and_hard_links_are_made()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // symbolic links need Developer Mode there
        }
        var file = Path.Combine(_dir, "data", "a.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "a");
        Directory.CreateDirectory(Path.Combine(_dir, "links"));

        var absolute = Path.Combine(_dir, "links", "abs.txt");
        Links.Create(LinkKind.Symbolic, absolute, file);
        Assert.Equal(Path.GetFullPath(file), new FileInfo(absolute).LinkTarget);

        var relative = Path.Combine(_dir, "links", "rel.txt");
        Links.Create(LinkKind.SymbolicRelative, relative, file);
        Assert.Equal(Path.Combine("..", "data", "a.txt"), new FileInfo(relative).LinkTarget);
        Assert.Equal("a", File.ReadAllText(relative));

        var hard = Path.Combine(_dir, "links", "hard.txt");
        Links.Create(LinkKind.Hard, hard, file);
        Assert.Null(new FileInfo(hard).LinkTarget);
        File.AppendAllText(hard, "b");
        Assert.Equal("ab", File.ReadAllText(file)); // the same file

        var folderLink = Path.Combine(_dir, "links", "data");
        Links.Create(LinkKind.Symbolic, folderLink, Path.Combine(_dir, "data"));
        Assert.True(File.Exists(Path.Combine(folderLink, "a.txt")));

        Assert.Throws<IOException>(() => Links.Create(LinkKind.Hard, Path.Combine(_dir, "x"), Path.Combine(_dir, "data")));
        Assert.Throws<IOException>(() => Links.Create(LinkKind.Symbolic, absolute, file)); // there already
    }

    [Fact]
    public void The_kinds_follow_the_target()
    {
        Assert.Contains(LinkKind.Hard, Links.KindsFor(targetIsFolder: false));
        Assert.DoesNotContain(LinkKind.Hard, Links.KindsFor(targetIsFolder: true));
        Assert.Equal(OperatingSystem.IsWindows(), Links.KindsFor(targetIsFolder: true).Contains(LinkKind.Junction));
    }
}
