using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.Platform;

namespace NextCommander.App.Tests;

/// <summary>nc_WhoUsesFile (user's request, 19 December 2026) with made-up programs.</summary>
public sealed class FileUsersUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        FileUsers.Override = null;
        MainWindowViewModel.EndProgramOverride = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task The_programs_are_listed_and_one_is_ended()
    {
        var (_, vm) = await _fx.OpenAsync();
        var users = new List<FileUser> { new(41, "Excel"), new(42, "Notepad") };
        FileUsers.Override = _ => [.. users];
        var ended = new List<(int, bool)>();
        MainWindowViewModel.EndProgramOverride = (id, force) =>
        {
            ended.Add((id, force));
            if (force)
            {
                users.RemoveAll(u => u.ProcessId == id);
            }
            return force; // does not close when asked
        };
        _fx.Dialogs.QuickListHandler = items => items.Count == 2 ? new QuickListResult(items[0], 0) : null;
        await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(_fx.L()), "a.txt");
        Assert.True(MainWindowViewModel.FileUsersAvailable(vm.Left));

        await vm.ExecuteAsync("nc_WhoUsesFile");
        Assert.Equal([(41, false), (41, true)], ended); // asked to close, then by force
        Assert.Equal(["Notepad"], _fx.Dialogs.LastQuickList.Select(i => i.Text)); // the list again without it

        users.Clear();
        await vm.ExecuteAsync("nc_WhoUsesFile");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("No program has a.txt open.", StringComparison.Ordinal));
    }
}
