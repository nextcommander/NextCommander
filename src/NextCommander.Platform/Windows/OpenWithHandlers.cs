using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using NextCommander.Platform.OpenWith;

namespace NextCommander.Platform.Windows;

/// <summary>
/// Explorer's "Open with" list: the recommended handlers of the extension (SHAssocEnumHandlers), the default one by the
/// program AssocQueryString names; a handler is run with the shell's data object of the files (IAssocHandler::Invoke),
/// so Store apps open too. "Choose another app" is the shell's own dialog (SHOpenWithDialog). Source-generated COM:
/// the methods in vtable order (shobjidl_core.h), each returning its HRESULT.
/// </summary>
internal static unsafe partial class OpenWithHandlers
{
    private const int AssocFilterRecommended = 1;
    private const int AssocStrExecutable = 2;
    private const int OaifAllowRegistration = 0x1;
    private const int OaifExec = 0x4;

    private static readonly StrategyBasedComWrappers s_wrappers = new();
    private static readonly Guid s_dataObject = new("0000010e-0000-0000-C000-000000000046");

    /// <summary>The handlers opening every one of <paramref name="paths"/> (files only: folders have none to offer).</summary>
    public static IReadOnlyList<OpenWithApp> AppsFor(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || paths.Any(Directory.Exists))
        {
            return [];
        }
        var perExtension = paths.Select(p => Path.GetExtension(p).ToLowerInvariant()).Distinct().Select(AppsForExtension).ToList();
        return OpenWithApp.Common(perExtension, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Runs the handler named <see cref="OpenWithApp.Id"/> of the files' extension with the files; false when it is not there.</summary>
    public static bool Open(OpenWithApp app, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return false;
        }
        var found = false;
        Enumerate(Path.GetExtension(paths[0]), handler =>
        {
            if (!string.Equals(Name(handler), app.Id, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            found = true;
            var dataObject = DataObjectOf(paths);
            if (dataObject == 0)
            {
                throw new IOException("The shell does not know these files.");
            }
            try
            {
                Marshal.ThrowExceptionForHR(handler.Invoke(dataObject));
            }
            finally
            {
                Marshal.Release(dataObject);
            }
            return false;
        });
        return found;
    }

    /// <summary>The shell's "How do you want to open this file?" dialog, which opens the file with the program chosen.</summary>
    public static bool ShowDialog(string path)
    {
        fixed (char* file = path)
        {
            var info = new OpenAsInfo { File = file, Class = null, Flags = OaifAllowRegistration | OaifExec };
            var result = SHOpenWithDialog(0, &info);
            return result == 0 || result == unchecked((int)0x800704C7); // S_OK, or cancelled by the user
        }
    }

    private static List<OpenWithApp> AppsForExtension(string extension)
    {
        var defaultProgram = DefaultProgram(extension);
        var result = new List<OpenWithApp>();
        Enumerate(extension, handler =>
        {
            if (Name(handler) is { Length: > 0 } name)
            {
                var shown = Take(handler.GetUIName(out var ui) == 0 ? ui : null) ?? Path.GetFileNameWithoutExtension(name);
                var icon = handler.GetIconLocation(out var iconPath, out _) == 0 ? Take(iconPath) : null;
                result.Add(new OpenWithApp(shown, name, string.Equals(name, defaultProgram, StringComparison.OrdinalIgnoreCase),
                    icon is { Length: > 0 } && !icon.StartsWith('@') ? Environment.ExpandEnvironmentVariables(icon) : name));
            }
            return true;
        });
        return result;
    }

    /// <summary>Calls <paramref name="visit"/> for each recommended handler of the extension until it returns false.</summary>
    private static void Enumerate(string extension, Func<IAssocHandler, bool> visit)
    {
        if (string.IsNullOrEmpty(extension) || SHAssocEnumHandlers(extension, AssocFilterRecommended, out var enumPointer) != 0 || enumPointer == 0)
        {
            return;
        }
        try
        {
            var handlers = (IEnumAssocHandlers)s_wrappers.GetOrCreateObjectForComInstance(enumPointer, CreateObjectFlags.UniqueInstance);
            while (true)
            {
                nint pointer = 0;
                uint fetched = 0;
                if (handlers.Next(1, &pointer, &fetched) != 0 || fetched == 0 || pointer == 0)
                {
                    return;
                }
                try
                {
                    var handler = (IAssocHandler)s_wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
                    if (!visit(handler))
                    {
                        return;
                    }
                }
                finally
                {
                    Marshal.Release(pointer);
                }
            }
        }
        finally
        {
            Marshal.Release(enumPointer);
        }
    }

    private static string? Name(IAssocHandler handler) => handler.GetName(out var name) == 0 ? Take(name) : null;

    /// <summary>A string the handler allocated (CoTaskMem), freed after reading.</summary>
    private static string? Take(char* text)
    {
        if (text is null)
        {
            return null;
        }
        try
        {
            return new string(text);
        }
        finally
        {
            Marshal.FreeCoTaskMem((nint)text);
        }
    }

    /// <summary>The program the extension opens with (AssocQueryString ASSOCSTR_EXECUTABLE), or null.</summary>
    private static string? DefaultProgram(string extension)
    {
        uint length = 1024;
        var buffer = new char[length];
        fixed (char* output = buffer)
        {
            return AssocQueryStringW(0, AssocStrExecutable, extension, null, output, ref length) == 0 && length > 1
                ? new string(output, 0, (int)length - 1)
                : null;
        }
    }

    /// <summary>The shell's data object of files of one folder (SHCreateDataObject, as Explorer makes it), or 0.</summary>
    private static nint DataObjectOf(IReadOnlyList<string> paths)
    {
        if (Path.GetDirectoryName(paths[0].TrimEnd('\\')) is not { } folder
            || paths.Any(p => !string.Equals(Path.GetDirectoryName(p.TrimEnd('\\')), folder, StringComparison.OrdinalIgnoreCase)))
        {
            return 0;
        }
        var items = new List<nint>();
        nint folderId = 0;
        try
        {
            if (SHParseDisplayName(folder, 0, out folderId, 0, out _) != 0)
            {
                return 0;
            }
            foreach (var path in paths)
            {
                if (SHParseDisplayName(path, 0, out var item, 0, out _) != 0)
                {
                    return 0;
                }
                items.Add(item);
            }
            var children = items.Select(ILFindLastID).ToArray();
            fixed (nint* first = children)
            {
                return SHCreateDataObject(folderId, (uint)children.Length, first, 0, s_dataObject, out var dataObject) == 0 ? dataObject : 0;
            }
        }
        finally
        {
            foreach (var item in items)
            {
                ILFree(item);
            }
            if (folderId != 0)
            {
                ILFree(folderId);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenAsInfo
    {
        public char* File;
        public char* Class;
        public int Flags;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHAssocEnumHandlers(string extension, int filter, out nint handlers);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenWithDialog(nint window, OpenAsInfo* info);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryStringW(int flags, int str, string association, string? extra, char* output, ref uint length);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, nint bindContext, out nint pidl, uint attributesIn, out uint attributesOut);

    [LibraryImport("shell32.dll")]
    private static partial nint ILFindLastID(nint pidl);

    [LibraryImport("shell32.dll")]
    private static partial void ILFree(nint pidl);

    [LibraryImport("shell32.dll")]
    private static partial int SHCreateDataObject(nint folder, uint count, nint* children, nint inner, in Guid riid, out nint dataObject);

    [GeneratedComInterface]
    [Guid("973810ae-9599-4b88-9e4d-6ee98c9552da")]
    internal partial interface IEnumAssocHandlers
    {
        [PreserveSig]
        int Next(uint count, nint* handlers, uint* fetched);
    }

    [GeneratedComInterface]
    [Guid("F04061AC-1659-4a3f-A954-775AA57FC083")]
    internal partial interface IAssocHandler
    {
        [PreserveSig]
        int GetName(out char* name);

        [PreserveSig]
        int GetUIName(out char* name);

        [PreserveSig]
        int GetIconLocation(out char* path, out int index);

        [PreserveSig]
        int IsRecommended();

        [PreserveSig]
        int MakeDefault(char* description);

        [PreserveSig]
        int Invoke(nint dataObject);
    }
}
