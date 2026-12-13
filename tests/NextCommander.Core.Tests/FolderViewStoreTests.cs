using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The view each folder keeps (sorting, view mode, grouping, column widths) in folderviews.json.</summary>
public sealed class FolderViewStoreTests
{
    [Fact]
    public void Views_are_kept_forgotten_and_read_again()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Root, "folderviews.json");
        var photos = VfsPath.Local(Path.Combine(dir.Root, "Photos"));
        var music = VfsPath.Local(Path.Combine(dir.Root, "Music"));
        var store = new FolderViewStore(file);
        Assert.Null(store.Get(photos));

        store.Set(photos, () => new FolderView(), v =>
        {
            v.SortColumn = SortColumn.Date;
            v.SortDescending = true;
            v.ViewMode = PanelViewMode.Thumbnails;
            v.GroupBy = GroupKeys.Date;
            v.Widths["Size"] = 140;
        });
        store.Set(music, () => new FolderView(), v => v.SortField = "media.artist");
        Assert.Equal(2, store.Count);

        var again = new FolderViewStore(file); // after a restart
        var view = again.Get(photos)!;
        Assert.Equal(SortColumn.Date, view.SortColumn);
        Assert.True(view.SortDescending);
        Assert.Equal(PanelViewMode.Thumbnails, view.ViewMode);
        Assert.Equal(GroupKeys.Date, view.GroupBy);
        Assert.Equal(140, view.Widths["Size"]);
        Assert.Equal("media.artist", again.Get(music)!.SortField);

        // a copy: changing it does not change the store
        view.Widths["Size"] = 1;
        Assert.Equal(140, again.Get(photos)!.Widths["Size"]);

        Assert.True(again.Forget(photos));
        Assert.False(again.Forget(photos));
        Assert.Null(again.Get(photos));
        again.Clear();
        Assert.Equal(0, new FolderViewStore(file).Count);
    }

    [Fact]
    public void Legacy_grouping_is_read_as_a_column_key()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Root, "folderviews.json");
        var folder = VfsPath.Local(Path.Combine(dir.Root, "Docs"));
        File.WriteAllText(file, "{\"" + FolderViewStore.Key(folder).Replace("\\", "\\\\") + "\": {\"Grouping\": \"Type\"}}");
        var store = new FolderViewStore(file);
        Assert.Equal("custom:file.kind", store.Get(folder)!.GroupBy);

        store.Set(folder, () => new FolderView(), v => v.SortColumn = SortColumn.Size); // written again
        Assert.DoesNotContain("\"Grouping\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Equal("custom:file.kind", new FolderViewStore(file).Get(folder)!.GroupBy);
    }

    [Fact]
    public void Columns_and_the_grouping_key_round_trip()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Root, "folderviews.json");
        var folder = VfsPath.Local(Path.Combine(dir.Root, "Docs"));
        new FolderViewStore(file).Set(folder, () => new FolderView(), v =>
        {
            v.Columns = ["file.created", "tags.names"];
            v.GroupBy = GroupKeys.Size;
        });
        var view = new FolderViewStore(file).Get(folder)!;
        Assert.Equal(["file.created", "tags.names"], view.Columns);
        Assert.Equal("Size", view.GroupBy);
        view.Columns.Add("x"); // a copy
        Assert.Equal(2, new FolderViewStore(file).Get(folder)!.Columns.Count);
    }

    [Fact]
    public void Legacy_grouping_of_a_tab()
    {
        Assert.Null(GroupKeys.FromLegacy(PanelGrouping.None));
        Assert.Equal("Date", GroupKeys.FromLegacy(PanelGrouping.Date));
        Assert.Equal("Name", GroupKeys.FromLegacy(PanelGrouping.FirstLetter));
        var tab = System.Text.Json.JsonSerializer.Deserialize<PanelSettings>("{\"Grouping\":2}")!;
        Assert.Equal("Date", tab.GroupBy);
        Assert.DoesNotContain("Grouping", System.Text.Json.JsonSerializer.Serialize(tab), StringComparison.Ordinal);
        tab.Columns.Add("file.created");
        Assert.Empty(new PanelSettings().Columns);
        Assert.NotSame(tab.Columns, tab.Clone().Columns);
    }

    [Fact]
    public void A_tabs_legacy_grouping_in_settings_json_is_read_and_not_written_again()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Root);
        File.WriteAllText(store.FilePath, "{\"SettingsVersion\": 13, \"Left\": {\"Grouping\": \"Type\"}}");
        var settings = store.Load(backups: false);
        Assert.Equal(GroupKeys.Kind, settings.Left.GroupBy);
        settings.Left.Columns.Add("tags.names");
        store.Save(settings);
        var text = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain("\"Grouping\"", text, StringComparison.Ordinal);
        var again = store.Load(backups: false);
        Assert.Equal(GroupKeys.Kind, again.Left.GroupBy);
        Assert.Equal(["tags.names"], again.Left.Columns);
    }

    [Fact]
    public void Local_keys_follow_the_file_system_and_a_trailing_separator_does_not_count()
    {
        var store = new FolderViewStore(null);
        var root = Path.Combine(Path.GetTempPath(), "FolderViews");
        store.Set(VfsPath.Local(Path.Combine(root, "Docs")), () => new FolderView(), v => v.SortColumn = SortColumn.Size);
        Assert.NotNull(store.Get(VfsPath.Local(Path.Combine(root, "Docs") + Path.DirectorySeparatorChar)));
        var otherCase = store.Get(VfsPath.Local(Path.Combine(root, "DOCS")));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Assert.NotNull(otherCase);
        }
        else
        {
            Assert.Null(otherCase);
        }
    }

    [Fact]
    public void The_least_recently_used_go_first()
    {
        var store = new FolderViewStore(null) { MaxFolders = 3 };
        var root = Path.Combine(Path.GetTempPath(), "FolderViewsLru");
        VfsPath Folder(int n) => VfsPath.Local(Path.Combine(root, "f" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        for (var i = 1; i <= 3; i++)
        {
            store.Set(Folder(i), () => new FolderView(), _ => { });
            Thread.Sleep(5);
        }
        store.Set(Folder(1), () => new FolderView(), v => v.SortDescending = true); // used again
        Thread.Sleep(5);
        store.Set(Folder(4), () => new FolderView(), _ => { });
        Assert.Equal(3, store.Count);
        Assert.Null(store.Get(Folder(2))); // the oldest
        Assert.NotNull(store.Get(Folder(1)));
        Assert.NotNull(store.Get(Folder(4)));
    }

    [Fact]
    public void A_damaged_file_gives_no_views()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Root, "folderviews.json");
        File.WriteAllText(file, "{ \"x\": { \"SortColumn\": ");
        Assert.Equal(0, new FolderViewStore(file).Count);
    }
}
