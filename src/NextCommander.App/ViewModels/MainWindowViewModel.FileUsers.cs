using System.Diagnostics;
using System.Globalization;
using NextCommander.App.Services;
using NextCommander.Platform;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_WhoUsesFile (user's request, 19 December 2026): the programs that keep the local file or folder under the cursor
/// open (<see cref="FileUsers"/>), in a list; End the program asks it to close (its window), and offers to end it by
/// force when it does not within <see cref="CloseWait"/>.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>How long a program asked to close is waited for.</summary>
    internal static TimeSpan CloseWait { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Tests: ends a program (id, by force) in place of the system; whether it ended.</summary>
    internal static Func<int, bool, bool>? EndProgramOverride { get; set; }

    public static bool FileUsersAvailable(PanelViewModel panel) =>
        FileUsers.Available && panel.CursorItem?.Entry is { Path.IsLocal: true };

    public async Task ShowFileUsersAsync()
    {
        const string title = "Who is using it?";
        if (ActivePanel.CursorItem?.Entry is not { Path.IsLocal: true } entry)
        {
            await _dialogs.ShowMessageAsync(title, "Only the files of this computer can be looked at.");
            return;
        }
        while (true)
        {
            var users = await Task.Run(() => FileUsers.Of(entry.Path.Path));
            if (users.Count == 0)
            {
                await _dialogs.ShowMessageAsync(title, string.Format(CultureInfo.CurrentCulture, "No program has {0} open.", entry.Name)
                    + (OperatingSystem.IsLinux() ? "\n\n" + "Only your own programs can be seen, not the system's or other users'." : string.Empty));
                return;
            }
            var items = users.Select(u => new QuickListItem(u.Name, string.Format(CultureInfo.CurrentCulture, "Process {0}", u.ProcessId), u)).ToList();
            var chosen = await _dialogs.ShowQuickListAsync(string.Format(CultureInfo.CurrentCulture, "Programs using {0}", entry.Name), items, ["End the program"]);
            if (chosen is not { Action: 0, Item.Value: FileUser user })
            {
                return;
            }
            await EndProgramAsync(user);
        }
    }

    private async Task EndProgramAsync(FileUser user)
    {
        const string title = "End the program";
        if (!await _dialogs.ConfirmAsync(title, string.Format(CultureInfo.CurrentCulture, "Close {0}? What is not saved in it may be lost.", user.Name)))
        {
            return;
        }
        if (await Task.Run(() => End(user.ProcessId, force: false)))
        {
            return;
        }
        if (await _dialogs.ConfirmAsync(title, string.Format(CultureInfo.CurrentCulture, "{0} did not close. End it by force?", user.Name))
            && !await Task.Run(() => End(user.ProcessId, force: true)))
        {
            await _dialogs.ShowMessageAsync(title, string.Format(CultureInfo.CurrentCulture, "{0} could not be ended. It may belong to the system or another user.", user.Name));
        }
    }

    /// <summary>Asks the program to close (its main window; elsewhere SIGTERM) or ends it by force; whether it ended.</summary>
    private static bool End(int processId, bool force)
    {
        if (EndProgramOverride is { } fake)
        {
            return fake(processId, force);
        }
        try
        {
            using var process = Process.GetProcessById(processId);
            if (force)
            {
                process.Kill();
            }
            else if (OperatingSystem.IsWindows())
            {
                if (!process.CloseMainWindow())
                {
                    return false;
                }
            }
            else
            {
                using var kill = Process.Start("kill", ["-TERM", processId.ToString(CultureInfo.InvariantCulture)]);
                kill?.WaitForExit(2_000);
            }
            return process.WaitForExit(force ? TimeSpan.FromSeconds(2) : CloseWait);
        }
        catch (ArgumentException)
        {
            return true; // already gone
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
