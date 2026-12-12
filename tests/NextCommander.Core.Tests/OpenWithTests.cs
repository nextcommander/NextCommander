using NextCommander.Platform.Linux;
using NextCommander.Platform.OpenWith;

namespace NextCommander.Core.Tests;

public sealed class OpenWithTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-openwith-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static string Desktop(string name, string exec, string extra = "") =>
        $"[Desktop Entry]\nType=Application\nName={name}\nName[tr]={name} TR\nExec={exec}\nIcon={name.ToLowerInvariant()}\n{extra}\n[Desktop Action new]\nName=Ignored\nExec=ignored\n";

    [Fact]
    public void Desktop_files_give_the_apps_of_a_type_and_its_parents_with_the_default_first()
    {
        var data = Path.Combine(_root, "data");
        var config = Path.Combine(_root, "config");
        Write("data/applications/gedit.desktop", Desktop("Gedit", "gedit %U"));
        Write("data/applications/kde/kate.desktop", Desktop("Kate", "kate -b %F"));
        Write("data/applications/hidden.desktop", Desktop("Hidden", "hidden %f", "Hidden=true"));
        Write("data/applications/handler.desktop", Desktop("Handler", "handler %f", "NoDisplay=true"));
        Write("data/applications/removed.desktop", Desktop("Removed", "removed %f"));
        Write("data/applications/code.desktop", Desktop("Code", "code %F"));
        Write("data/applications/mimeinfo.cache",
            "[MIME Cache]\ntext/plain=gedit.desktop;kde-kate.desktop;hidden.desktop;handler.desktop;removed.desktop;\ntext/x-csrc=code.desktop;\n");
        Write("data/mime/subclasses", "text/x-csrc text/plain\n");
        Write("config/mimeapps.list",
            "[Default Applications]\ntext/x-csrc=missing.desktop;kde-kate.desktop\n\n[Removed Associations]\ntext/plain=removed.desktop;\n");
        var apps = new DesktopApps([data], [config], "GNOME", _ => "text/x-csrc");

        var list = apps.AppsFor([Path.Combine(_root, "a.c")]);

        Assert.Equal(["Kate", "Code", "Gedit"], list.Select(a => a.Name.Replace(" TR", string.Empty, StringComparison.Ordinal)));
        Assert.True(list[0].IsDefault);
        Assert.EndsWith(Path.Combine("kde", "kate.desktop"), list[0].Id, StringComparison.Ordinal);
        Assert.Equal("kate", list[0].Icon);
        Assert.DoesNotContain(list, a => a.Name.StartsWith("Hidden", StringComparison.Ordinal) || a.Name.StartsWith("Handler", StringComparison.Ordinal));
        Assert.DoesNotContain(list, a => a.Name.StartsWith("Removed", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_default_the_first_app_of_the_lists_is_the_default()
    {
        var data = Path.Combine(_root, "data");
        Write("data/applications/viewer.desktop", Desktop("Viewer", "viewer %f"));
        Write("data/applications/mimeinfo.cache", "[MIME Cache]\nimage/png=viewer.desktop;\n");
        var apps = new DesktopApps([data], [Path.Combine(_root, "none")], null, _ => "image/png");

        var list = apps.AppsFor([Path.Combine(_root, "p.png")]);

        Assert.Single(list);
        Assert.True(list[0].IsDefault);
    }

    [Fact]
    public void Exec_lines_are_split_and_their_field_codes_filled()
    {
        Assert.Equal(["sh", "-c", "echo \"a b\" $HOME"], DesktopApps.SplitExec("sh -c \"echo \\\"a b\\\" \\$HOME\""));

        var list = Write("apps/list.desktop", Desktop("List", "\"/opt/my app/run\" --new %F"));
        var single = Write("apps/single.desktop", Desktop("Single", "single %u --name %c %%"));
        var none = Write("apps/none.desktop", Desktop("None", "none --wait"));
        var one = Path.Combine(_root, "one file.txt");
        var two = Path.Combine(_root, "two.txt");

        var listRuns = DesktopApps.CommandsFor(list, [one, two]);
        Assert.Equal([["/opt/my app/run", "--new", one, two]], listRuns);
        var singleRuns = DesktopApps.CommandsFor(single, [one, two]);
        Assert.Equal(2, singleRuns.Count);
        Assert.Equal(["single", new Uri(one).AbsoluteUri, "--name", "Single", "%"], singleRuns[0]);
        Assert.Equal([["none", "--wait", one, two]], DesktopApps.CommandsFor(none, [one, two]));
    }

    [Fact]
    public void A_selection_gets_the_apps_opening_every_file_and_names_repeated_apps_by_their_folder()
    {
        IReadOnlyList<OpenWithApp> text = [new("Editor", "/a/Editor.app", true), new("Viewer", "/a/Viewer.app", false), new("Viewer", "/b/Viewer.app", false)];
        IReadOnlyList<OpenWithApp> code = [new("Viewer", "/a/Viewer.app", false), new("Editor", "/a/Editor.app", true), new("Viewer", "/b/Viewer.app", false)];
        IReadOnlyList<OpenWithApp> picture = [new("Viewer", "/a/Viewer.app", true), new("Editor", "/a/Editor.app", false)];

        var both = OpenWithApp.Common([text, code], StringComparer.Ordinal);
        Assert.Equal(["Editor", "Viewer", "Viewer"], both.Select(a => a.Name));
        Assert.True(both[0].IsDefault);
        Assert.Null(both[1].Detail);
        Assert.Equal("/b", both[2].Detail?.Replace('\\', '/'));

        var mixed = OpenWithApp.Common([text, picture], StringComparer.Ordinal);
        Assert.Equal(["Editor", "Viewer"], mixed.Select(a => a.Name));
        Assert.DoesNotContain(mixed, a => a.IsDefault); // each file has its own default
    }

    [Fact]
    public void The_mac_lists_the_apps_of_a_text_file_with_its_default()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var file = Write("note.txt", "hello");

        var apps = NextCommander.Platform.PlatformServiceFactory.Create().AppsToOpen([file]);

        Assert.NotEmpty(apps);
        Assert.True(apps[0].IsDefault);
        Assert.Contains(apps, a => a.Id.EndsWith("TextEdit.app", StringComparison.Ordinal));
        Assert.All(apps, a => Assert.False(a.Name.EndsWith(".app", StringComparison.Ordinal)));
    }
}
