using NextCommander.Core.Plugins;
using NextCommander.Core.Vfs;
using NextCommander.Plugin.Git;

namespace NextCommander.Core.Tests;

/// <summary>Git's badges on the icons and its branch chip, against a real repository (skipped without git).</summary>
[Collection("PluginStatics")] // the Git settings are static
public sealed class GitBadgesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-gitbadges-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly GitTool? _git = GitTool.Installed;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
            Directory.Delete(_root, recursive: true);
        }
    }

    private Task<string> Git(params string[] arguments) => _git!.RunAsync(_root, arguments, CancellationToken.None);

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>
    /// main: a.txt, sub/b.txt, .gitignore; branch work tracking main with one more commit (ahead 1); then a.txt changed,
    /// d.txt staged, c.txt new, fresh/ a new folder, build/ ignored, sub/b.txt changed.
    /// </summary>
    private async Task MakeRepositoryAsync()
    {
        Directory.CreateDirectory(_root);
        await Git("init", "-q", "-b", "main");
        await Git("config", "user.name", "Test User");
        await Git("config", "user.email", "test@example.com");
        await Git("config", "commit.gpgsign", "false");
        Write("a.txt", "one");
        Write(Path.Combine("sub", "b.txt"), "bee");
        Write(".gitignore", "build/\n");
        await Git("add", ".");
        await Git("commit", "-q", "-m", "First");
        await Git("switch", "-q", "-c", "work", "--track", "main");
        Write("e.txt", "e");
        await Git("add", "e.txt");
        await Git("commit", "-q", "-m", "Second");
        Write("a.txt", "changed");
        Write("d.txt", "added");
        await Git("add", "d.txt");
        Write("c.txt", "new");
        Write(Path.Combine("fresh", "x.txt"), "x");
        Write(Path.Combine("build", "out.bin"), "x");
        Write(Path.Combine("sub", "b.txt"), "changed bee");
    }

    private static VfsEntry Entry(string folder, string name, bool directory = false) =>
        new() { Name = name, Path = VfsPath.Local(Path.Combine(folder, name)), IsDirectory = directory };

    [Fact]
    public async Task Entries_get_badges_by_their_state()
    {
        if (_git is null)
        {
            return;
        }
        await MakeRepositoryAsync();
        var columns = new GitColumns(_git);
        var entries = new[]
        {
            Entry(_root, "a.txt"), Entry(_root, "c.txt"), Entry(_root, "d.txt"), Entry(_root, "e.txt"), Entry(_root, ".gitignore"),
            Entry(_root, "sub", true), Entry(_root, "fresh", true), Entry(_root, "build", true), Entry(_root, ".git", true),
        };
        var badges = (await columns.BadgesForAsync(VfsPath.Local(_root), entries, CancellationToken.None))!;
        Assert.Equal(FileBadgeKind.Modified, badges["a.txt"].Kind);
        Assert.Equal("Changed", badges["a.txt"].Tip);
        Assert.Equal(FileBadgeKind.Untracked, badges["c.txt"].Kind);
        Assert.Equal(FileBadgeKind.Added, badges["d.txt"].Kind);
        Assert.Equal(FileBadgeKind.ChangesInside, badges["sub"].Kind);
        Assert.Equal(FileBadgeKind.Untracked, badges["fresh"].Kind);
        Assert.Equal(FileBadgeKind.Ignored, badges["build"].Kind);
        Assert.False(badges.ContainsKey("e.txt")); // committed
        Assert.False(badges.ContainsKey(".gitignore"));
        Assert.False(badges.ContainsKey(".git"));

        // a subfolder: its own entries
        var sub = Path.Combine(_root, "sub");
        var inSub = (await columns.BadgesForAsync(VfsPath.Local(sub), [Entry(sub, "b.txt")], CancellationToken.None))!;
        Assert.Equal(FileBadgeKind.Modified, inSub["b.txt"].Kind);
        var fresh = Path.Combine(_root, "fresh");
        Assert.Equal(FileBadgeKind.Untracked, (await columns.BadgesForAsync(VfsPath.Local(fresh), [Entry(fresh, "x.txt")], CancellationToken.None))!["x.txt"].Kind);

        // outside a repository and inside .git: none of the plugin's
        Assert.Null(await columns.BadgesForAsync(VfsPath.Local(Path.GetTempPath()), [], CancellationToken.None));
        Assert.Null(await columns.BadgesForAsync(VfsPath.Local(Path.Combine(_root, ".git")), [], CancellationToken.None));

        // turned off in the settings
        GitColumns.ShowBadges = false;
        try
        {
            Assert.Null(await columns.BadgesForAsync(VfsPath.Local(_root), entries, CancellationToken.None));
        }
        finally
        {
            GitColumns.ShowBadges = true;
        }
    }

    [Fact]
    public async Task The_folder_state_names_the_branch_and_how_far_it_is_ahead()
    {
        if (_git is null)
        {
            return;
        }
        await MakeRepositoryAsync();
        var columns = new GitColumns(_git);
        var status = (await columns.StatusForAsync(VfsPath.Local(Path.Combine(_root, "sub")), new NoDialogs(), CancellationToken.None))!;
        Assert.Equal("work* ↑1", status.Text);
        Assert.Contains("Branch: work", status.Tip, StringComparison.Ordinal);
        Assert.Contains("Upstream: main", status.Tip, StringComparison.Ordinal);
        Assert.Contains("Commits ahead: 1, behind: 0", status.Tip, StringComparison.Ordinal);
        Assert.Equal("Git: Switch branch...", status.Action!.Name);

        // the action switches the branch, and the panels are told
        var told = new List<VfsPath?>();
        columns.StateChanged += told.Add;
        var dialogs = new NoDialogs { Choice = "main" };
        await Git("stash", "-q", "-u"); // a clean tree to switch with
        var before = (await columns.StatusForAsync(VfsPath.Local(_root), dialogs, CancellationToken.None))!;
        Assert.Null(await before.Action!.RunAsync(CancellationToken.None));
        Assert.Contains(told, p => p?.Path.TrimEnd('/', '\\') == _root.TrimEnd('/', '\\'));
        Assert.Equal("main", (await columns.StatusForAsync(VfsPath.Local(_root), dialogs, CancellationToken.None))!.Text);

        // outside a repository: nothing; turned off: nothing
        Assert.Null(await columns.StatusForAsync(VfsPath.Local(Path.GetTempPath()), dialogs, CancellationToken.None));
        GitColumns.ShowBranch = false;
        try
        {
            Assert.Null(await columns.StatusForAsync(VfsPath.Local(_root), dialogs, CancellationToken.None));
        }
        finally
        {
            GitColumns.ShowBranch = true;
        }
    }

    [Fact]
    public void Branch_lines_are_read()
    {
        Assert.Equal(new BranchInfo("main", "origin/main", 2, 3, false), GitColumns.ParseBranch("main...origin/main [ahead 2, behind 3]"));
        Assert.Equal(new BranchInfo("feature/x", null, 0, 0, false), GitColumns.ParseBranch("feature/x"));
        Assert.Equal(new BranchInfo("main", "origin/main", 0, 0, true), GitColumns.ParseBranch("main...origin/main [gone]"));
        Assert.Equal(new BranchInfo("main", null, 0, 0, false), GitColumns.ParseBranch("No commits yet on main"));
        Assert.Equal(new BranchInfo(null, null, 0, 0, false), GitColumns.ParseBranch("HEAD (no branch)"));

        var status = GitColumns.ParseStatus("## dev...origin/dev [behind 4]\0 M a.txt\0");
        Assert.Equal("dev", status.Branch!.Name);
        Assert.True(status.IsDirty);
        Assert.False(status.Files.ContainsKey("dev...origin/dev [behind 4]"));
        Assert.Equal("dev* ↓4", GitColumns.Describe(status, null).Text);
        var clean = GitColumns.ParseStatus("## HEAD (no branch)\0!! build/\0");
        Assert.False(clean.IsDirty);
        Assert.Equal("1234567", GitColumns.Describe(clean, "1234567").Text);
    }

    private sealed class NoDialogs : IPluginDialogs
    {
        public string? Choice { get; init; }

        public Task<string?> PromptAsync(string title, string message, string initialText) => Task.FromResult<string?>(null);

        public Task<string?> ChooseAsync(string title, IReadOnlyList<string> choices) =>
            Task.FromResult(Choice is { } c && choices.Contains(c) ? c : null);

        public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(false);

        public Task ShowTextAsync(string fileName, string text) => Task.CompletedTask;
    }
}
