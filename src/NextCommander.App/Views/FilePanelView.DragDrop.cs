using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;
using Serilog;

namespace NextCommander.App.Views;

/// <summary>Drag &amp; drop between the panels, onto subfolders and breadcrumbs, and to/from the OS.</summary>
public partial class FilePanelView
{
    /// <summary>
    /// What a drag out of a panel offers other programs: the files only (one item each) on macOS and Linux. Every item
    /// of a macOS drag is a pasteboard item of its own, and Teams refused a drag whose items were not all files (a text
    /// item with the paths, a marker of this program's own; user's report, 12 December 2026); on Linux a text offer made
    /// some targets drop a text snippet. Windows keeps the paths as text (one data object). The panels of this window
    /// take the entries from <see cref="s_activeDrag"/>, not from the data.
    /// </summary>
    internal static Task<DataTransfer> DragTransferAsync(Avalonia.Platform.Storage.IStorageProvider? storage, IReadOnlyList<VfsEntry> entries) =>
        FileClipboard.CreateTransferAsync(storage, entries, pathsAsText: OperatingSystem.IsWindows());

    private static DragPayload? s_activeDrag;

    private (FileItemViewModel Item, Point Origin, PointerPressedEventArgs Press)? _dragCandidate;

    private sealed record DragPayload(IReadOnlyList<VfsEntry> Entries, PanelViewModel Source);

    private void InitializeDragDrop()
    {
        foreach (var target in new Control[] { Brief, Thumbs, Detail, PathBar })
        {
            target.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            target.AddHandler(DragDrop.DropEvent, OnDrop);
            target.AddHandler(DragDrop.DragLeaveEvent, (_, _) => ClearCrumbHighlight());
        }
    }

    private void BeginDragCandidate(FileItemViewModel item, PointerPressedEventArgs press)
    {
        _dragCandidate = PanelViewModel.CanMark(item) ? (item, press.GetPosition(this), press) : null;
    }

    private void CancelDragCandidate() => _dragCandidate = null;

    private async void TryStartDrag(PointerEventArgs e)
    {
        if (_dragCandidate is not { } candidate || _vm is null)
        {
            return;
        }
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _dragCandidate = null;
            return;
        }
        var delta = e.GetPosition(this) - candidate.Origin;
        if (Math.Abs(delta.X) < 8 && Math.Abs(delta.Y) < 8)
        {
            return;
        }
        _dragCandidate = null;

        var vm = _vm;
        IReadOnlyList<VfsEntry> entries = candidate.Item.IsMarked ? vm.GetSelectedEntries() : [candidate.Item.Entry!];
        var payload = new DragPayload(entries, vm);

        // Windows, local files of one folder: the shell's own data object, as Explorer drags it (some programs, like
        // Teams, take only that one); the panels of this window take the drop as before (s_activeDrag)
        if (OperatingSystem.IsWindows() && entries.All(x => x.Path.IsLocal))
        {
            s_activeDrag = payload;
            try
            {
                if (NextCommander.Platform.Windows.ShellDrag.Drag([.. entries.Select(x => x.Path.Path)], (int)(DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link)) is { } effect)
                {
                    if (effect == (int)DragDropEffects.Move)
                    {
                        await vm.RefreshAsync(); // another program moved the files
                    }
                    return;
                }
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
            {
                Log.Warning(ex, "Shell drag failed; dragging the program's own way");
            }
            finally
            {
                s_activeDrag = null;
            }
        }
        s_activeDrag = payload;
        try
        {
            var data = await DragTransferAsync(TopLevel.GetTopLevel(this)?.StorageProvider, entries);
            if (OperatingSystem.IsLinux())
            {
                // a drag to another program on Linux is told in the log (it depends on the backend: X11 or Wayland)
                Log.Information("Drag of {Count} item(s) started ({Backend}; formats: {Formats})", entries.Count,
                    Services.LinuxBackend.IsWayland ? "Wayland" : "X11", string.Join(", ", data.Formats.Select(f => f.Identifier)));
            }
            if (OperatingSystem.IsMacOS())
            {
                NextCommander.Platform.MacOS.MacDragSource.AllowGenericOutside(); // VLC and other older Cocoa views take only a generic drag
            }
            var result = await DragDrop.DoDragDropAsync(candidate.Press, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            if (OperatingSystem.IsLinux())
            {
                Log.Information("Drag ended: {Effect}", result);
            }
            if (result == DragDropEffects.Move)
            {
                // Another application moved the files: show the new state.
                await vm.RefreshAsync();
            }
        }
        catch (Exception ex)
        {
            // an async void method: whatever the platform's drag throws must not end the program
            Log.Warning(ex, "Drag and drop failed");
        }
        finally
        {
            s_activeDrag = null;
        }
    }

    /// <summary>The data object of the last refused drag whose formats were logged.</summary>
    private static nint s_loggedRefusal;

    private static bool HasPayload(DragEventArgs e) =>
        s_activeDrag is not null || e.DataTransfer.Contains(DataFormat.File)
        || Platform.Windows.VirtualFileDrop.HasVirtualFiles(DropData.NativeDataObject(e.DataTransfer));

    /// <summary>Entries of a drag started by this application (null for drags from other applications).</summary>
    private static DragPayload? InternalPayload(DragEventArgs e) => s_activeDrag;

    /// <summary>The items of a drag started in a panel and still going, with that panel (the macOS sidebar's drop); else null.</summary>
    internal static (IReadOnlyList<VfsEntry> Entries, PanelViewModel Source)? ActiveDrag =>
        s_activeDrag is { } payload ? (payload.Entries, payload.Source) : null;

    /// <summary>The entries of a drag that started in a panel of this window (null otherwise): the F8 button takes them.</summary>
    public static (IReadOnlyList<VfsEntry> Entries, PanelViewModel Source)? DraggedEntries =>
        s_activeDrag is { } drag ? (drag.Entries, drag.Source) : null;

    /// <summary>Folder the drop goes to: folder row/crumb under the pointer, else the panel's directory.</summary>
    private VfsPath? ResolveDropTarget(DragEventArgs e, out Button? crumb)
    {
        crumb = null;
        if (_vm?.CurrentPath is not { } current)
        {
            return null;
        }
        var visual = e.Source as Visual;
        if (visual?.FindAncestorOfType<Button>(includeSelf: true) is { Tag: BreadcrumbSegment segment } button)
        {
            crumb = button;
            return segment.Path;
        }
        if (TreePane.NodeAt(e.Source) is { } treeNode)
        {
            return treeNode;
        }
        FileItemViewModel? item = null;
        if (visual is not null && (visual == Brief || visual.FindAncestorOfType<Controls.BriefListControl>() is not null))
        {
            item = Brief.HitTest(e.GetPosition(Brief));
        }
        else if (visual is not null && (visual == Detail || visual.FindAncestorOfType<Controls.DetailListControl>() is not null))
        {
            item = Detail.HitTest(e.GetPosition(Detail));
        }
        else if (visual is not null && (visual == Thumbs || visual.FindAncestorOfType<Controls.ThumbnailListControl>() is not null))
        {
            item = Thumbs.HitTest(e.GetPosition(Thumbs));
        }
        if (_vm.InPool)
        {
            return current; // dropped anywhere on a pool: added to it (its folder rows are other places' folders)
        }
        if (item is { IsParent: true })
        {
            return current.Parent ?? current;
        }
        if (item?.Entry is { IsDirectory: true } dir)
        {
            return dir.Path;
        }
        return current;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        ClearCrumbHighlight();
        if (!HasPayload(e))
        {
            e.DragEffects = DragDropEffects.None;
            // what a drag nothing can be taken from offers, once per drag (to see what another program gives)
            if (DropData.NativeDataObject(e.DataTransfer) is var native && native != 0 && native != s_loggedRefusal)
            {
                s_loggedRefusal = native;
                Log.Information("A drag with nothing to take was refused; it offers: {Formats}",
                    string.Join(", ", Platform.Windows.VirtualFileDrop.FormatNames(native)));
            }
            return;
        }
        var target = ResolveDropTarget(e, out var crumb);
        var payload = InternalPayload(e);
        // Dropping onto the folder the items already are in does nothing.
        if (target is null || (payload is not null && payload.Entries.All(x => x.Path.Parent == target || x.Path == target)))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        crumb?.Classes.Add("droptarget");
        var wanted = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? DragDropEffects.Move : DragDropEffects.Copy;
        e.DragEffects = (e.DragEffects & wanted) != 0 ? wanted : e.DragEffects & (DragDropEffects.Copy | DragDropEffects.Move);
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        ClearCrumbHighlight();
        var vm = _vm;
        if (vm is null)
        {
            return;
        }
        var target = ResolveDropTarget(e, out _);
        if (target is null)
        {
            return;
        }
        var move = e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.DragEffects == DragDropEffects.Move;
        var payload = InternalPayload(e);
        IReadOnlyList<VfsEntry> sources;
        PanelViewModel? sourcePanel = null;
        // Files without a path (Outlook's attachments and messages, an entry of a ZIP folder in Explorer: virtual files)
        // are written to a temp folder first, before anything waits, while the source still gives them; then they are
        // copied like files. On Windows they are read from the drop's own data object (Avalonia's reading of them did
        // not take Outlook's: user's report, 2 December 2026).
        var native = payload is null ? DropData.NativeDataObject(e.DataTransfer) : 0;
        var nativeSaved = Platform.Windows.VirtualFileDrop.HasVirtualFiles(native) ? SaveNativeVirtualFiles(native) : null;
        IReadOnlyList<IStorageItem>? files = null;
        try
        {
            files = payload is null ? e.DataTransfer.TryGetFiles() : null;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException)
        {
            Log.Debug(ex, "The dropped files could not be read by Avalonia");
        }
        if (payload is not null)
        {
            sources = payload.Entries;
            sourcePanel = payload.Source;
        }
        else if (files is not null || nativeSaved is not null)
        {
            var list = new List<VfsEntry>();
            var withPath = StageTemporarySources([.. (files ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()]);
            IReadOnlyList<string> saved = nativeSaved ?? [];
            if (nativeSaved is null)
            {
                var virtualFiles = (files ?? []).OfType<IStorageFile>().Where(f => f.TryGetLocalPath() is null).ToList();
                saved = virtualFiles.Count > 0 ? await SaveVirtualFilesAsync([.. virtualFiles.Select(f => new DroppedFile(f.Name, f.OpenReadAsync))]) : [];
            }
            if (withPath.Count == 0 && saved.Count == 0)
            {
                Log.Warning("A drop gave no file that could be taken; it offered: {Formats}",
                    string.Join(", ", Platform.Windows.VirtualFileDrop.FormatNames(native)));
            }
            foreach (var path in withPath.Concat(saved))
            {
                if (await vm.GetEntryAsync(VfsPath.Local(path)) is { } entry)
                {
                    list.Add(entry);
                }
            }
            sources = list;
        }
        else
        {
            return;
        }
        // We copy/move ourselves; never tell the source application to delete anything.
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        if (sources.Count > 0)
        {
            Activated?.Invoke(this, EventArgs.Empty);
            DropRequested?.Invoke(this, new DropRequest(sources, target, move, sourcePanel));
        }
    }

    /// <summary>The temp folder dropped virtual files are written to (a folder per drop below it).</summary>
    internal static string VirtualDropFolder => Path.Combine(NextCommander.Core.Config.PrivateTemp.Root, "NextCommander", "drops");

    /// <summary>
    /// Writes dropped files that have no path of their own (virtual files: Outlook's and other mail programs'
    /// attachments; user's report, 2 December 2026) into a new folder below <see cref="VirtualDropFolder"/> and returns
    /// their paths; the drop then copies them like any file (asking about names that are there). Folders of earlier
    /// drops older than a day are removed first. A file that cannot be read is left out (logged).
    /// </summary>
    internal static async Task<IReadOnlyList<string>> SaveVirtualFilesAsync(IReadOnlyList<DroppedFile> files)
    {
        CleanVirtualDrops();
        var folder = NewDropFolder();
        Directory.CreateDirectory(folder);
        var saved = new List<string>();
        foreach (var file in files)
        {
            var name = SafeFileName(file.Name);
            var path = Path.Combine(folder, name);
            for (var n = 2; File.Exists(path); n++)
            {
                // two attachments of the same name
                path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
            }
            try
            {
                // read on this (the UI) thread, without waiting in between: the source's streams are COM objects of the
                // drop and may be gone once the drop has returned
                using (var source = await file.Open())
                using (var target = File.Create(path))
                {
                    source.CopyTo(target);
                }
                saved.Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or NotSupportedException or InvalidOperationException)
            {
                Serilog.Log.Warning(ex, "A dropped file without a path could not be read: {Name}", file.Name);
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                }
            }
        }
        return saved;
    }

    /// <summary>
    /// Dropped files that lie in the system's temp folder are copied, before anything waits, into a new folder below
    /// <see cref="VirtualDropFolder"/> and their new paths returned (the others unchanged). 7-Zip and other archivers
    /// extract a dragged file into a temp folder and delete it as soon as the drop has returned, while the copy runs
    /// later (user's report, 10 December 2026: "Could not find a part of the path ...\7zE...").
    /// </summary>
    internal static List<string> StageTemporarySources(IReadOnlyList<string> paths)
    {
        var temp = Path.GetFullPath(Path.GetTempPath());
        var own = Path.GetFullPath(VirtualDropFolder);
        bool Temporary(string p) => IsBelow(p, temp) && !IsBelow(p, own);
        if (!paths.Any(Temporary))
        {
            return [.. paths];
        }
        CleanVirtualDrops();
        var folder = NewDropFolder();
        Directory.CreateDirectory(folder);
        var result = new List<string>();
        foreach (var path in paths)
        {
            if (!Temporary(path))
            {
                result.Add(path);
                continue;
            }
            var target = Path.Combine(folder, Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            try
            {
                if (Directory.Exists(path))
                {
                    CopyFolder(path, target);
                }
                else
                {
                    File.Copy(path, target);
                }
                result.Add(target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "A dropped file in the temp folder could not be taken over: {Path}", path);
                result.Add(path);
            }
        }
        return result;
    }

    private static bool IsBelow(string path, string folder)
    {
        var full = Path.GetFullPath(path);
        var prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }
            var destination = Path.Combine(target, entry.Name);
            if (entry is DirectoryInfo)
            {
                CopyFolder(entry.FullName, destination);
            }
            else
            {
                File.Copy(entry.FullName, destination);
            }
        }
    }

    /// <summary>The virtual files of a Windows drop, written into a new folder below <see cref="VirtualDropFolder"/>.</summary>
    private static IReadOnlyList<string> SaveNativeVirtualFiles(nint dataObject)
    {
        CleanVirtualDrops();
        var folder = NewDropFolder();
        var saved = Platform.Windows.VirtualFileDrop.Save(dataObject, folder, SafeFileName,
            (name, ex) => Log.Warning(ex, "A dropped file without a path could not be read: {Name}", name));
        Log.Information("{Count} dropped file(s) without a path written to {Folder}", saved.Count, folder);
        return saved;
    }

    private static string NewDropFolder() =>
        Path.Combine(VirtualDropFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>A dropped file without a path: its name and how to read it.</summary>
    internal sealed record DroppedFile(string Name, Func<Task<Stream>> Open);

    /// <summary>A name a mail program gave an attachment, made a valid file name.</summary>
    internal static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var last = name.Replace('\\', '/').Split('/')[^1]; // folders in the name are left out ("C:" is not one)
        var clean = new string([.. last.Select(c => invalid.Contains(c) || c == ':' ? '_' : c)]).Trim().TrimEnd('.');
        return clean.Length > 0 ? clean : "attachment";
    }

    private static void CleanVirtualDrops()
    {
        try
        {
            if (!Directory.Exists(VirtualDropFolder))
            {
                return;
            }
            foreach (var old in Directory.GetDirectories(VirtualDropFolder).Where(d => Directory.GetLastWriteTime(d) < DateTime.Now.AddDays(-1)))
            {
                Directory.Delete(old, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // in use, or no rights: the next drop tries again
        }
    }

    private void ClearCrumbHighlight()
    {
        foreach (var button in PathBar.GetVisualDescendants().OfType<Button>())
        {
            button.Classes.Remove("droptarget");
        }
    }
}
