using Avalonia.Headless.XUnit;
using NextCommander.Core.Vfs;
using NextCommander.Platform.MacOS;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>iCloud Drive as Finder shows it: its name, the top, the applications' folders in it.</summary>
public sealed class ICloudDriveTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        ICloudDrive.MobileDocumentsOverride = null;
        ICloudDrive.ApplicationsOverride = null;
        _fx.Dispose();
    }

    /// <summary>A made-up "~/Library/Mobile Documents": iCloud Drive with a folder, Pages', Obsidian's and one without Documents.</summary>
    private (string Mobile, string Root) MakeMobileDocuments()
    {
        var mobile = Path.Combine(_fx.Root, "Library", "Mobile Documents");
        var root = Path.Combine(mobile, "com~apple~CloudDocs");
        Directory.CreateDirectory(Path.Combine(root, "Projects", "2026"));
        File.WriteAllText(Path.Combine(root, "notes.txt"), "x");
        Directory.CreateDirectory(Path.Combine(mobile, "com~apple~Pages", "Documents", "Drafts"));
        Directory.CreateDirectory(Path.Combine(mobile, "iCloud~md~obsidian", "Documents"));
        Directory.CreateDirectory(Path.Combine(mobile, "com~apple~mail")); // no Documents: not shown, as in Finder
        var apps = Path.Combine(_fx.Root, "Apps");
        Directory.CreateDirectory(Path.Combine(apps, "Obsidian.app"));
        ICloudDrive.MobileDocumentsOverride = mobile;
        ICloudDrive.ApplicationsOverride = [Path.Combine(apps, "Obsidian.app")];
        return (mobile, root);
    }

    [AvaloniaFact]
    public void Folders_are_named_and_climbed_as_in_finder()
    {
        var (mobile, root) = MakeMobileDocuments();
        var pages = Path.Combine(mobile, "com~apple~Pages", "Documents");

        Assert.Equal(["Obsidian", "Pages"], ICloudDrive.AppFolders().Select(f => f.Name)); // the app's own spelling
        Assert.Equal(["iCloud Drive", "Pages", "Drafts"], ICloudDrive.Chain(Path.Combine(pages, "Drafts"))!.Select(c => c.Name));
        Assert.Equal(["iCloud Drive", "Projects", "2026"], ICloudDrive.Chain(Path.Combine(root, "Projects", "2026"))!.Select(c => c.Name));
        Assert.Null(ICloudDrive.Chain(mobile)); // the Library's folder itself is not iCloud Drive
        Assert.Equal(root, ICloudDrive.UpOf(pages, out var focus));
        Assert.Equal("Pages", focus);
        Assert.Null(ICloudDrive.UpOf(Path.Combine(pages, "Drafts"), out _)); // inside: the usual parent
        Assert.Equal("iCloud Drive", ICloudDrive.NameOf(root));
        Assert.Equal("Pages", ICloudDrive.NameOf(pages));
    }

    [AvaloniaFact]
    public void A_container_takes_the_name_its_app_declares()
    {
        var (mobile, _) = MakeMobileDocuments();
        Directory.CreateDirectory(Path.Combine(mobile, "iCloud~com~example~notetaker", "Documents"));
        var app = Path.Combine(_fx.Root, "Apps", "Note Taker Pro.app");
        Directory.CreateDirectory(Path.Combine(app, "Contents"));
        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict>
              <key>CFBundleName</key><string>Note Taker Pro</string>
              <key>NSUbiquitousContainers</key><dict>
                <key>iCloud.com.example.notetaker</key><dict>
                  <key>NSUbiquitousContainerIsDocumentScopePublic</key><true/>
                  <key>NSUbiquitousContainerName</key><string>Notes</string>
                </dict>
              </dict>
            </dict></plist>
            """);
        ICloudDrive.ApplicationsOverride = [Path.Combine(_fx.Root, "Apps", "Obsidian.app"), app];

        var notes = Assert.Single(ICloudDrive.AppFolders(), f => f.Container == "iCloud~com~example~notetaker");
        Assert.Equal("Notes", notes.Name);
        Assert.Equal(app, notes.AppPath);
    }

    [AvaloniaFact]
    public async Task The_panel_shows_icloud_drive_as_finder_does()
    {
        // user's request, 20 December 2026
        var (mobile, root) = MakeMobileDocuments();
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;

        await panel.NavigateAsync(VfsPath.Local(root));
        await WaitUntilAsync(() => panel.Items.Any(i => i.Entry is not null));

        // the top: no "..", its name, its own entries and the applications' folders under their names
        Assert.DoesNotContain(panel.Items, i => i.IsParent);
        Assert.Equal("iCloud Drive", panel.Title);
        Assert.Equal(["iCloud Drive"], panel.Breadcrumbs.Select(c => c.Name));
        var names = panel.Items.Where(i => i.Entry is not null).Select(i => i.Entry!.Name).ToList();
        Assert.Equal(["Obsidian", "Pages", "Projects", "notes.txt"], names.Order(StringComparer.Ordinal));
        var pagesRow = panel.Items.Single(i => i.Entry?.Name == "Pages");
        Assert.Equal(Path.Combine(mobile, "com~apple~Pages", "Documents"), pagesRow.Entry!.Path.Path);

        // into an application's folder and below: named so, ".." back to the top with the cursor on it
        await panel.NavigateAsync(pagesRow.Entry.Path);
        await WaitUntilAsync(() => panel.Items.Any(i => i.Entry?.Name == "Drafts"));
        Assert.Equal("Pages", panel.Title);
        Assert.Equal(["iCloud Drive", "Pages"], panel.Breadcrumbs.Select(c => c.Name));
        Assert.Contains(panel.Items, i => i.IsParent);
        await panel.GoUpAsync();
        await WaitUntilAsync(() => panel.CurrentPath == VfsPath.Local(root));
        Assert.Equal("Pages", panel.CursorItem?.Entry?.Name);

        // the top stays the top
        await panel.GoUpAsync();
        Assert.Equal(VfsPath.Local(root), panel.CurrentPath);

        // an application's folder keeps its name
        Assert.False(await vm.RenameEntryAsync(panel, panel.CursorItem!.Entry!, "Other"));
        Assert.True(Directory.Exists(Path.Combine(mobile, "com~apple~Pages", "Documents")));
    }
}
