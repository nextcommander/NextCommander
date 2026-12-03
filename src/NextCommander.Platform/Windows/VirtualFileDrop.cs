using System.Runtime.InteropServices;
using System.Text;

namespace NextCommander.Platform.Windows;

/// <summary>
/// Files dropped without a path of their own, read from the drop's OLE data object (user's report, 2 December 2026:
/// attachments dragged from Outlook were not copied). Such a drop has "FileGroupDescriptorW" (or the ANSI
/// "FileGroupDescriptor") with the names and one "FileContents" per file at its index, given as a memory block, a
/// stream or, for a whole Outlook message (.msg), a structured storage. Everything is read on the calling thread (the
/// window's OLE thread) while the drop is going on.
/// </summary>
public static unsafe partial class VirtualFileDrop
{
    private const uint TymedHGlobal = 1;
    private const uint TymedIStream = 4;
    private const uint TymedIStorage = 8;
    private const uint DvAspectContent = 1;
    private const uint FdFileSize = 0x40;
    private const int FileDescriptorWSize = 592;
    private const int FileDescriptorASize = 332;
    private const int NameOffset = 72;

    private static readonly ushort s_descriptorW = (ushort)RegisterClipboardFormatW("FileGroupDescriptorW");
    private static readonly ushort s_descriptorA = (ushort)RegisterClipboardFormatW("FileGroupDescriptor");
    private static readonly ushort s_contents = (ushort)RegisterClipboardFormatW("FileContents");

    [StructLayout(LayoutKind.Sequential)]
    private struct FormatEtc
    {
        public ushort Format;
        public nint TargetDevice;
        public uint Aspect;
        public int Index;
        public uint Tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StgMedium
    {
        public uint Tymed;
        public nint Handle;
        public nint UnknownForRelease;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterClipboardFormatW(string name);

    [LibraryImport("user32.dll", EntryPoint = "GetClipboardFormatNameW")]
    private static partial int GetClipboardFormatName(uint format, char* name, int max);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint memory);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(nint memory);

    [LibraryImport("ole32.dll")]
    private static partial void ReleaseStgMedium(StgMedium* medium);

    [LibraryImport("ole32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int StgCreateDocfile(string name, uint mode, uint reserved, out nint storage);

    // IDataObject: 3 GetData, 5 QueryGetData, 8 EnumFormatEtc
    private static int GetData(nint dataObject, FormatEtc* format, StgMedium* medium) =>
        ((delegate* unmanaged[Stdcall]<nint, FormatEtc*, StgMedium*, int>)(*(void***)dataObject)[3])(dataObject, format, medium);

    private static int QueryGetData(nint dataObject, FormatEtc* format) =>
        ((delegate* unmanaged[Stdcall]<nint, FormatEtc*, int>)(*(void***)dataObject)[5])(dataObject, format);

    private static uint Release(nint unknown) =>
        ((delegate* unmanaged[Stdcall]<nint, uint>)(*(void***)unknown)[2])(unknown);

    /// <summary>Whether the drop has files without a path (a file group descriptor).</summary>
    public static bool HasVirtualFiles(nint dataObject)
    {
        if (!OperatingSystem.IsWindows() || dataObject == 0)
        {
            return false;
        }
        foreach (var descriptor in new[] { s_descriptorW, s_descriptorA })
        {
            var format = new FormatEtc { Format = descriptor, Aspect = DvAspectContent, Index = -1, Tymed = TymedHGlobal };
            if (QueryGetData(dataObject, &format) == 0)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Writes the drop's files into <paramref name="folder"/> under their names (made valid with
    /// <paramref name="safeName"/>; a second one of the same name gets " (2)") and returns their paths. A file that cannot
    /// be read is left out and told to <paramref name="failed"/>.
    /// </summary>
    public static IReadOnlyList<string> Save(nint dataObject, string folder, Func<string, string> safeName, Action<string, Exception>? failed = null)
    {
        var saved = new List<string>();
        if (!OperatingSystem.IsWindows() || dataObject == 0)
        {
            return saved;
        }
        var files = ReadDescriptors(dataObject);
        if (files.Count == 0)
        {
            return saved;
        }
        Directory.CreateDirectory(folder);
        for (var i = 0; i < files.Count; i++)
        {
            var (name, size, isFolder) = files[i];
            var path = Path.Combine(folder, safeName(name));
            if (isFolder)
            {
                continue; // a folder of the group: its files come with their own entries (not from mail programs)
            }
            for (var n = 2; File.Exists(path); n++)
            {
                path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(safeName(name))} ({n}){Path.GetExtension(path)}");
            }
            try
            {
                SaveContents(dataObject, i, size, path);
                saved.Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or InvalidOperationException)
            {
                failed?.Invoke(name, ex);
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

    /// <summary>The formats the drop offers, by name (for the log when nothing could be taken).</summary>
    public static IReadOnlyList<string> FormatNames(nint dataObject)
    {
        var names = new List<string>();
        if (!OperatingSystem.IsWindows() || dataObject == 0)
        {
            return names;
        }
        nint enumerator = 0;
        if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)(*(void***)dataObject)[8])(dataObject, 1, &enumerator) != 0 || enumerator == 0)
        {
            return names;
        }
        try
        {
            var next = (delegate* unmanaged[Stdcall]<nint, uint, FormatEtc*, uint*, int>)(*(void***)enumerator)[3];
            FormatEtc format;
            uint fetched;
            var buffer = stackalloc char[256];
            while (next(enumerator, 1, &format, &fetched) == 0 && fetched == 1 && names.Count < 64)
            {
                var length = GetClipboardFormatName(format.Format, buffer, 256);
                names.Add((length > 0 ? new string(buffer, 0, length) : "#" + format.Format) + $" (index {format.Index}, tymed {format.Tymed})");
            }
        }
        finally
        {
            Release(enumerator);
        }
        return names;
    }

    private static List<(string Name, long? Size, bool IsFolder)> ReadDescriptors(nint dataObject)
    {
        var list = new List<(string, long?, bool)>();
        foreach (var (descriptor, wide) in new[] { (s_descriptorW, true), (s_descriptorA, false) })
        {
            var format = new FormatEtc { Format = descriptor, Aspect = DvAspectContent, Index = -1, Tymed = TymedHGlobal };
            StgMedium medium;
            if (GetData(dataObject, &format, &medium) != 0)
            {
                continue;
            }
            try
            {
                if (medium.Tymed != TymedHGlobal || GlobalLock(medium.Handle) is var block && block == 0)
                {
                    continue;
                }
                try
                {
                    var available = (long)GlobalSize(medium.Handle);
                    var count = *(uint*)block;
                    var entrySize = wide ? FileDescriptorWSize : FileDescriptorASize;
                    for (var i = 0; i < count && 4 + (i + 1L) * entrySize <= available; i++)
                    {
                        var entry = (byte*)block + 4 + i * entrySize;
                        var flags = *(uint*)entry;
                        var attributes = *(uint*)(entry + 36);
                        var size = ((long)*(uint*)(entry + 64) << 32) | *(uint*)(entry + 68);
                        var name = wide
                            ? new string((char*)(entry + NameOffset), 0, Length((char*)(entry + NameOffset), 260))
                            : Encoding.Default.GetString(entry + NameOffset, Length(entry + NameOffset, 260));
                        list.Add((name, (flags & FdFileSize) != 0 ? size : null, (attributes & 0x10) != 0));
                    }
                }
                finally
                {
                    GlobalUnlock(medium.Handle);
                }
            }
            finally
            {
                ReleaseStgMedium(&medium);
            }
            if (list.Count > 0)
            {
                return list;
            }
        }
        return list;
    }

    private static int Length(char* text, int max)
    {
        var n = 0;
        while (n < max && text[n] != '\0')
        {
            n++;
        }
        return n;
    }

    private static int Length(byte* text, int max)
    {
        var n = 0;
        while (n < max && text[n] != 0)
        {
            n++;
        }
        return n;
    }

    private static void SaveContents(nint dataObject, int index, long? size, string path)
    {
        var format = new FormatEtc { Format = s_contents, Aspect = DvAspectContent, Index = index, Tymed = TymedHGlobal | TymedIStream | TymedIStorage };
        StgMedium medium;
        var result = GetData(dataObject, &format, &medium);
        if (result != 0)
        {
            throw new IOException($"The file's contents were not given (0x{result:X8})");
        }
        try
        {
            switch (medium.Tymed)
            {
                case TymedHGlobal:
                    SaveBlock(medium.Handle, size, path);
                    break;
                case TymedIStream:
                    SaveStream(medium.Handle, path);
                    break;
                case TymedIStorage:
                    SaveStorage(medium.Handle, path);
                    break;
                default:
                    throw new InvalidOperationException($"The file's contents came in an unknown form ({medium.Tymed})");
            }
        }
        finally
        {
            ReleaseStgMedium(&medium);
        }
    }

    private static void SaveBlock(nint memory, long? size, string path)
    {
        var block = GlobalLock(memory);
        if (block == 0)
        {
            throw new InvalidOperationException("The file's memory could not be read");
        }
        try
        {
            var length = Math.Min(size ?? long.MaxValue, (long)GlobalSize(memory));
            using var target = File.Create(path);
            target.Write(new ReadOnlySpan<byte>((void*)block, checked((int)length)));
        }
        finally
        {
            GlobalUnlock(memory);
        }
    }

    private static void SaveStream(nint stream, string path)
    {
        // IStream: 3 Read(void*, ULONG, ULONG*)
        var read = (delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)(*(void***)stream)[3];
        var buffer = new byte[81920];
        using var target = File.Create(path);
        fixed (byte* data = buffer)
        {
            while (true)
            {
                uint got;
                var result = read(stream, data, (uint)buffer.Length, &got);
                if (result < 0)
                {
                    throw new IOException($"The file could not be read (0x{result:X8})");
                }
                if (got == 0)
                {
                    break;
                }
                target.Write(buffer, 0, (int)got);
            }
        }
    }

    private static void SaveStorage(nint storage, string path)
    {
        // a whole message (.msg): copied into a new compound file. IStorage: 7 CopyTo, 9 Commit
        const uint create = 0x1000, readWrite = 0x2, shareExclusive = 0x10;
        var result = StgCreateDocfile(path, create | readWrite | shareExclusive, 0, out var target);
        if (result != 0 || target == 0)
        {
            throw new IOException($"The message file could not be made (0x{result:X8})");
        }
        try
        {
            var copyTo = (delegate* unmanaged[Stdcall]<nint, uint, Guid*, nint, nint, int>)(*(void***)storage)[7];
            result = copyTo(storage, 0, null, 0, target);
            if (result != 0)
            {
                throw new IOException($"The message could not be copied (0x{result:X8})");
            }
            var commit = (delegate* unmanaged[Stdcall]<nint, uint, int>)(*(void***)target)[9];
            commit(target, 0);
        }
        finally
        {
            Release(target);
        }
    }
}
