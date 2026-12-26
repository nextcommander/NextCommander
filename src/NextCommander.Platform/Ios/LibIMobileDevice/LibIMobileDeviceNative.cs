using System.Runtime.InteropServices;
using System.Text;

namespace NextCommander.Platform.Ios.LibIMobileDevice;

/// <summary>
/// libimobiledevice (LGPL) and libplist, loaded when they are there: macOS the copy inside the .app bundle or
/// Homebrew's (<c>brew install libimobiledevice</c>), Linux "libimobiledevice-1.0.so.6" of the system (package
/// libimobiledevice6 / libimobiledevice, with usbmuxd), Windows "libimobiledevice-1.0.dll" beside the program;
/// <c>FM_LIBIMOBILEDEVICE</c> names the file to use (and then only it is tried). Without it there are no iOS devices.
/// The values are those of the 1.3.x headers (libimobiledevice.h, lockdown.h, afc.h, house_arrest.h,
/// installation_proxy.h; unchanged in 1.4); the one structure read is idevice_info (libimobiledevice.h:
/// char* udid @0, enum idevice_connection_type conn_type @8, void* conn_data @16, 64-bit).
/// </summary>
internal sealed unsafe class LibIMobileDeviceNative
{
    // libimobiledevice.h: enum idevice_options
    public const int LookupUsbmux = 1 << 1;
    public const int LookupNetwork = 1 << 2;

    // libimobiledevice.h: enum idevice_connection_type
    public const int ConnectionUsbmuxd = 1;
    public const int ConnectionNetwork = 2;

    // libimobiledevice.h: idevice_error_t
    public const int IdeviceNoDevice = -3;

    // lockdown.h: lockdownd_error_t
    public const int LockdownPairingFailed = -4;
    public const int LockdownSslError = -5;
    public const int LockdownMuxError = -8;
    public const int LockdownPasswordProtected = -17;
    public const int LockdownUserDeniedPairing = -18;
    public const int LockdownPairingDialogResponsePending = -19;
    public const int LockdownMissingHostId = -20;
    public const int LockdownInvalidHostId = -21;
    public const int LockdownMissingPairRecord = -29;
    public const int LockdownInvalidPairRecord = -31;
    public const int LockdownServiceProhibited = -34;
    public const int LockdownEscrowLocked = -35;

    // afc.h: afc_error_t
    public const int AfcSuccess = 0;
    public const int AfcInvalidArg = 7;
    public const int AfcObjectNotFound = 8;
    public const int AfcObjectIsDir = 9;
    public const int AfcPermDenied = 10;
    public const int AfcServiceNotConnected = 11;
    public const int AfcEndOfData = 14;
    public const int AfcObjectExists = 16;
    public const int AfcObjectBusy = 17;
    public const int AfcNoSpaceLeft = 18;
    public const int AfcMuxError = 30;
    public const int AfcDirNotEmpty = 33;

    // afc.h: afc_file_mode_t
    public const int AfcFopenRdonly = 0x00000001;
    public const int AfcFopenWronly = 0x00000003; // w: O_WRONLY | O_CREAT | O_TRUNC

    // stdio.h SEEK_SET, as afc_file_seek takes it
    public const int SeekSet = 0;

    // house_arrest.h, afc.h, installation_proxy.h
    public const string AfcService = "com.apple.afc";
    public const string HouseArrestService = "com.apple.mobile.house_arrest";
    public const string InstallationProxyService = "com.apple.mobile.installation_proxy";

    // idevice_info offsets
    public const int InfoUdid = 0, InfoConnType = 8;

    // libimobiledevice.h
    public delegate* unmanaged<IntPtr*, int*, int> GetDeviceListExtended;
    public delegate* unmanaged<IntPtr, int> DeviceListExtendedFree;
    public delegate* unmanaged<IntPtr*, byte*, int, int> DeviceNewWithOptions;
    public delegate* unmanaged<IntPtr, int> DeviceFree;

    // lockdown.h
    public delegate* unmanaged<IntPtr, IntPtr*, byte*, int> LockdownClientNew;
    public delegate* unmanaged<IntPtr, IntPtr*, byte*, int> LockdownClientNewWithHandshake;
    public delegate* unmanaged<IntPtr, byte*, byte*, IntPtr*, int> LockdownGetValue;
    public delegate* unmanaged<IntPtr, byte*, IntPtr*, int> LockdownStartService;
    public delegate* unmanaged<IntPtr, int> LockdownServiceDescriptorFree;
    public delegate* unmanaged<IntPtr, int> LockdownClientFree;

    // afc.h
    public delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int> AfcClientNew;
    public delegate* unmanaged<IntPtr, int> AfcClientFree;
    public delegate* unmanaged<IntPtr, IntPtr*, int> AfcGetDeviceInfo;
    public delegate* unmanaged<IntPtr, byte*, IntPtr*, int> AfcReadDirectory;
    public delegate* unmanaged<IntPtr, byte*, IntPtr*, int> AfcGetFileInfo;
    public delegate* unmanaged<IntPtr, int> AfcDictionaryFree;
    public delegate* unmanaged<IntPtr, byte*, int, ulong*, int> AfcFileOpen;
    public delegate* unmanaged<IntPtr, ulong, int> AfcFileClose;
    public delegate* unmanaged<IntPtr, ulong, byte*, uint, uint*, int> AfcFileRead;
    public delegate* unmanaged<IntPtr, ulong, byte*, uint, uint*, int> AfcFileWrite;
    public delegate* unmanaged<IntPtr, ulong, long, int, int> AfcFileSeek;
    public delegate* unmanaged<IntPtr, byte*, int> AfcMakeDirectory;
    public delegate* unmanaged<IntPtr, byte*, int> AfcRemovePath;
    /// <summary>Optional (libimobiledevice 1.2.1+): null when missing, a folder is then emptied item by item.</summary>
    public delegate* unmanaged<IntPtr, byte*, int> AfcRemovePathAndContents;
    public delegate* unmanaged<IntPtr, byte*, byte*, int> AfcRenamePath;
    public delegate* unmanaged<IntPtr, byte*, ulong, int> AfcSetFileTime;

    // house_arrest.h
    public delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int> HouseArrestClientNew;
    public delegate* unmanaged<IntPtr, byte*, byte*, int> HouseArrestSendCommand;
    public delegate* unmanaged<IntPtr, IntPtr*, int> HouseArrestGetResult;
    public delegate* unmanaged<IntPtr, IntPtr*, int> AfcClientNewFromHouseArrestClient;
    public delegate* unmanaged<IntPtr, int> HouseArrestClientFree;

    // installation_proxy.h
    public delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int> InstproxyClientNew;
    public delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int> InstproxyBrowse;
    public delegate* unmanaged<IntPtr, int> InstproxyClientFree;

    // plist.h (libplist-2.0)
    public delegate* unmanaged<IntPtr> PlistNewDict;
    public delegate* unmanaged<IntPtr> PlistNewArray;
    public delegate* unmanaged<byte*, IntPtr> PlistNewString;
    public delegate* unmanaged<IntPtr, byte*, IntPtr, void> PlistDictSetItem;
    public delegate* unmanaged<IntPtr, IntPtr, void> PlistArrayAppendItem;
    public delegate* unmanaged<IntPtr, uint> PlistArrayGetSize;
    public delegate* unmanaged<IntPtr, uint, IntPtr> PlistArrayGetItem;
    public delegate* unmanaged<IntPtr, byte*, IntPtr> PlistDictGetItem;
    public delegate* unmanaged<IntPtr, IntPtr*, void> PlistGetStringVal;
    public delegate* unmanaged<IntPtr, byte*, void> PlistGetBoolVal;
    public delegate* unmanaged<IntPtr, void> PlistFree;
    /// <summary>Optional (libplist 2.3+): frees what libplist allocated; else the C library's free().</summary>
    public delegate* unmanaged<IntPtr, void> PlistMemFree;

    /// <summary>The file that was loaded.</summary>
    public string File { get; private init; } = string.Empty;

    /// <summary>The files tried, in order (only <c>FM_LIBIMOBILEDEVICE</c> when it is set).</summary>
    internal static IEnumerable<string> Candidates(string? overridePath, string programFolder)
    {
        if (!string.IsNullOrEmpty(overridePath))
        {
            yield return overridePath;
            yield break;
        }
        if (OperatingSystem.IsMacOS())
        {
            foreach (var name in (string[])["libimobiledevice-1.0.6.dylib", "libimobiledevice-1.0.dylib"])
            {
                yield return Path.Combine(programFolder, name);
                yield return Path.GetFullPath(Path.Combine(programFolder, "..", "Frameworks", name));
                yield return "/opt/homebrew/lib/" + name; // Homebrew on Apple silicon
                yield return "/usr/local/lib/" + name; // Homebrew on Intel
                yield return "/opt/local/lib/" + name; // MacPorts
            }
        }
        else if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(programFolder, "libimobiledevice-1.0.dll");
            yield return Path.Combine(programFolder, "imobiledevice.dll");
        }
        else
        {
            yield return "libimobiledevice-1.0.so.6";
            yield return "libimobiledevice-1.0.so";
        }
    }

    /// <summary>libplist beside libimobiledevice (Windows needs it: GetProcAddress does not look into dependencies).</summary>
    private static IEnumerable<string> PlistCandidates(string imobiledevice)
    {
        var folder = Path.GetDirectoryName(imobiledevice);
        string[] names = OperatingSystem.IsMacOS() ? ["libplist-2.0.12.dylib", "libplist-2.0.4.dylib", "libplist-2.0.3.dylib", "libplist-2.0.dylib"]
            : OperatingSystem.IsWindows() ? ["libplist-2.0.dll", "plist.dll"]
            : ["libplist-2.0.so.4", "libplist-2.0.so.3", "libplist-2.0.so"];
        foreach (var name in names)
        {
            if (!string.IsNullOrEmpty(folder))
            {
                yield return Path.Combine(folder, name);
            }
            yield return name;
        }
    }

    /// <summary>
    /// Loads the libraries and binds every function; null (and the reason in <paramref name="problem"/>) when they are
    /// not there or not usable. Never throws.
    /// </summary>
    public static LibIMobileDeviceNative? Load(string? overridePath, string programFolder, out string? problem)
    {
        problem = "libimobiledevice is not installed.";
        if (IntPtr.Size != 8)
        {
            problem = "libimobiledevice is used by 64-bit programs only.";
            return null;
        }
        foreach (var candidate in Candidates(overridePath, programFolder))
        {
            if (!NativeLibrary.TryLoad(candidate, out var library))
            {
                continue;
            }
            try
            {
                var native = new LibIMobileDeviceNative { File = candidate };
                native.Bind(library, candidate);
                problem = null;
                return native;
            }
            catch (EntryPointNotFoundException ex)
            {
                problem = $"libimobiledevice ({candidate}) cannot be used: {ex.Message}";
                System.Diagnostics.Trace.TraceWarning(problem);
            }
        }
        return null;
    }

    private void Bind(IntPtr library, string file)
    {
        IntPtr F(string name) => NativeLibrary.GetExport(library, name);
        IntPtr Optional(string name) => NativeLibrary.TryGetExport(library, name, out var address) ? address : IntPtr.Zero;

        GetDeviceListExtended = (delegate* unmanaged<IntPtr*, int*, int>)F("idevice_get_device_list_extended");
        DeviceListExtendedFree = (delegate* unmanaged<IntPtr, int>)F("idevice_device_list_extended_free");
        DeviceNewWithOptions = (delegate* unmanaged<IntPtr*, byte*, int, int>)F("idevice_new_with_options");
        DeviceFree = (delegate* unmanaged<IntPtr, int>)F("idevice_free");

        LockdownClientNew = (delegate* unmanaged<IntPtr, IntPtr*, byte*, int>)F("lockdownd_client_new");
        LockdownClientNewWithHandshake = (delegate* unmanaged<IntPtr, IntPtr*, byte*, int>)F("lockdownd_client_new_with_handshake");
        LockdownGetValue = (delegate* unmanaged<IntPtr, byte*, byte*, IntPtr*, int>)F("lockdownd_get_value");
        LockdownStartService = (delegate* unmanaged<IntPtr, byte*, IntPtr*, int>)F("lockdownd_start_service");
        LockdownServiceDescriptorFree = (delegate* unmanaged<IntPtr, int>)F("lockdownd_service_descriptor_free");
        LockdownClientFree = (delegate* unmanaged<IntPtr, int>)F("lockdownd_client_free");

        AfcClientNew = (delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)F("afc_client_new");
        AfcClientFree = (delegate* unmanaged<IntPtr, int>)F("afc_client_free");
        AfcGetDeviceInfo = (delegate* unmanaged<IntPtr, IntPtr*, int>)F("afc_get_device_info");
        AfcReadDirectory = (delegate* unmanaged<IntPtr, byte*, IntPtr*, int>)F("afc_read_directory");
        AfcGetFileInfo = (delegate* unmanaged<IntPtr, byte*, IntPtr*, int>)F("afc_get_file_info");
        AfcDictionaryFree = (delegate* unmanaged<IntPtr, int>)F("afc_dictionary_free");
        AfcFileOpen = (delegate* unmanaged<IntPtr, byte*, int, ulong*, int>)F("afc_file_open");
        AfcFileClose = (delegate* unmanaged<IntPtr, ulong, int>)F("afc_file_close");
        AfcFileRead = (delegate* unmanaged<IntPtr, ulong, byte*, uint, uint*, int>)F("afc_file_read");
        AfcFileWrite = (delegate* unmanaged<IntPtr, ulong, byte*, uint, uint*, int>)F("afc_file_write");
        AfcFileSeek = (delegate* unmanaged<IntPtr, ulong, long, int, int>)F("afc_file_seek");
        AfcMakeDirectory = (delegate* unmanaged<IntPtr, byte*, int>)F("afc_make_directory");
        AfcRemovePath = (delegate* unmanaged<IntPtr, byte*, int>)F("afc_remove_path");
        AfcRemovePathAndContents = (delegate* unmanaged<IntPtr, byte*, int>)Optional("afc_remove_path_and_contents");
        AfcRenamePath = (delegate* unmanaged<IntPtr, byte*, byte*, int>)F("afc_rename_path");
        AfcSetFileTime = (delegate* unmanaged<IntPtr, byte*, ulong, int>)F("afc_set_file_time");

        HouseArrestClientNew = (delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)F("house_arrest_client_new");
        HouseArrestSendCommand = (delegate* unmanaged<IntPtr, byte*, byte*, int>)F("house_arrest_send_command");
        HouseArrestGetResult = (delegate* unmanaged<IntPtr, IntPtr*, int>)F("house_arrest_get_result");
        AfcClientNewFromHouseArrestClient = (delegate* unmanaged<IntPtr, IntPtr*, int>)F("afc_client_new_from_house_arrest_client");
        HouseArrestClientFree = (delegate* unmanaged<IntPtr, int>)F("house_arrest_client_free");

        InstproxyClientNew = (delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)F("instproxy_client_new");
        InstproxyBrowse = (delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)F("instproxy_browse");
        InstproxyClientFree = (delegate* unmanaged<IntPtr, int>)F("instproxy_client_free");

        // libplist: through libimobiledevice's own dependencies (dlsym looks there), else the file beside it
        var plist = library;
        if (!NativeLibrary.TryGetExport(library, "plist_new_dict", out _))
        {
            plist = IntPtr.Zero;
            foreach (var candidate in PlistCandidates(file))
            {
                if (NativeLibrary.TryLoad(candidate, out var loaded))
                {
                    plist = loaded;
                    break;
                }
            }
            if (plist == IntPtr.Zero)
            {
                throw new EntryPointNotFoundException("libplist-2.0 was not found beside libimobiledevice.");
            }
        }
        IntPtr P(string name) => NativeLibrary.GetExport(plist, name);
        PlistNewDict = (delegate* unmanaged<IntPtr>)P("plist_new_dict");
        PlistNewArray = (delegate* unmanaged<IntPtr>)P("plist_new_array");
        PlistNewString = (delegate* unmanaged<byte*, IntPtr>)P("plist_new_string");
        PlistDictSetItem = (delegate* unmanaged<IntPtr, byte*, IntPtr, void>)P("plist_dict_set_item");
        PlistArrayAppendItem = (delegate* unmanaged<IntPtr, IntPtr, void>)P("plist_array_append_item");
        PlistArrayGetSize = (delegate* unmanaged<IntPtr, uint>)P("plist_array_get_size");
        PlistArrayGetItem = (delegate* unmanaged<IntPtr, uint, IntPtr>)P("plist_array_get_item");
        PlistDictGetItem = (delegate* unmanaged<IntPtr, byte*, IntPtr>)P("plist_dict_get_item");
        PlistGetStringVal = (delegate* unmanaged<IntPtr, IntPtr*, void>)P("plist_get_string_val");
        PlistGetBoolVal = (delegate* unmanaged<IntPtr, byte*, void>)P("plist_get_bool_val");
        PlistFree = (delegate* unmanaged<IntPtr, void>)P("plist_free");
        PlistMemFree = (delegate* unmanaged<IntPtr, void>)(NativeLibrary.TryGetExport(plist, "plist_mem_free", out var memFree) ? memFree : IntPtr.Zero);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>A NUL-terminated UTF-8 copy of a text for a <c>const char*</c> argument.</summary>
    public static byte[] Utf8(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    public static string? Text(IntPtr text) => text == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(text);

    /// <summary>The texts of a NULL-terminated <c>char**</c> list (AFC's directory and key / value lists).</summary>
    public static List<string> Strings(IntPtr list)
    {
        var result = new List<string>();
        if (list == IntPtr.Zero)
        {
            return result;
        }
        for (var item = (IntPtr*)list; *item != IntPtr.Zero; item++)
        {
            result.Add(Marshal.PtrToStringUTF8(*item) ?? string.Empty);
        }
        return result;
    }

    /// <summary>A string node's text (copied, the copy freed); null for another kind of node.</summary>
    public string? PlistString(IntPtr node)
    {
        if (node == IntPtr.Zero)
        {
            return null;
        }
        IntPtr value = IntPtr.Zero;
        PlistGetStringVal(node, &value);
        if (value == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUTF8(value);
        }
        finally
        {
            if (PlistMemFree != null)
            {
                PlistMemFree(value);
            }
            else
            {
                NativeMemory.Free((void*)value);
            }
        }
    }

    public string? PlistDictString(IntPtr dict, string key)
    {
        if (dict == IntPtr.Zero)
        {
            return null;
        }
        fixed (byte* k = Utf8(key))
        {
            return PlistString(PlistDictGetItem(dict, k));
        }
    }

    public bool? PlistDictBool(IntPtr dict, string key)
    {
        if (dict == IntPtr.Zero)
        {
            return null;
        }
        IntPtr node;
        fixed (byte* k = Utf8(key))
        {
            node = PlistDictGetItem(dict, k);
        }
        if (node == IntPtr.Zero)
        {
            return null;
        }
        byte value = 0xFF; // left alone when the node is not a boolean
        PlistGetBoolVal(node, &value);
        if (value != 0xFF)
        {
            return value != 0;
        }
        return PlistString(node) is { } text ? text is "YES" or "true" or "1" : null;
    }

    public void PlistDictSet(IntPtr dict, string key, IntPtr item)
    {
        fixed (byte* k = Utf8(key))
        {
            PlistDictSetItem(dict, k, item);
        }
    }

    public IntPtr PlistStringNode(string text)
    {
        fixed (byte* t = Utf8(text))
        {
            return PlistNewString(t);
        }
    }
}
