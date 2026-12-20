using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Backup;

/// <summary>
/// One run of a backup job as a job of the queue (its progress shows like a copy's): the folders compared
/// (<see cref="BackupPlanner"/>), the plan carried out (target items moved into the versions folder or deleted, files
/// copied with their times), then the version folders past their days removed. The definition is not changed here:
/// <see cref="BackupRunner"/> writes the outcome into it.
/// </summary>
public sealed class BackupJob : FileJob
{
    private readonly ProviderRegistry _registry;
    private readonly BackupJobDefinition _definition;
    private readonly VfsPath _source;
    private readonly VfsPath _target;
    private readonly HashSet<VfsPath> _madeFolders = [];
    private int _copied;
    private int _deleted;
    private int _versioned;
    private long _bytes;

#pragma warning disable CA1863 // one translated pattern per job
    public BackupJob(ProviderRegistry registry, BackupJobDefinition definition, DateTime started)
        : base(string.Format(System.Globalization.CultureInfo.CurrentCulture, Localization.Localizer.T("Backup: {0}"), definition.Name))
#pragma warning restore CA1863
    {
        _registry = registry;
        _definition = definition.Clone();
        _source = VfsPath.Parse(definition.Source.Trim());
        _target = VfsPath.Parse(definition.Target.Trim());
        Started = started;
    }

    /// <summary>The name of the backup job this run belongs to.</summary>
    public string DefinitionName => _definition.Name;

    /// <summary>The run's start (local time; the versions folder is named after it).</summary>
    public DateTime Started { get; }

    /// <summary>The plan carried out (null until compared).</summary>
    public BackupPlan? Plan { get; private set; }

    public int Copied => _copied;

    public int Deleted => _deleted;

    public int Versioned => _versioned;

    public long BytesCopied => Interlocked.Read(ref _bytes);

    /// <summary>Old version folders removed at the end.</summary>
    public int Pruned { get; private set; }

    public override (string Source, string Target)? Route => (_source.ToDisplayString(), _target.ToDisplayString());

    /// <summary>The folders it reads and writes (the queue runs it beside jobs of other devices).</summary>
    public override IReadOnlyList<VfsPath> Places => [_source, _target];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        Progress.BeginItem(_source.ToDisplayString(), 0);
        var plan = await BackupPlanner.PlanAsync(_registry, _definition, Started, null, ct).ConfigureAwait(false);
        Plan = plan;
        Progress.SetTotals(plan.Bytes, plan.Copies);
        if (!plan.IsEmpty)
        {
            await EnsureFolderAsync(_target, ct).ConfigureAwait(false);
        }
        foreach (var step in plan.Steps)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            VfsPath target;
            try
            {
                target = Combine(_target, step.RelativePath);
            }
            catch (UnsafeEntryNameException ex)
            {
                AddError(step.RelativePath, ex.Message);
                continue;
            }
            switch (step.Kind)
            {
                case BackupStepKind.CreateFolder:
                    await WithErrorHandlingAsync(target.ToDisplayString(), () => EnsureFolderAsync(target, ct), ct).ConfigureAwait(false);
                    break;
                case BackupStepKind.Copy when step.Source is { } source:
                    await CopyAsync(source, target, ct).ConfigureAwait(false);
                    break;
                case BackupStepKind.Version when step.Target is { } old:
                    if (await WithErrorHandlingAsync(old.Path.ToDisplayString(), () => KeepVersionAsync(old, Combine(plan.VersionsFolder!, step.RelativePath), ct), ct).ConfigureAwait(false))
                    {
                        _versioned++;
                        if (step.Removal)
                        {
                            _deleted++;
                        }
                    }
                    break;
                case BackupStepKind.Delete when step.Target is { } victim:
                    if (await WithErrorHandlingAsync(victim.Path.ToDisplayString(),
                        () => _registry.Resolve(victim.Path).DeleteAsync(victim.Path, recursive: true, ct), ct).ConfigureAwait(false))
                    {
                        _deleted++;
                    }
                    break;
            }
        }
        await WithErrorHandlingAsync(_target.Combine(BackupJobDefinition.VersionsFolder).ToDisplayString(), async () =>
            Pruned = await BackupPlanner.PruneAsync(_registry, _target, _definition.KeepVersionsDays, Started, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
    }

    private static VfsPath Combine(VfsPath root, string relative)
    {
        foreach (var part in relative.Split('/'))
        {
            root = root.Combine(part);
        }
        return root;
    }

    /// <summary>Makes a folder (and its parents) unless this run made or saw it already.</summary>
    private async Task EnsureFolderAsync(VfsPath folder, CancellationToken ct)
    {
        if (_madeFolders.Contains(folder))
        {
            return;
        }
        var provider = _registry.Resolve(folder);
        if (await provider.GetEntryAsync(folder, ct).ConfigureAwait(false) is null)
        {
            await provider.CreateDirectoryAsync(folder, ct).ConfigureAwait(false);
        }
        _madeFolders.Add(folder);
    }

    /// <summary>Moves a target item into the versions folder (copied and deleted where the place cannot move it).</summary>
    private async Task KeepVersionAsync(VfsEntry old, VfsPath version, CancellationToken ct)
    {
        if (version.Parent is { } parent)
        {
            await EnsureFolderAsync(parent, ct).ConfigureAwait(false);
        }
        var provider = _registry.Resolve(old.Path);
        try
        {
            await provider.MoveAsync(old.Path, version, overwrite: true, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CrossDeviceMoveException or NotSupportedException)
        {
            await CopyTreeAsync(old, version, countProgress: false, ct).ConfigureAwait(false);
            await provider.DeleteAsync(old.Path, recursive: true, ct).ConfigureAwait(false);
        }
    }

    private async Task CopyAsync(VfsEntry source, VfsPath target, CancellationToken ct)
    {
        if (source.IsDirectory)
        {
            await WithErrorHandlingAsync(source.Path.ToDisplayString(), () => CopyTreeAsync(source, target, countProgress: true, ct), ct).ConfigureAwait(false);
            return;
        }
        Progress.BeginItem(source.Path.ToDisplayString(), source.Size);
        var ok = await WithErrorHandlingAsync(source.Path.ToDisplayString(), () => CopyFileAsync(source, target, countProgress: true, ct), ct).ConfigureAwait(false);
        if (ok)
        {
            _copied++;
            Progress.CompleteFile();
        }
        else
        {
            Progress.SkipFile(source.Size);
        }
    }

    /// <summary>A folder copied with everything in it (a type change, or a version where the place cannot move).</summary>
    private async Task CopyTreeAsync(VfsEntry source, VfsPath target, bool countProgress, CancellationToken ct)
    {
        if (!source.IsDirectory)
        {
            await CopyFileAsync(source, target, countProgress, ct).ConfigureAwait(false);
            if (countProgress)
            {
                _copied++;
            }
            return;
        }
        await EnsureFolderAsync(target, ct).ConfigureAwait(false);
        foreach (var child in await _registry.Resolve(source.Path).ListListableAsync(source.Path, ct).ConfigureAwait(false))
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            await CopyTreeAsync(child, target.Combine(child.Name), countProgress, ct).ConfigureAwait(false);
        }
    }

    private async Task CopyFileAsync(VfsEntry source, VfsPath target, bool countProgress, CancellationToken ct)
    {
        var provider = _registry.Resolve(target);
        if (target.Parent is { } parent)
        {
            await EnsureFolderAsync(parent, ct).ConfigureAwait(false);
        }
        await using (var input = await _registry.Resolve(source.Path).OpenReadAsync(source.Path, ct).ConfigureAwait(false))
        await using (var output = await provider.OpenWriteAsync(target, overwrite: true, ct).ConfigureAwait(false))
        {
            var buffer = new byte[1024 * 1024];
            int n;
            while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                if (countProgress)
                {
                    Progress.AddBytes(n);
                    Interlocked.Add(ref _bytes, n);
                }
                await ThrottleAsync(n, ct).ConfigureAwait(false);
                await CheckpointAsync(ct).ConfigureAwait(false);
            }
        }
        if (provider.Capabilities.HasFlag(ProviderCapabilities.SetTimes) && source.LastWriteTime.Year >= 1980)
        {
            await provider.SetTimesAsync(target, null, source.LastWriteTime, ct).ConfigureAwait(false);
        }
    }
}
