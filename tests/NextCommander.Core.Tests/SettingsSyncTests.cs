using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>The settings kept in sync between computers (user's request, 7 December 2026): the decision and the merge.</summary>
public sealed class SettingsSyncTests
{
    private static SettingsSyncNote Note(string hash) => new("OTHER", DateTime.UtcNow, hash, "26.12.1");

    [Fact]
    public void WhatToDoFollowsWhichSideChanged()
    {
        Assert.Equal(SettingsSyncStep.Send, SettingsSync.Decide("A", null, null)); // an empty folder
        Assert.Equal(SettingsSyncStep.Nothing, SettingsSync.Decide("A", "X", Note("A"))); // the same on both sides
        Assert.Equal(SettingsSyncStep.Send, SettingsSync.Decide("B", "A", Note("A"))); // changed here
        Assert.Equal(SettingsSyncStep.Take, SettingsSync.Decide("A", "A", Note("B"))); // changed there
        Assert.Equal(SettingsSyncStep.Conflict, SettingsSync.Decide("B", "A", Note("C"))); // both
        Assert.Equal(SettingsSyncStep.Conflict, SettingsSync.Decide("B", null, Note("C"))); // a second computer joining with its own
    }

    [Fact]
    public void WhatBelongsToThisComputerDoesNotCount()
    {
        var settings = new AppSettings();
        var hash = SettingsSync.Hash(settings);
        settings.LeftTabs = [new PanelSettings { Path = "/somewhere" }];
        settings.LeftActiveTab = 3;
        settings.SettingsSync.LastHash = "x";
        settings.DiskCleanup.TaskCommand = "3: program --cleanup";
        settings.DiskCleanup.AddRun(new Cleanup.CleanupRun(DateTime.Now, 10, Cleanup.CleanupRunKind.ByHand));
        settings.LastUpdateCheck = DateTime.Now;
        Assert.Equal(hash, SettingsSync.Hash(settings));
        settings.ShowHidden = !settings.ShowHidden;
        Assert.NotEqual(hash, SettingsSync.Hash(settings));
        Assert.Equal("/somewhere", settings.LeftTabs[0].Path); // the settings themselves untouched
    }

    [Fact]
    public void TakingAnotherComputersSettingsKeepsThisOnesOwn()
    {
        var mine = new AppSettings { ShowHidden = false };
        mine.LeftTabs = [new PanelSettings { Path = "/mine" }];
        mine.SettingsSync = new SettingsSyncOptions { Folder = "/sync", LastHash = "h" };
        mine.DiskCleanup.TaskCommand = "mine";
        mine.DiskCleanup.Schedule = Cleanup.CleanupSchedule.Off;
        var theirs = new AppSettings { ShowHidden = true };
        theirs.LeftTabs = [new PanelSettings { Path = "C:\\theirs" }];
        theirs.SettingsSync = new SettingsSyncOptions { Folder = "D:\\other" };
        theirs.DiskCleanup.TaskCommand = "theirs";
        theirs.DiskCleanup.Schedule = Cleanup.CleanupSchedule.Weekly;
        theirs.Hotlist.Add(new HotlistEntry { Name = "Work", Path = "/work" });

        var merged = SettingsSync.Merge(mine, theirs);
        Assert.True(merged.ShowHidden);
        Assert.Contains(merged.Hotlist, h => h.Name == "Work");
        Assert.Equal(Cleanup.CleanupSchedule.Weekly, merged.DiskCleanup.Schedule); // a choice travels ...
        Assert.Equal("mine", merged.DiskCleanup.TaskCommand); // ... this computer's task does not
        Assert.Equal("/mine", Assert.Single(merged.LeftTabs).Path);
        Assert.Equal("/sync", merged.SettingsSync.Folder);
        Assert.Equal(SettingsSync.Hash(theirs), SettingsSync.Hash(merged));
    }

    [Fact]
    public void KeptPartsNeitherCountNorTravel()
    {
        List<SettingsPart> kept = [SettingsPart.Hotlist, SettingsPart.ColorTheme];
        var mine = new AppSettings { ColorThemeFile = "mine.json" };
        mine.Hotlist.Add(new HotlistEntry { Name = "Here", Path = "/here" });
        var theirs = new AppSettings { ColorThemeFile = "theirs.json", ShowHidden = !mine.ShowHidden };
        theirs.Hotlist.Add(new HotlistEntry { Name = "Work", Path = "/work" });

        var hash = SettingsSync.Fingerprint(mine, kept);
        mine.Hotlist.Add(new HotlistEntry { Name = "More", Path = "/more" });
        mine.ColorThemeFile = "other.json";
        Assert.Equal(hash, SettingsSync.Fingerprint(mine, kept)); // kept parts do not count ...
        Assert.NotEqual(SettingsSync.Hash(mine), SettingsSync.Fingerprint(mine, kept));
        Assert.Equal(SettingsSync.Hash(mine), SettingsSync.Fingerprint(mine, [])); // ... nor is anything else different with none kept

        var note = new SettingsSyncNote("OTHER", DateTime.UtcNow, SettingsSync.Hash(theirs), null, SettingsSync.PartHashes(theirs));
        var same = new AppSettings { ShowHidden = theirs.ShowHidden };
        Assert.Equal(SettingsSyncStep.Nothing, SettingsStep(same, kept, note)); // differ only in kept parts
        Assert.Equal(SettingsSyncStep.Conflict, SettingsSync.Decide(SettingsSync.Fingerprint(same, kept), null, note with { Parts = null }, kept)); // an old note: compared as different

        var merged = SettingsSync.Merge(mine, theirs, kept);
        Assert.Equal(theirs.ShowHidden, merged.ShowHidden);
        Assert.Equal("other.json", merged.ColorThemeFile);
        Assert.DoesNotContain(merged.Hotlist, h => h.Name == "Work");

        var outgoing = SettingsSync.Outgoing(mine, theirs, kept);
        Assert.Equal(mine.ShowHidden, outgoing.ShowHidden);
        Assert.Equal("theirs.json", outgoing.ColorThemeFile);
        Assert.Equal(["Work"], outgoing.Hotlist.Select(h => h.Name));
        Assert.Same(mine, SettingsSync.Outgoing(mine, null, kept)); // an empty folder: this computer's
    }

    private static SettingsSyncStep SettingsStep(AppSettings settings, IReadOnlyCollection<SettingsPart> kept, SettingsSyncNote note) =>
        SettingsSync.Decide(SettingsSync.Fingerprint(settings, kept), null, note, kept);

    [Fact]
    public void AFolderOtherComputersSeeIsAConnectionsOrASyncClients()
    {
        var root = Path.Combine(Path.GetTempPath(), "nc-sync-seen");
        var client = Path.Combine(root, "Dropbox");
        Assert.True(SettingsSync.SeenElsewhere(Vfs.VfsPath.Parse("sftp://me@host/home/me/sync"), []));
        Assert.True(SettingsSync.SeenElsewhere(Vfs.VfsPath.Local(Path.Combine(client, "NextCommander")), [client]));
        Assert.True(SettingsSync.SeenElsewhere(Vfs.VfsPath.Local(client), [client]));
        Assert.False(SettingsSync.SeenElsewhere(Vfs.VfsPath.Local(Path.Combine(root, "Desktop")), [client]));
    }

    [Fact]
    public void ANoteThatIsNotOneIsNotRead()
    {
        var note = Note("abc");
        Assert.Equal(note, SettingsSync.ReadNote(SettingsSync.WriteNote(note)));
        Assert.Null(SettingsSync.ReadNote("{}"));
        Assert.Null(SettingsSync.ReadNote("not json"));
    }
}
