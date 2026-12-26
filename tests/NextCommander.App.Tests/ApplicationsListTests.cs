using Avalonia.Headless.XUnit;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The sidebar's Applications: every application in one list, as Finder shows it.</summary>
public sealed class ApplicationsListTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Installed_system_and_own_applications_are_one_list()
    {
        // user's request, 16 December 2026: Apple's apps live in /System/Applications, which /Applications does not show
        var (_, vm) = await _fx.OpenAsync();
        string Make(string folder, params string[] names)
        {
            var root = Path.Combine(_fx.Root, folder);
            foreach (var name in names)
            {
                Directory.CreateDirectory(Path.Combine(root, name));
            }
            return root;
        }
        var installed = Make("Applications", "Zed.app", "Safari.app", "Utilities/LogiPluginService.app", "Vendor Tools");
        var system = Make("System", "Calculator.app", "Safari.app", "Utilities/Terminal.app");
        var own = Make("Own", "Mine.app");
        File.WriteAllText(Path.Combine(installed, ".localized"), "");
        vm.ApplicationFoldersOverride = [installed, system, own, Path.Combine(_fx.Root, "missing")];

        var panel = vm.Left;
        await panel.NavigateAsync(VfsPath.Local(_fx.L()));
        await vm.ShowApplicationsAsync();
        await WaitUntilAsync(() => panel.VirtualTitle == "Applications" && panel.Items.Any(i => i.Entry is not null));

        var rows = panel.Items.Where(i => i.Entry is not null).ToList();
        Assert.Equal(["Calculator.app", "Mine.app", "Safari.app", "Utilities", "Vendor Tools", "Zed.app"],
            rows.Select(i => i.Entry!.Name).Order(StringComparer.OrdinalIgnoreCase));
        Assert.All(rows, r => Assert.DoesNotContain(Path.DirectorySeparatorChar, r.BriefName)); // names, not paths

        // a name in two folders once: the installed app, Apple's Utilities folder
        Assert.Equal(Path.Combine(installed, "Safari.app"), rows.Single(r => r.Entry!.Name == "Safari.app").Entry!.Path.Path);
        Assert.Equal(Path.Combine(system, "Utilities"), rows.Single(r => r.Entry!.Name == "Utilities").Entry!.Path.Path);

        // the list stands for the installed folder: a copy into it goes there; ".." returns
        Assert.Equal(VfsPath.Local(installed), panel.CurrentPath);
        await panel.ToggleBranchViewAsync(selectedOnly: false); // leaves the list like Backspace
        await WaitUntilAsync(() => !panel.IsVirtual);
    }
}
