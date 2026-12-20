using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Services;

/// <summary>
/// Files on the system clipboard (Ctrl+C / Ctrl+X / Ctrl+V), interoperable with Explorer/Finder/Nautilus where the
/// platform supports file lists. Paths are also put on the clipboard as text as a fallback.
/// </summary>
public sealed class FileClipboard
{
    /// <summary>Windows: 2 = move (cut), 5 = copy. Explorer honours it on paste.</summary>
    private static readonly DataFormat<byte[]> s_preferredDropEffect = DataFormat.CreateBytesPlatformFormat("Preferred DropEffect");

    private HashSet<string> _cutPaths = new(StringComparer.Ordinal);

    public IClipboard? Clipboard { get; set; }

    public IStorageProvider? Storage { get; set; }

    public async Task SetAsync(IReadOnlyList<VfsEntry> entries, bool cut)
    {
        if (Clipboard is null)
        {
            return;
        }
        var local = entries.Where(e => e.Path.IsLocal).Select(e => e.Path.Path).ToList();
        var data = await CreateTransferAsync(Storage, entries);
        if (OperatingSystem.IsWindows())
        {
            var effect = new DataTransferItem();
            effect.Set(s_preferredDropEffect, [(byte)(cut ? 2 : 5), 0, 0, 0]);
            data.Add(effect);
        }
        await Clipboard.SetDataAsync(data);
        _cutPaths = cut ? local.ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>Local paths on the clipboard and whether they were cut (move on paste).</summary>
    public async Task<(IReadOnlyList<string> Paths, bool Cut)> GetAsync()
    {
        if (Clipboard is null)
        {
            return ([], false);
        }
        var paths = new List<string>();
        if (await Clipboard.TryGetFilesAsync() is { } items)
        {
            paths.AddRange(items.Select(i => i.TryGetLocalPath()).OfType<string>());
        }
        if (paths.Count == 0 && await Clipboard.TryGetTextAsync() is { Length: > 0 } text)
        {
            paths.AddRange(text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p.Trim('"'))
                .Where(p => Path.IsPathRooted(p) && (File.Exists(p) || Directory.Exists(p))));
        }

        var cut = paths.Count > 0 && (paths.All(_cutPaths.Contains) || await CutByOtherProgramAsync(Clipboard));
        return (paths, cut);
    }

    private static readonly DataFormat<byte[]> s_gnomeFiles = DataFormat.CreateBytesPlatformFormat("x-special/gnome-copied-files");
    private static readonly DataFormat<byte[]> s_kdeCut = DataFormat.CreateBytesPlatformFormat("application/x-kde-cutselection");

    /// <summary>
    /// Whether another program put the files there cut: Explorer's "Preferred DropEffect" 2 (Windows), the first line
    /// "cut" of x-special/gnome-copied-files (GNOME, Nautilus, Nemo, Caja ...) or application/x-kde-cutselection "1"
    /// (Dolphin) on Linux. macOS has no cut of files (Finder moves with ⌥⌘V instead).
    /// </summary>
    public static async Task<bool> CutByOtherProgramAsync(IClipboard clipboard)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return await clipboard.TryGetValueAsync(s_preferredDropEffect) is { Length: >= 1 } effect && (effect[0] & 2) != 0 && (effect[0] & 1) == 0;
            }
            if (OperatingSystem.IsLinux())
            {
                var formats = (await clipboard.GetDataFormatsAsync()).Select(f => f.Identifier).ToList();
                if (formats.Contains("application/x-kde-cutselection") && await clipboard.TryGetValueAsync(s_kdeCut) is { Length: >= 1 } kde)
                {
                    return kde[0] == (byte)'1';
                }
                if (formats.Contains("x-special/gnome-copied-files") && await clipboard.TryGetValueAsync(s_gnomeFiles) is { } gnome)
                {
                    return IsGnomeCut(gnome);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
        }
        return false;
    }

    /// <summary>x-special/gnome-copied-files: "cut" or "copy" on the first line, then the files' URIs.</summary>
    internal static bool IsGnomeCut(ReadOnlySpan<byte> data)
    {
        var end = data.IndexOfAny((byte)'\n', (byte)'\r');
        var first = (end < 0 ? data : data[..end]).Trim((byte)' ');
        return first.SequenceEqual("cut"u8);
    }

    /// <summary>After a cut has been pasted (moved), the clipboard content is stale.</summary>
    public async Task ClearCutAsync()
    {
        _cutPaths.Clear();
        if (Clipboard is not null)
        {
            await Clipboard.ClearAsync();
        }
    }

    /// <summary>
    /// Files (as storage items, one item each) plus their paths as text. Without <paramref name="pathsAsText"/> the text
    /// is left out while the files are there (a drag out on Linux: the paths go as text/uri-list, and a text offer makes
    /// some targets drop a text snippet instead of the files).
    /// </summary>
    public static async Task<DataTransfer> CreateTransferAsync(IStorageProvider? storage, IReadOnlyList<VfsEntry> entries, bool pathsAsText = true)
    {
        var data = new DataTransfer();
        var local = entries.Where(e => e.Path.IsLocal).ToList();
        if (local.Count == 0)
        {
            return data;
        }
        var files = 0;
        if (storage is not null)
        {
            foreach (var entry in local)
            {
                IStorageItem? item = entry.IsDirectory
                    ? await storage.TryGetFolderFromPathAsync(entry.Path.Path)
                    : await storage.TryGetFileFromPathAsync(entry.Path.Path);
                if (item is not null)
                {
                    data.Add(DataTransferItem.CreateFile(item));
                    files++;
                }
            }
        }
        if (!pathsAsText && files > 0)
        {
            return data;
        }
        data.Add(DataTransferItem.CreateText(string.Join(Environment.NewLine, local.Select(e => e.Path.Path))));
        return data;
    }
}
