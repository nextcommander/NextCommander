using Avalonia.Threading;
using NextCommander.Core.Plugins;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Services;

/// <summary>
/// The program's dialogs lent to the plugins' actions (<see cref="IPluginDialogs"/>): a prompt, a list to choose from
/// (the quick list), a yes / no, and a long text shown in the Lister from a file of the temp folder (a ".diff" is colored).
/// A plugin may call them from any thread (the Git plugin's awaits use <c>ConfigureAwait(false)</c>): each runs on the UI
/// thread, as a window made on another thread aborts the program on macOS (user's report, 13 December 2026: Git: Switch
/// branch... closed the program, "NSWindow should only be instantiated on the main thread").
/// </summary>
public sealed class PluginDialogs(IDialogService dialogs, Func<ToolContext> tools) : IPluginDialogs
{
    public Task<string?> PromptAsync(string title, string message, string initialText) =>
        OnUi(() => dialogs.PromptAsync(title, message, initialText));

    public Task<string?> ChooseAsync(string title, IReadOnlyList<string> choices) => OnUi(async () =>
    {
        var result = await dialogs.ShowQuickListAsync(title, [.. choices.Select(c => new QuickListItem(c, null, c))]);
        return result?.Item.Value as string;
    });

    public Task<bool> ConfirmAsync(string title, string message) => OnUi(() => dialogs.ConfirmAsync(title, message));

    public Task<bool> ResolveConflictsAsync(string path) => OnUi(() => ResolveOnUiAsync(path));

    /// <summary>Runs <paramref name="show"/> on the UI thread, at once when already there.</summary>
    internal static Task<T> OnUi<T>(Func<Task<T>> show) =>
        Dispatcher.UIThread.CheckAccess() ? show() : Dispatcher.UIThread.InvokeAsync(show);

    private async Task<bool> ResolveOnUiAsync(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return false;
        }
        var entry = new VfsEntry { Name = info.Name, Path = VfsPath.Local(path), Size = info.Length, LastWriteTime = info.LastWriteTime };
        return await dialogs.ShowMergeAsync(entry, null, tools());
    }

    public async Task ShowTextAsync(string fileName, string text)
    {
        var folder = Path.Combine(NextCommander.Core.Config.PrivateTemp.Root, "NextCommander", "plugin-texts");
        Directory.CreateDirectory(folder);
        var safe = string.Concat(fileName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var file = Path.Combine(folder, safe.Length > 0 ? safe : "text.txt");
        await File.WriteAllTextAsync(file, text);
        var info = new FileInfo(file);
        var entry = new VfsEntry { Name = info.Name, Path = VfsPath.Local(file), Size = info.Length, LastWriteTime = info.LastWriteTime };
        await OnUi(() =>
        {
            dialogs.ShowLister(new ListerRequest([entry], 0, tools()));
            return Task.FromResult(true);
        });
    }
}
