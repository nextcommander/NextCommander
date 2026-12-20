using NextCommander.App.Services;
using NextCommander.Core.Commands;
using NextCommander.Core.Operations;
using NextCommander.Core.Pools;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Selection pools (user's request, 5 December 2026): files and folders gathered from any places into a named pool,
/// shown in a panel (<c>pool:///name</c>) with their location, and worked on together (copy, move, pack, rename,
/// checksums ... act on the real files). In a pool F8 / Del takes items out of it (the files stay; Ctrl+Z puts them
/// back); "Delete the files..." deletes them. A drop or F5 / F6 onto a pool adds to it instead of copying.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The pools of the program (pools.json in the settings folder).</summary>
    public PoolStore Pools { get; private set; } = null!;

    private void CreatePools(string settingsFolder, ProviderRegistry registry)
    {
        Pools = new PoolStore(Path.Combine(settingsFolder, "pools.json"));
        PoolStore.Current = Pools;
        if (!registry.Providers.OfType<PoolFileSystemProvider>().Any())
        {
            registry.Register(new PoolFileSystemProvider(Pools, registry));
        }
    }

    private void RegisterPoolCommands(CommandRegistry c)
    {
        c.Register("nc_AddToPool", "Add the selected files and folders to a selection pool (parameter: its name; none: chosen)", name => AddToPoolAsync(name));
        c.Register("nc_ShowPool", "Show a selection pool in the panel (parameter: its name; none: the list of pools)", name => ShowPoolAsync(name));
        c.Register("nc_NewPool", "Make a new selection pool and show it (parameter: its name; none: asked)", name => NewPoolCommandAsync(name));
        c.Register("nc_RemoveFromPool", "Take the selected items out of the pool shown (the files stay)", _ => RemoveFromPoolAsync());
        c.Register("nc_ClearPool", "Empty the pool shown (the files stay)", _ => ClearPoolAsync());
        c.Register("nc_DeletePoolFiles", "Delete the selected files of the pool shown (to the Recycle Bin, after asking)", _ => DeletePoolFilesAsync(permanent: !_settings.DeleteToTrash));
    }

    /// <summary>The pool the active panel shows, or null.</summary>
    private string? ShownPool => PoolFileSystemProvider.PoolOf(ActivePanel.CurrentPath);

    /// <summary>The active panel shows the list of pools.</summary>
    private bool ShowsPoolList => ActivePanel.CurrentPath is { Scheme: PoolFileSystemProvider.PoolScheme } p && p.Path.Trim('/').Length == 0;

    /// <summary>
    /// Adds the marked items (else the cursor's) of the active panel to a pool: the one named, else the only one, else
    /// one chosen from a list (or a new one).
    /// </summary>
    internal async Task AddToPoolAsync(string? name, IReadOnlyList<VfsEntry>? entries = null)
    {
        entries ??= ActivePanel.GetSelectedEntries();
        if (entries.Count == 0)
        {
            return;
        }
        var pool = string.IsNullOrWhiteSpace(name) ? await ChoosePoolForAsync(entries) : await ChoosePoolAsync(name, "Add to pool");
        if (pool is null)
        {
            return;
        }
        Pools.Last = pool;
        var added = Pools.Add(pool, entries.Select(e => e.Path));
        if (added == 0)
        {
            await _dialogs.ShowMessageAsync("Add to pool", $"They are in the pool {pool} already.");
        }
        await RefreshPoolPanelsAsync();
    }

    /// <summary>
    /// A pool by name (made when it does not exist yet), or one the user chooses from the list, also when there is only
    /// one: the last used pool first (<see cref="PoolStore.Last"/>, kept in pools.json), New pool... at the end (user's request, 5 December 2026: a new pool was nowhere to
    /// be seen while there was one); null: cancelled.
    /// </summary>
    private async Task<string?> ChoosePoolAsync(string? name, string title)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            name = name.Trim().Trim('"');
            if (PoolStore.NameProblem(name) is { } problem)
            {
                await _dialogs.ShowMessageAsync(title, problem);
                return null;
            }
            return Pools.NameOf(name) ?? (Pools.Create(name) ? name : null);
        }
        var names = Pools.Names.ToList();
        if (Pools.Last is { } last)
        {
            names.Remove(last);
            names.Insert(0, last);
        }
        const string NewPool = "\u0001new";
        var items = names.Select(n => new QuickListItem(n, Pools.CountOf(n) == 1 ? "1 item" : $"{Pools.CountOf(n)} items", n)).ToList();
        items.Add(new QuickListItem("New pool...", null, NewPool));
        var chosen = await _dialogs.ShowQuickListAsync(title, items);
        if (chosen?.Item.Value is not string value)
        {
            return null;
        }
        return value == NewPool ? await NewPoolAsync() : value;
    }

    /// <summary>
    /// The Add to pool window (the user's template, 12 December 2026): the pools, the last used first, with how many of
    /// <paramref name="entries"/> each holds already, or a new pool named there; null: cancelled.
    /// </summary>
    private async Task<string?> ChoosePoolForAsync(IReadOnlyList<VfsEntry> entries)
    {
        var names = Pools.Names.ToList();
        if (Pools.Last is { } last && names.Remove(last))
        {
            names.Insert(0, last);
        }
        var paths = entries.Select(e => e.Path).ToHashSet();
        var pools = names.Select(n => new Views.Dialogs.PoolChoice(n, Pools.CountOf(n), Pools.ItemsOf(n).Count(paths.Contains),
            string.Equals(n, PoolStore.DefaultName, StringComparison.OrdinalIgnoreCase))).ToList();
        var request = new Views.Dialogs.AddToPoolRequest(
            [.. entries.Select(e => (e.Name, e.IsDirectory))], pools,
            n => PoolStore.NameProblem(n) ?? (Pools.Exists(n) ? $"A pool named {n.Trim()} exists." : null),
            "Pool " + (Pools.Names.Count + 1));
        var answer = await _dialogs.ChooseAddToPoolAsync(request);
        if (answer is null)
        {
            return null;
        }
        if (!answer.IsNew)
        {
            return answer.Pool;
        }
        return Pools.Create(answer.Pool) ? answer.Pool.Trim() : null;
    }

    /// <summary>Asks a new pool's name (until one is free) and makes it.</summary>
    private async Task<string?> NewPoolAsync()
    {
        var name = await _dialogs.PromptAsync("New pool", "Name of the pool:", "Pool " + (Pools.Names.Count + 1));
        while (name is not null && (PoolStore.NameProblem(name) ?? (Pools.Exists(name) ? $"A pool named {name.Trim()} exists." : null)) is { } problem)
        {
            name = await _dialogs.PromptAsync("New pool", problem + "\n\nName of the pool:", name);
        }
        return name is not null && Pools.Create(name) ? name.Trim() : null;
    }

    /// <summary>The pool (or, without a name, the list of pools: F7 there makes one) in the active panel.</summary>
    private Task ShowPoolAsync(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var known = Pools.NameOf(name.Trim().Trim('"'));
            return known is null
                ? _dialogs.ShowMessageAsync("Pools", $"There is no pool named {name.Trim()}.")
                : ActivePanel.NavigateAsync(PoolFileSystemProvider.PathOf(known));
        }
        return ActivePanel.NavigateAsync(PoolFileSystemProvider.Root);
    }

    /// <summary>New pool...: a pool by the name given (or asked), shown in the active panel; the next Add to pool offers it first.</summary>
    private async Task NewPoolCommandAsync(string? name)
    {
        string? made;
        if (!string.IsNullOrWhiteSpace(name))
        {
            name = name.Trim().Trim('"');
            var problem = PoolStore.NameProblem(name) ?? (Pools.Exists(name) ? $"A pool named {name} exists." : null);
            if (problem is not null)
            {
                await _dialogs.ShowMessageAsync("New pool", problem);
                return;
            }
            made = Pools.Create(name) ? name : null;
        }
        else
        {
            made = await NewPoolAsync();
        }
        if (made is not null)
        {
            Pools.Last = made;
            await RefreshPoolPanelsAsync();
            await ActivePanel.NavigateAsync(PoolFileSystemProvider.PathOf(made));
        }
    }

    /// <summary>
    /// F8 / Del in a pool: the selected items out of it (the files stay where they are; Ctrl+Z puts them back). In the
    /// list of pools: the pools themselves, after asking.
    /// </summary>
    private async Task RemoveFromPoolAsync()
    {
        if (ShowsPoolList)
        {
            await DeletePoolsAsync();
            return;
        }
        if (ShownPool is not { } pool)
        {
            return;
        }
        var entries = ActivePanel.GetSelectedEntries();
        if (entries.Count == 0)
        {
            return;
        }
        var paths = entries.Select(e => e.Path).ToList();
        var removed = Pools.Remove(pool, paths);
        if (removed > 0)
        {
            Undo.Push(new UndoStep($"Remove {removed} items from the pool {pool}", cancellation =>
            {
                Pools.Add(pool, paths);
                _ = RefreshPoolPanelsAsync();
                return Task.FromResult(new UndoResult(paths.Count, []));
            })
            {
                Plan = [Core.Localization.Localizer.T($"{removed} items go back into the pool {pool}.")],
                Files = [.. paths.Select(p => p.ToDisplayString())],
            });
        }
        await RefreshPoolPanelsAsync();
    }

    /// <summary>F8 in the list of pools: the marked pools go (asked); their files stay where they are.</summary>
    private async Task DeletePoolsAsync()
    {
        var pools = ActivePanel.GetSelectedEntries().Select(e => PoolFileSystemProvider.PoolOf(e.Path)).OfType<string>().ToList();
        if (pools.Count == 0)
        {
            return;
        }
        var question = pools.Count == 1
            ? $"Delete the pool \"{pools[0]}\"? The files in it stay where they are."
            : $"Delete {pools.Count} pools? The files in them stay where they are.";
        if (!await _dialogs.ConfirmAsync("Delete pools", question, "Delete"))
        {
            return;
        }
        foreach (var pool in pools)
        {
            Pools.Delete(pool);
        }
        await RefreshPoolPanelsAsync();
    }

    /// <summary>Empties the pool shown, after asking.</summary>
    private async Task ClearPoolAsync()
    {
        if (ShownPool is not { } pool || Pools.CountOf(pool) == 0)
        {
            return;
        }
        if (await _dialogs.ConfirmAsync("Empty the pool", $"Take every item out of the pool {pool}? The files stay where they are.", "Empty"))
        {
            Pools.Clear(pool);
            await RefreshPoolPanelsAsync();
        }
    }

    /// <summary>"Delete the files..." (and Shift+Del) in a pool: the real files deleted after asking; they leave the pool.</summary>
    private async Task DeletePoolFilesAsync(bool permanent)
    {
        if (ShownPool is not { } pool)
        {
            await DeleteAsync(permanent);
            return;
        }
        var paths = ActivePanel.GetSelectedEntries().Select(e => e.Path).ToList();
        await DeleteAsync(permanent, askAlways: true);
        // what is gone leaves the pool (a listing drops it too; said here at once)
        var gone = new List<VfsPath>();
        foreach (var path in paths)
        {
            try
            {
                if (await _registry.Resolve(path).GetEntryAsync(path, CancellationToken.None) is null)
                {
                    gone.Add(path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                // not reachable now: kept
            }
        }
        Pools.Remove(pool, gone);
        await RefreshPoolPanelsAsync();
    }

    /// <summary>F5 / F6 or a drop onto a pool: the files are added to it, not copied; true when the target was a pool.</summary>
    private async Task<bool> AddToPoolInsteadAsync(VfsPath target, IReadOnlyList<VfsEntry> sources)
    {
        if (target.Scheme != PoolFileSystemProvider.PoolScheme)
        {
            return false;
        }
        await AddToPoolAsync(PoolFileSystemProvider.PoolOf(target), sources);
        return true;
    }

    /// <summary>The panels showing a pool or the list of pools read it again.</summary>
    private async Task RefreshPoolPanelsAsync()
    {
        foreach (var panel in LeftSide.Tabs.Concat(RightSide.Tabs).Where(p => p.CurrentPath?.Scheme == PoolFileSystemProvider.PoolScheme))
        {
            await panel.RefreshAsync();
        }
    }

    /// <summary>A copy, move or multi-rename that finished: moved and renamed items stay in their pools under their new paths.</summary>
    private void CarryPools(FileJob job)
    {
        switch (job)
        {
            case CopyMoveJob { IsMove: true } move:
                foreach (var done in move.Done.Where(d => d.Kind is CopyMoveDoneKind.File or CopyMoveDoneKind.Directory && !d.KeptSource))
                {
                    Pools.Moved(done.Source, done.Target);
                }
                break;
            case Core.Rename.MultiRenameJob rename:
                foreach (var (from, to) in rename.Done)
                {
                    Pools.Moved(from, to);
                }
                break;
        }
    }
}
