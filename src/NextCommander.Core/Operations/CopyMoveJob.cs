using NextCommander.Core.Matching;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Operations;

public sealed record CopyOptions
{
    public ConflictPolicy ConflictPolicy { get; init; } = ConflictPolicy.Ask;

    /// <summary>Re-read source and target after copying and compare hashes.</summary>
    public bool Verify { get; init; }

    /// <summary>
    /// A smaller target file whose end matches the source at the same place is a copy cut off (the program ended while
    /// copying): the rest is added to it instead of asking (local targets; the crash session restore; user's request, 20
    /// December 2026). A failed resumed copy keeps what it has.
    /// </summary>
    public bool ResumePartial { get; init; }

    public bool PreserveTimestamps { get; init; } = true;

    /// <summary>Copy read-only/hidden/system attributes (Windows) and permission bits (Unix).</summary>
    public bool PreserveAttributes { get; init; } = true;

    /// <summary>Recreate symbolic links to files as links instead of copying the target's content.
    /// Directory links are always recreated as links (never followed).</summary>
    public bool CopyFileLinksAsLinks { get; init; }

    /// <summary>Only files/subdirectories matching this mask are copied.</summary>
    public WildcardMatcher? Filter { get; init; }

    /// <summary>Name mask applied to every file, e.g. "*.bak".</summary>
    public string? TargetNameMask { get; init; }

    /// <summary>Explicit new name when exactly one item is copied (F5 with a file name as target).</summary>
    public string? SingleTargetName { get; init; }

    public int BufferSize { get; init; } = 1024 * 1024;

    /// <summary>Files from this size are written straight to a local disk (write-through, no system cache); 0 = never.</summary>
    public long BigFileThreshold { get; init; }

    /// <summary>Buffer of the big file mode.</summary>
    public int BigFileBufferSize { get; init; } = 10 * 1024 * 1024;

    /// <summary>Paths (drive roots, folders) read and written in small blocks (compatibility mode for troublesome drives).</summary>
    public IReadOnlyList<string> CompatibilityPaths { get; init; } = [];

    /// <summary>A file unpacked with a wrong check sum (damaged archive) is kept instead of deleted.</summary>
    public bool KeepDamagedFiles { get; init; }

    /// <summary>Ask before overwriting read-only targets even when the policy overwrites.</summary>
    public bool ConfirmReadOnlyOverwrite { get; init; }

    /// <summary>Ask before overwriting hidden / system targets even when the policy overwrites.</summary>
    public bool ConfirmHiddenOverwrite { get; init; }

    /// <summary>Files extracted from an archive that came from the internet inherit its mark (Zone.Identifier / quarantine).</summary>
    public bool PropagateMarkOfTheWeb { get; init; } = true;

    /// <summary>Windows: the access rules (NTFS permissions) of local files and folders are copied too (the copy dialog's check box).</summary>
    public bool CopyPermissions { get; init; }

    /// <summary>A source file that cannot be opened for reading is skipped (listed as an error) without asking.</summary>
    public bool SkipUnreadable { get; init; }

    /// <summary>Initial speed limit in bytes per second (0: unlimited); can be changed later via <see cref="FileJob.SpeedLimit"/>.</summary>
    public long SpeedLimit { get; init; }

    /// <summary>Keep paths relative to this directory (copying from branch view / search results):
    /// <c>base/a/b.txt</c> goes to <c>target/a/b.txt</c> instead of <c>target/b.txt</c>.</summary>
    public VfsPath? RelativeBase { get; init; }

    /// <summary>
    /// A big file going between this computer and an SSH server whose older version is in the way is brought up to date
    /// by sending only its changed blocks (<see cref="IDeltaTransfer"/>: rsync on both sides); else the normal copy.
    /// </summary>
    public bool DeltaTransfer { get; init; }

    /// <summary>The delta copy is tried for files from this size (both the source and the target in the way).</summary>
    public long DeltaThreshold { get; init; } = 8 * 1024 * 1024;
}

/// <summary>What a done step of a copy / move is (for undoing it).</summary>
public enum CopyMoveDoneKind
{
    /// <summary>A file (or a file link) arrived at its target.</summary>
    File,

    /// <summary>A folder: moved as a whole (<see cref="CopyMoveDone.Whole"/>) or made in the target.</summary>
    Directory,

    /// <summary>A file that was in the way was renamed (Source: its name before, Target: its name now).</summary>
    TargetRenamedAside,
}

/// <summary>
/// A done step of a copy / move, in the order done: <paramref name="Source"/> ended at <paramref name="Target"/>.
/// <paramref name="Overwrote"/>: a file at the target was overwritten (it cannot be brought back); <paramref name="Whole"/>:
/// the entry went as one (a file, or a folder moved by renaming it); a folder not whole was made (<paramref name="Created"/>)
/// or already there.
/// </summary>
public sealed record CopyMoveDone(CopyMoveDoneKind Kind, VfsPath Source, VfsPath Target, bool Overwrote = false, bool Whole = true, bool Created = true)
{
    /// <summary>A file moved whose source could not be removed: undone like a copy.</summary>
    public bool KeptSource { get; init; }
}

/// <summary>Copies or moves entries between any two providers.</summary>
public sealed class CopyMoveJob : FileJob
{
    private readonly List<CopyMoveDone> _done = [];

    /// <summary>What was done, in order (the main window's undo uses it; the user's request, 23 November 2026).</summary>
    public IReadOnlyList<CopyMoveDone> Done
    {
        get
        {
            lock (_done)
            {
                return [.. _done];
            }
        }
    }

    /// <inheritdoc/>
    public override void ReleaseRecords()
    {
        lock (_done)
        {
            _done.Clear();
            _done.Capacity = 0;
        }
    }

    private void Record(CopyMoveDone done)
    {
        lock (_done)
        {
            _done.Add(done);
        }
    }

    private readonly ProviderRegistry _registry;
    private readonly IReadOnlyList<VfsEntry> _sources;
    private readonly VfsPath _targetDirectory;
    private readonly bool _move;
    private readonly CopyOptions _options;
    private ConflictPolicy _policy;

    public CopyMoveJob(ProviderRegistry registry, IReadOnlyList<VfsEntry> sources, VfsPath targetDirectory, bool move, CopyOptions? options = null)
        : base(move ? "Move" : "Copy")
    {
        _registry = registry;
        _sources = sources;
        _targetDirectory = targetDirectory;
        _move = move;
        _options = options ?? new CopyOptions();
        _policy = _options.ConflictPolicy;
        SpeedLimit.BytesPerSecond = _options.SpeedLimit;
    }

    public bool IsMove => _move;

    private CancellationTokenSource? _fileCts;

    public override bool CanSkipFile => true;

    public override void SkipCurrentFile()
    {
        try
        {
            _fileCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // the file just ended
        }
    }

    public override (string Source, string Target)? Route =>
        (_sources.Count > 0 && _sources[0].Path.Parent is { } parent ? parent.ToDisplayString() : string.Empty, _targetDirectory.ToDisplayString());

    public VfsPath TargetDirectory => _targetDirectory;

    public override IReadOnlyList<VfsPath> Places =>
        [.. _sources.Select(s => s.Path.Parent ?? s.Path).Distinct(), _targetDirectory];

    /// <summary>The entries copied / moved.</summary>
    public IReadOnlyList<VfsEntry> Sources => _sources;

    private sealed record PlanItem(VfsEntry Source, VfsPath Destination);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var target = _registry.Resolve(_targetDirectory);
        var plan = new List<PlanItem>();
        var movedDirectories = new List<VfsEntry>();

        foreach (var source in _sources)
        {
            if (source.IsDirectory && !source.IsLink && _targetDirectory.IsSameOrUnder(source.Path))
            {
                throw new InvalidOperationException($"Cannot copy '{source.Name}' into itself.");
            }
        }

        // Phase 1: fast whole-directory renames (move inside one provider), then build the plan.
        foreach (var source in _sources)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            VfsPath destination;
            try
            {
                destination = _targetDirectory.Combine(MapTopLevelName(source));
            }
            catch (UnsafeEntryNameException ex)
            {
                AddError(source.Path.ToDisplayString(), ex.Message);
                Progress.AddCounted(0, 1);
                Progress.CompleteFile();
                continue;
            }
            var sourceProvider = _registry.Resolve(source.Path);
            if (_options.RelativeBase is not null && destination.Parent is { } destinationParent && destinationParent != _targetDirectory)
            {
                await WithErrorHandlingAsync(destinationParent.ToDisplayString(),
                    () => target.CreateDirectoryAsync(destinationParent, ct), ct).ConfigureAwait(false);
            }

            // Copy into the same folder with "auto rename": duplicate as "name (2).ext" (Explorer-style paste).
            if (destination == source.Path && !_move && _policy == ConflictPolicy.AutoRenameSource)
            {
                var parentDir = destination.Parent ?? _targetDirectory;
                destination = parentDir.Combine(await ConflictNaming.NextFreeNameAsync(source.Name, source.IsDirectory,
                    async n => await target.GetEntryAsync(parentDir.Combine(n), ct).ConfigureAwait(false) is not null).ConfigureAwait(false));
            }

            // Case-only rename ("a.txt" -> "A.txt") on a case-insensitive file system.
            if (destination == source.Path)
            {
                if (_move && !string.Equals(destination.Name, source.Name, StringComparison.Ordinal))
                {
                    if (await WithErrorHandlingAsync(source.Name,
                        () => sourceProvider.MoveAsync(source.Path, destination, overwrite: false, ct), ct).ConfigureAwait(false))
                    {
                        Record(new CopyMoveDone(source.IsDirectory ? CopyMoveDoneKind.Directory : CopyMoveDoneKind.File, source.Path, destination));
                    }
                }
                else if (!_move)
                {
                    AddError(source.Name, "Cannot copy a file onto itself.");
                }
                Progress.AddCounted(0, 1);
                Progress.CompleteFile();
                continue;
            }

            if (_move && source.IsDirectory && CanRename(sourceProvider, target)
                && await target.GetEntryAsync(destination, ct).ConfigureAwait(false) is null)
            {
                try
                {
                    await sourceProvider.MoveAsync(source.Path, destination, overwrite: false, ct).ConfigureAwait(false);
                    Record(new CopyMoveDone(CopyMoveDoneKind.Directory, source.Path, destination));
                    Progress.AddCounted(0, 1);
                    Progress.CompleteFile();
                    continue;
                }
                catch (CrossDeviceMoveException)
                {
                    // fall back to copy + delete
                }
            }

            await CollectAsync(source, destination, plan, depth: 0, ct).ConfigureAwait(false);
        }
        Progress.SetTotals(plan.Where(p => !p.Source.IsDirectory).Sum(p => p.Source.Size), plan.Count(p => !p.Source.IsDirectory));

        // Phase 2: execute.
        foreach (var item in plan)
        {
            await CheckpointAsync(ct).ConfigureAwait(false);
            if (StopAfterCurrentFile)
            {
                throw new OperationCanceledException("Stopped after current file.");
            }

            if (item.Source.IsDirectory)
            {
                await CreateDirectoryAsync(target, item, ct).ConfigureAwait(false);
                if (_move)
                {
                    movedDirectories.Add(item.Source);
                }
            }
            else
            {
                await CopyFileAsync(target, item, ct).ConfigureAwait(false);
            }
        }

        // Phase 3: remove now-empty source directories (deepest first).
        if (_move)
        {
            foreach (var dir in movedDirectories.AsEnumerable().Reverse())
            {
                var provider = _registry.Resolve(dir.Path);
                try
                {
                    await provider.DeleteAsync(dir.Path, recursive: false, ct).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // Not empty: something was skipped; keep it.
                }
            }
        }
    }

    private string MapTopLevelName(VfsEntry source)
    {
        if (_sources.Count == 1 && !string.IsNullOrEmpty(_options.SingleTargetName))
        {
            return _options.SingleTargetName;
        }
        if (_options.RelativeBase is { } baseDir && source.Path.Parent is { } parent
            && parent.GetRelativeTo(baseDir) is { Length: > 0 } relativeDir)
        {
            return relativeDir + "/" + MapName(source);
        }
        return MapName(source);
    }

    private string MapName(VfsEntry source) =>
        !source.IsDirectory && RenameMask.IsMask(_options.TargetNameMask)
            ? RenameMask.Apply(source.Name, _options.TargetNameMask!)
            : source.Name;

    private static bool CanRename(IFileSystemProvider source, IFileSystemProvider target) =>
        ReferenceEquals(source, target) && source.Capabilities.HasFlag(ProviderCapabilities.Rename);

    private async Task CollectAsync(VfsEntry source, VfsPath destination, List<PlanItem> plan, int depth, CancellationToken ct)
    {
        await CheckpointAsync(ct).ConfigureAwait(false);
        var filter = _options.Filter;
        if (!source.IsDirectory)
        {
            if (filter is null || filter.MatchesFile(source.Name))
            {
                plan.Add(new PlanItem(source, destination));
                Progress.AddCounted(source.Size, 1);
            }
            return;
        }

        if (depth > 0 && filter is not null && !filter.MatchesDirectory(source.Name))
        {
            return;
        }
        plan.Add(new PlanItem(source, destination));
        if (source.IsLink)
        {
            return; // copied as a link, never followed (avoids loops)
        }

        IReadOnlyList<VfsEntry> children = [];
        var provider = _registry.Resolve(source.Path);
        await WithErrorHandlingAsync(source.Path.ToDisplayString(), async () =>
            children = await provider.ListAsync(source.Path, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

        foreach (var child in children)
        {
            VfsPath childDestination;
            try
            {
                childDestination = destination.Combine(child.IsDirectory ? child.Name : MapName(child));
            }
            catch (UnsafeEntryNameException ex)
            {
                AddError(child.Path.ToDisplayString(), ex.Message);
                continue;
            }
            await CollectAsync(child, childDestination, plan, depth + 1, ct).ConfigureAwait(false);
        }
    }

    private static bool MayRecreateLink(VfsEntry source) => source.Path.IsLocal || EntryNames.IsSafeLinkTarget(source.LinkTarget);

    private async Task CreateDirectoryAsync(IFileSystemProvider target, PlanItem item, CancellationToken ct)
    {
        var display = item.Destination.ToDisplayString();
        if (item.Source.IsLink && item.Source.LinkTarget is not null && target is ILinkSupport links)
        {
            if (!MayRecreateLink(item.Source))
            {
                AddError(item.Source.Path.ToDisplayString(), $"The link points to '{item.Source.LinkTarget}', outside its folder, and is not recreated.");
                return;
            }
            await WithErrorHandlingAsync(display, async () =>
            {
                if (await target.GetEntryAsync(item.Destination, ct).ConfigureAwait(false) is null)
                {
                    await links.CreateSymbolicLinkAsync(item.Destination, item.Source.LinkTarget, isDirectory: true, ct).ConfigureAwait(false);
                    Record(new CopyMoveDone(CopyMoveDoneKind.File, item.Source.Path, item.Destination));
                }
            }, ct).ConfigureAwait(false);
            return;
        }

        await WithErrorHandlingAsync(display, async () =>
        {
            var existed = await target.GetEntryAsync(item.Destination, ct).ConfigureAwait(false) is not null;
            await target.CreateDirectoryAsync(item.Destination, ct).ConfigureAwait(false);
            Record(new CopyMoveDone(CopyMoveDoneKind.Directory, item.Source.Path, item.Destination, Whole: false, Created: !existed));
            if (_options.PreserveTimestamps)
            {
                await TrySetTimesAsync(target, item.Destination, item.Source, ct).ConfigureAwait(false);
            }
            if (_options.PreserveAttributes && item.Source.UnixMode is not null)
            {
                await TrySetAttributesAsync(target, item.Destination, item.Source, ct).ConfigureAwait(false);
            }
        }, ct).ConfigureAwait(false);
        CopyPermissionsOf(item.Source.Path, item.Destination, directory: true);
        Tags.TagStore.Current?.FileCopied(item.Source.Path, item.Destination);
    }

    /// <summary>The NTFS access rules of a local source onto its local copy (Copy NTFS permissions); a failure is listed, the copy stays.</summary>
    private void CopyPermissionsOf(VfsPath source, VfsPath destination, bool directory)
    {
        if (!_options.CopyPermissions || !OperatingSystem.IsWindows() || !source.IsLocal || !destination.IsLocal)
        {
            return;
        }
        try
        {
            // only the sections marked as changed are written: the rules go over as text into a new object
            const System.Security.AccessControl.AccessControlSections access = System.Security.AccessControl.AccessControlSections.Access;
            if (directory)
            {
                var rules = new System.Security.AccessControl.DirectorySecurity();
                rules.SetSecurityDescriptorSddlForm(new DirectoryInfo(source.Path).GetAccessControl(access).GetSecurityDescriptorSddlForm(access), access);
                new DirectoryInfo(destination.Path).SetAccessControl(rules);
            }
            else
            {
                var rules = new System.Security.AccessControl.FileSecurity();
                rules.SetSecurityDescriptorSddlForm(new FileInfo(source.Path).GetAccessControl(access).GetSecurityDescriptorSddlForm(access), access);
                new FileInfo(destination.Path).SetAccessControl(rules);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Security.AccessControl.PrivilegeNotHeldException or PlatformNotSupportedException)
        {
            AddError(destination.ToDisplayString(), "Could not copy the permissions: " + ex.Message);
        }
    }

    private enum Resolution
    {
        Overwrite,
        Skip,
        AutoRename,
        RenameTo,
        RenameTarget,
    }

    private bool _protectedOverwriteAll;

    private async Task<(Resolution Resolution, string? NewName)> ResolveConflictAsync(VfsEntry source, VfsEntry existing, CancellationToken ct)
    {
        var targetOlder = existing.LastWriteTime < source.LastWriteTime;
        // read-only / hidden / system targets: asked even when the policy would overwrite (until "all" was answered once)
        var wouldOverwrite = _policy switch
        {
            ConflictPolicy.Overwrite => true,
            ConflictPolicy.OverwriteOlder => targetOlder,
            ConflictPolicy.OverwriteSmaller => source.Size > existing.Size,
            ConflictPolicy.OverwriteLarger => source.Size < existing.Size,
            _ => false,
        };
        var isProtected = !_protectedOverwriteAll && wouldOverwrite
            && ((_options.ConfirmReadOnlyOverwrite && (existing.Attributes & EntryAttributes.ReadOnly) != 0)
                || (_options.ConfirmHiddenOverwrite && (existing.IsHidden || existing.IsSystem)));
        switch (isProtected ? ConflictPolicy.Ask : _policy)
        {
            case ConflictPolicy.Overwrite:
                return (Resolution.Overwrite, null);
            case ConflictPolicy.Skip:
                return (Resolution.Skip, null);
            case ConflictPolicy.OverwriteOlder:
                return (targetOlder ? Resolution.Overwrite : Resolution.Skip, null);
            case ConflictPolicy.AutoRenameSource:
                return (Resolution.AutoRename, null);
            case ConflictPolicy.RenameOlderTarget:
                return (targetOlder ? Resolution.RenameTarget : Resolution.Skip, null);
            case ConflictPolicy.AutoRenameTarget:
                return (Resolution.RenameTarget, null);
            case ConflictPolicy.OverwriteSmaller:
            case ConflictPolicy.OverwriteLarger:
                return (wouldOverwrite ? Resolution.Overwrite : Resolution.Skip, null);
        }

        Progress.StopClock();
        ConflictResponse response;
        try
        {
            response = await Interaction.ResolveConflictAsync(new ConflictRequest(source, existing), ct).ConfigureAwait(false);
        }
        finally
        {
            Progress.ResumeClock();
        }

        if (isProtected && response.ApplyToAll)
        {
            _protectedOverwriteAll = true;
        }
        if (response.ApplyToAll)
        {
            _policy = response.Action switch
            {
                ConflictAction.Overwrite => ConflictPolicy.Overwrite,
                ConflictAction.Skip => ConflictPolicy.Skip,
                ConflictAction.OverwriteOlder => ConflictPolicy.OverwriteOlder,
                ConflictAction.AutoRename => ConflictPolicy.AutoRenameSource,
                _ => _policy,
            };
        }

        return response.Action switch
        {
            ConflictAction.Overwrite => (Resolution.Overwrite, null),
            ConflictAction.Skip => (Resolution.Skip, null),
            ConflictAction.OverwriteOlder => (targetOlder ? Resolution.Overwrite : Resolution.Skip, null),
            ConflictAction.AutoRename => (Resolution.AutoRename, null),
            ConflictAction.RenameTo when !string.IsNullOrWhiteSpace(response.NewName) => (Resolution.RenameTo, response.NewName),
            _ => throw new OperationCanceledException("Cancelled by user."),
        };
    }

    private async Task CopyFileAsync(IFileSystemProvider target, PlanItem item, CancellationToken ct)
    {
        var source = item.Source;
        var destination = item.Destination;
        var sourceProvider = _registry.Resolve(source.Path);
        var overwrite = false;
        long resumeFrom = 0;
        VfsEntry? replaced = null; // the file overwritten (an older version: a delta copy may update it)

        // Resolve name conflicts (loop because "rename to" may hit another existing file).
        for (var guard = 0; guard < 100; guard++)
        {
            var existing = await target.GetEntryAsync(destination, ct).ConfigureAwait(false);
            if (existing is null)
            {
                break;
            }
            if (existing.Path == source.Path)
            {
                if (_move)
                {
                    Progress.SkipFile(source.Size);
                    return; // moving onto itself is a no-op
                }
                AddError(source.Name, "Cannot copy a file onto itself.");
                Progress.SkipFile(source.Size);
                return;
            }
            if (existing.IsDirectory)
            {
                AddError(source.Name, "A directory with the same name exists in the target.");
                Progress.SkipFile(source.Size);
                return;
            }

            if (_options.ResumePartial && await ResumableLengthAsync(sourceProvider, target, source, existing, ct).ConfigureAwait(false) is var partial && partial > 0)
            {
                resumeFrom = partial;
                break;
            }
            var (resolution, newName) = await ResolveConflictAsync(source, existing, ct).ConfigureAwait(false);
            var parent = destination.Parent ?? _targetDirectory;
            switch (resolution)
            {
                case Resolution.Skip:
                    Progress.SkipFile(source.Size);
                    AddSkipped(source.Path.ToDisplayString());
                    return;
                case Resolution.Overwrite:
                    overwrite = true;
                    replaced = existing;
                    break;
                case Resolution.AutoRename:
                    destination = parent.Combine(await ConflictNaming.NextFreeNameAsync(destination.Name, false,
                        async n => await target.GetEntryAsync(parent.Combine(n), ct).ConfigureAwait(false) is not null).ConfigureAwait(false));
                    continue;
                case Resolution.RenameTo:
                    destination = parent.Combine(newName!);
                    continue;
                case Resolution.RenameTarget:
                    var renamed = parent.Combine(await ConflictNaming.NextFreeNameAsync(destination.Name, false,
                        async n => await target.GetEntryAsync(parent.Combine(n), ct).ConfigureAwait(false) is not null).ConfigureAwait(false));
                    await target.MoveAsync(destination, renamed, overwrite: false, ct).ConfigureAwait(false);
                    Record(new CopyMoveDone(CopyMoveDoneKind.TargetRenamedAside, destination, renamed));
                    continue;
            }
            break;
        }

        // File symlink recreated as a link.
        if (_options.CopyFileLinksAsLinks && source.IsLink && source.LinkTarget is not null && target is ILinkSupport fileLinks && MayRecreateLink(source)
            && !(_move && CanRename(sourceProvider, target)))
        {
            var linked = await WithErrorHandlingAsync(destination.ToDisplayString(), async () =>
            {
                if (overwrite)
                {
                    await target.DeleteAsync(destination, recursive: false, ct).ConfigureAwait(false);
                }
                await fileLinks.CreateSymbolicLinkAsync(destination, source.LinkTarget, isDirectory: false, ct).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
            var linkDone = linked;
            if (linked && _move)
            {
                linkDone = await WithErrorHandlingAsync(source.Path.ToDisplayString(),
                    () => sourceProvider.DeleteAsync(source.Path, recursive: false, ct), ct).ConfigureAwait(false);
            }
            if (linkDone)
            {
                Record(new CopyMoveDone(CopyMoveDoneKind.File, source.Path, destination, overwrite));
            }
            Progress.SkipFile(source.Size);
            return;
        }

        // Same provider move: rename instead of copying data.
        if (_move && CanRename(sourceProvider, target))
        {
            try
            {
                if (await WithErrorHandlingAsync(source.Name, () =>
                    sourceProvider.MoveAsync(source.Path, destination, overwrite, ct), ct).ConfigureAwait(false))
                {
                    Record(new CopyMoveDone(CopyMoveDoneKind.File, source.Path, destination, overwrite));
                }
                Progress.SkipFile(source.Size);
                return;
            }
            catch (CrossDeviceMoveException)
            {
                // copy + delete below
            }
        }

        Progress.BeginItem(source.Name, source.Size);
        long attemptBytes = 0;
        byte[]? sourceDigest = null;
        string? unreadable = null;
        // "Skip file" cancels this token only: the partial copy is deleted and the job goes on with the next file
        using var fileCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _fileCts = fileCts;
        var outerCt = ct;
        ct = fileCts.Token;
        var errorsBefore = Errors.Count;
        bool copied;
        try
        {
            copied = await TryDeltaCopyAsync().ConfigureAwait(false) || await CopyContentAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!outerCt.IsCancellationRequested && fileCts.IsCancellationRequested)
        {
            Progress.AddBytes(-attemptBytes);
            Progress.SkipFile(source.Size);
            AddSkipped(source.Path.ToDisplayString());
            return;
        }
        finally
        {
            _fileCts = null;
        }
        ct = outerCt;

        // Only the changed blocks of a big file whose older version is in the way (rsync over SSH); false: copied normally.
        async Task<bool> TryDeltaCopyAsync()
        {
            if (DeltaRequestFor(sourceProvider, target, source, destination, replaced, overwrite) is not { } delta)
            {
                return false;
            }
            long reported = 0;
            DeltaCopyResult result;
            try
            {
                result = await delta.Transfer.TryDeltaCopyAsync(delta.Request, done =>
                {
                    var add = done - Interlocked.Read(ref reported);
                    if (add > 0)
                    {
                        Interlocked.Add(ref reported, add);
                        Interlocked.Add(ref attemptBytes, add);
                        Progress.AddBytes(add);
                    }
                }, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException
                or System.ComponentModel.Win32Exception)
            {
                result = DeltaCopyResult.NotDone(ex.Message);
            }
            if (!result.Done)
            {
                Progress.AddBytes(-Interlocked.Exchange(ref attemptBytes, 0)); // the normal copy counts the file again
                return false;
            }
            if (source.Size > reported)
            {
                Interlocked.Add(ref attemptBytes, source.Size - reported);
                Progress.AddBytes(source.Size - reported);
            }
            return true;
        }

        Task<bool> CopyContentAsync() => WithErrorHandlingAsync(source.Path.ToDisplayString(), async () =>
        {
            Progress.AddBytes(-attemptBytes);
            attemptBytes = 0;
            var outputCreated = false;
            Stream opened;
            try
            {
                opened = await sourceProvider.OpenReadAsync(source.Path, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (_options.SkipUnreadable && ex is IOException or UnauthorizedAccessException)
            {
                unreadable = ex.Message; // skipped without asking (Skip all which cannot be opened for reading)
                return;
            }
            try
            {
                await using var input = opened;
                if (_options.PreserveTimestamps && target is IUploadTimeSupport uploadTime && source.LastWriteTime.Year >= 1980)
                {
                    uploadTime.PrepareUpload(destination, source.LastWriteTime);
                }
                var compatible = IsCompatibilityPath(source.Path) || IsCompatibilityPath(destination);
                var big = !compatible && _options.BigFileThreshold > 0 && source.Size >= _options.BigFileThreshold && destination.IsLocal;
                await using var output = resumeFrom > 0
                    ? destination.IsLocal ? OpenForResume(destination.Path, resumeFrom)
                        : await ((IResumableWrites)target).OpenWriteAfterAsync(destination, resumeFrom, ct).ConfigureAwait(false)
                    : big
                    ? new FileStream(destination.Path, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write, FileShare.None, 1,
                        FileOptions.WriteThrough | FileOptions.SequentialScan)
                    : await target.OpenWriteAsync(destination, overwrite, ct).ConfigureAwait(false);
                outputCreated = true;
                var buffer = new byte[compatible ? CompatibilityBufferSize : big ? Math.Max(64 * 1024, _options.BigFileBufferSize) : Math.Max(4096, _options.BufferSize)];
                // Verification hashes the source while copying (BLAKE3), so only the target is read again.
                using var hasher = _options.Verify ? new Tools.Checksums.Blake3Hasher() : null;
                // a resumed copy: the part there is read past (hashed when verifying), the rest written after it
                var skip = resumeFrom;
                if (skip > 0 && hasher is null && input.CanSeek)
                {
                    input.Seek(skip, SeekOrigin.Begin);
                    skip = 0;
                }
                attemptBytes += resumeFrom;
                Progress.AddBytes(resumeFrom);
                int read;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await CheckpointAsync(ct).ConfigureAwait(false);
                    var start = 0;
                    if (skip > 0)
                    {
                        start = (int)Math.Min(skip, read);
                        hasher?.Append(buffer.AsSpan(0, start));
                        skip -= start;
                        if (start == read)
                        {
                            continue;
                        }
                    }
                    var written = read - start;
                    await output.WriteAsync(buffer.AsMemory(start, written), ct).ConfigureAwait(false);
                    hasher?.Append(buffer.AsSpan(start, written));
                    attemptBytes += written;
                    Progress.AddBytes(written);
                    await ThrottleAsync(written, ct).ConfigureAwait(false);
                }
                sourceDigest = hasher?.Digest();
            }
            catch (Exception ex) when (outputCreated)
            {
                // Only remove a partial file we created/truncated ourselves (a damaged one stays when wanted).
                if (resumeFrom == 0 && !(_options.KeepDamagedFiles && ex is InvalidDataException))
                {
                    await TryDeleteAsync(target, destination).ConfigureAwait(false);
                }
                throw;
            }
        }, ct);

        if (!copied || unreadable is not null)
        {
            if (unreadable is not null)
            {
                AddError(source.Path.ToDisplayString(), unreadable);
            }
            Progress.AddBytes(-attemptBytes);
            var errors = Errors;
            if (errors.Count > errorsBefore)
            {
                Progress.FailItem(errors[^1].Message);
            }
            Progress.SkipFile(source.Size);
            return;
        }

        if (_options.PropagateMarkOfTheWeb && destination.IsLocal && source.Path.Container is not null && source.Path.LocalAnchor is { IsLocal: true } archive)
        {
            Tools.MarkOfTheWeb.Propagate(archive.Path, destination.Path);
        }
        if (_options.PreserveTimestamps)
        {
            await TrySetTimesAsync(target, destination, source, ct).ConfigureAwait(false);
        }
        if (_options.PreserveAttributes)
        {
            await TrySetAttributesAsync(target, destination, source, ct).ConfigureAwait(false);
        }
        CopyPermissionsOf(source.Path, destination, directory: false);
        Tags.TagStore.Current?.FileCopied(source.Path, destination); // Finder's tags live in the file

        if (_options.Verify && !await VerifyAsync(sourceDigest, target, destination, ct).ConfigureAwait(false))
        {
            AddError(source.Name, "Verification failed: target differs from source.");
            Progress.CompleteFile();
            return; // never delete the source of a failed move
        }

        var done = true;
        if (_move)
        {
            done = await WithErrorHandlingAsync(source.Path.ToDisplayString(),
                () => sourceProvider.DeleteAsync(source.Path, recursive: false, ct), ct).ConfigureAwait(false);
        }
        if (done)
        {
            Record(new CopyMoveDone(CopyMoveDoneKind.File, source.Path, destination, overwrite));
        }
        else
        {
            // moved but its source stayed: as far as undo goes, a copy
            Record(new CopyMoveDone(CopyMoveDoneKind.File, source.Path, destination, overwrite) { KeptSource = true });
        }
        Progress.CompleteFile();
    }

    /// <summary>
    /// The delta copy of a file, when one may be tried: the option on, no verification (it needs the hash of the data read
    /// while copying), an older version overwritten, both big enough, one side a plain local file and the other a file of a
    /// provider that can (<see cref="IDeltaTransfer"/>), neither in the compatibility mode.
    /// </summary>
    private (IDeltaTransfer Transfer, DeltaCopyRequest Request)? DeltaRequestFor(IFileSystemProvider sourceProvider, IFileSystemProvider target,
        VfsEntry source, VfsPath destination, VfsEntry? replaced, bool overwrite)
    {
        if (!_options.DeltaTransfer || _options.Verify || !overwrite || replaced is null || source.IsLink || replaced.IsLink
            || source.Size < _options.DeltaThreshold || replaced.Size < _options.DeltaThreshold
            || IsCompatibilityPath(source.Path) || IsCompatibilityPath(destination))
        {
            return null;
        }
        DeltaCopyRequest request;
        IDeltaTransfer transfer;
        if (source.Path.IsLocal && !destination.IsLocal && target is IDeltaTransfer upload)
        {
            transfer = upload;
            request = new DeltaCopyRequest(source.Path.Path, destination, DeltaDirection.Upload);
        }
        else if (destination.IsLocal && !source.Path.IsLocal && sourceProvider is IDeltaTransfer download)
        {
            transfer = download;
            request = new DeltaCopyRequest(destination.Path, source.Path, DeltaDirection.Download);
        }
        else
        {
            return null;
        }
        return (transfer, request with { PreserveTimes = _options.PreserveTimestamps, BytesPerSecond = SpeedLimit.BytesPerSecond, IsPaused = () => Pause.IsPaused });
    }

    private static async Task TrySetTimesAsync(IFileSystemProvider provider, VfsPath path, VfsEntry source, CancellationToken ct)
    {
        if (!provider.Capabilities.HasFlag(ProviderCapabilities.SetTimes) || source.LastWriteTime.Year < 1980)
        {
            return; // unknown time (e.g. folders implied by archive paths)
        }
        var created = source.CreationTime is { Year: >= 1980 } c ? c : (DateTime?)null;
        try
        {
            await provider.SetTimesAsync(path, created, source.LastWriteTime, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentOutOfRangeException)
        {
            // timestamps are best effort
        }
    }

    private static async Task TrySetAttributesAsync(IFileSystemProvider provider, VfsPath path, VfsEntry source, CancellationToken ct)
    {
        if (provider is not IAttributeSupport attributes)
        {
            return;
        }
        // Archive bit is set by the OS on new files anyway; only carry the meaningful flags.
        var flags = source.Attributes & (EntryAttributes.ReadOnly | EntryAttributes.Hidden | EntryAttributes.System);
        if (flags == EntryAttributes.None && source.UnixMode is null)
        {
            return;
        }
        try
        {
            await attributes.SetAttributesAsync(path, flags, source.UnixMode, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // attributes are best effort (e.g. FAT/exFAT targets)
        }
    }

    private static async Task TryDeleteAsync(IFileSystemProvider provider, VfsPath path)
    {
        try
        {
            await provider.DeleteAsync(path, recursive: false, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // ignore: partial file cleanup is best effort
        }
    }

    /// <summary>
    /// How much of a target is there already, matching the source (its last megabyte compared at the same place); 0: not
    /// a copy cut off. A local target, or one on a server that can write on after a file's end (<see cref="IResumableWrites"/>;
    /// user's request, 20 December 2026). A target already whole gives the source's length: nothing is written again
    /// (the copy's ending, a move's delete included, still runs).
    /// </summary>
    internal static async Task<long> ResumableLengthAsync(IFileSystemProvider sourceProvider, IFileSystemProvider targetProvider, VfsEntry source,
        VfsEntry existing, CancellationToken ct)
    {
        if ((!existing.Path.IsLocal && targetProvider is not IResumableWrites) || existing.IsDirectory || existing.IsLink
            || existing.Size <= 0 || existing.Size > source.Size)
        {
            return 0;
        }
        var length = existing.Size;
        var tail = (int)Math.Min(length, 1024 * 1024);
        var have = new byte[tail];
        var want = new byte[tail];
        try
        {
            if (existing.Path.IsLocal)
            {
                await using var target = new FileStream(existing.Path.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                target.Seek(length - tail, SeekOrigin.Begin);
                await target.ReadExactlyAsync(have, ct).ConfigureAwait(false);
            }
            else
            {
                await using var target = await targetProvider.OpenReadAsync(existing.Path, ct).ConfigureAwait(false);
                if (!await SkipAsync(target, length - tail, ct).ConfigureAwait(false))
                {
                    return 0;
                }
                await target.ReadExactlyAsync(have, ct).ConfigureAwait(false);
            }
            await using var input = await sourceProvider.OpenReadAsync(source.Path, ct).ConfigureAwait(false);
            if (!await SkipAsync(input, length - tail, ct).ConfigureAwait(false))
            {
                return 0;
            }
            await input.ReadExactlyAsync(want, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or EndOfStreamException)
        {
            return 0;
        }
        return have.AsSpan().SequenceEqual(want) ? length : 0;
    }

    /// <summary>Moves a stream <paramref name="position"/> bytes on (seeking, else reading past); false when it ends first.</summary>
    private static async Task<bool> SkipAsync(Stream stream, long position, CancellationToken ct)
    {
        if (stream.CanSeek)
        {
            stream.Seek(position, SeekOrigin.Begin);
            return true;
        }
        var skip = new byte[64 * 1024];
        while (position > 0)
        {
            var n = await stream.ReadAsync(skip.AsMemory(0, (int)Math.Min(skip.Length, position)), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return false;
            }
            position -= n;
        }
        return true;
    }

    private static FileStream OpenForResume(string path, long length)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        stream.SetLength(length);
        stream.Seek(length, SeekOrigin.Begin);
        return stream;
    }

    /// <summary>Block size of the compatibility mode.</summary>
    public const int CompatibilityBufferSize = 64 * 1024;

    private bool IsCompatibilityPath(VfsPath path)
    {
        if (_options.CompatibilityPaths.Count == 0 || !path.IsLocal)
        {
            return false;
        }
        var full = path.Path;
        return _options.CompatibilityPaths.Any(p => p.Length > 0
            && (full.StartsWith(p, StringComparison.OrdinalIgnoreCase)
                || (p.Length == 1 && char.IsLetter(p[0]) && full.StartsWith(p + ":", StringComparison.OrdinalIgnoreCase))));
    }

    /// <summary>Reads the target back and compares its BLAKE3 digest with the one taken while copying.</summary>
    private static async Task<bool> VerifyAsync(byte[]? sourceDigest, IFileSystemProvider tp, VfsPath t, CancellationToken ct)
    {
        if (sourceDigest is null)
        {
            return false;
        }
        using var hasher = new Tools.Checksums.Blake3Hasher();
        await using var stream = await tp.OpenReadAsync(t, ct).ConfigureAwait(false);
        var buffer = new byte[1024 * 1024];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            hasher.Append(buffer.AsSpan(0, n));
        }
        return hasher.Digest().AsSpan().SequenceEqual(sourceDigest);
    }
}
