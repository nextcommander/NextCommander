namespace NextCommander.Platform.Ios.LibIMobileDevice;

/// <summary>
/// The libimobiledevice of the system (<see cref="LibIMobileDeviceNative"/>), loaded at the first use; without it no
/// devices and no error.
/// </summary>
public sealed unsafe class NativeLibIMobileDevice : ILibIMobileDevice
{
    public static NativeLibIMobileDevice Instance { get; } = new();

    /// <summary>The label lockdownd sees (the device's log, its "Trust" pairing record).</summary>
    internal const string Label = "NextCommander";

    private readonly Lock _lock = new();
    private readonly string? _overridePath;
    private readonly bool _useOverride;
    private bool _tried;
    private LibIMobileDeviceNative? _native;

    public NativeLibIMobileDevice()
    {
    }

    /// <summary>For tests: this file instead of <c>FM_LIBIMOBILEDEVICE</c> and the usual places.</summary>
    internal NativeLibIMobileDevice(string overridePath)
    {
        _overridePath = overridePath;
        _useOverride = true;
    }

    /// <summary>Why the library cannot be used (after <see cref="IsAvailable"/> said no).</summary>
    public string? Problem { get; private set; }

    public bool IsAvailable => Native is not null;

    private LibIMobileDeviceNative? Native
    {
        get
        {
            lock (_lock)
            {
                if (!_tried)
                {
                    _tried = true;
                    try
                    {
                        _native = LibIMobileDeviceNative.Load(_useOverride ? _overridePath : Environment.GetEnvironmentVariable("FM_LIBIMOBILEDEVICE"),
                            AppContext.BaseDirectory, out var problem);
                        Problem = problem;
                    }
                    catch (Exception ex) when (ex is BadImageFormatException or DllNotFoundException or InvalidOperationException or ArgumentException)
                    {
                        Problem = ex.Message;
                    }
                }
                return _native;
            }
        }
    }

    private LibIMobileDeviceNative Required => Native ?? throw new IOException(Problem ?? "libimobiledevice is not installed.");

    public IReadOnlyList<(string Udid, bool OverNetwork)> ListUdids()
    {
        var native = Required;
        IntPtr list = IntPtr.Zero;
        var count = 0;
        var error = native.GetDeviceListExtended(&list, &count);
        try
        {
            if (error == LibIMobileDeviceNative.IdeviceNoDevice || list == IntPtr.Zero)
            {
                return []; // usbmuxd not running, or nothing connected
            }
            if (error != 0)
            {
                throw new IOException($"The iOS devices could not be listed (libimobiledevice error {error}).");
            }
            var result = new List<(string, bool)>();
            for (var i = 0; i < count; i++)
            {
                var info = ((IntPtr*)list)[i];
                if (info == IntPtr.Zero)
                {
                    break;
                }
                var udid = LibIMobileDeviceNative.Text(*(IntPtr*)((byte*)info + LibIMobileDeviceNative.InfoUdid));
                var type = *(int*)((byte*)info + LibIMobileDeviceNative.InfoConnType);
                if (!string.IsNullOrEmpty(udid))
                {
                    result.Add((udid, type == LibIMobileDeviceNative.ConnectionNetwork));
                }
            }
            return result;
        }
        finally
        {
            if (list != IntPtr.Zero)
            {
                native.DeviceListExtendedFree(list);
            }
        }
    }

    public IosDeviceInfo Describe(string udid, bool overNetwork)
    {
        var native = Required;
        var device = NativeIosDevice.Connect(native, udid);
        try
        {
            IntPtr lockdown = IntPtr.Zero;
            int error;
            fixed (byte* label = LibIMobileDeviceNative.Utf8(Label))
            {
                error = native.LockdownClientNew(device, &lockdown, label); // no session: works before the user trusts the computer
            }
            if (error != 0)
            {
                throw NativeIosDevice.LockdownError(error, "The device could not be read");
            }
            try
            {
                var name = NativeIosDevice.GetString(native, lockdown, "DeviceName");
                var product = NativeIosDevice.GetString(native, lockdown, "ProductType");
                return new IosDeviceInfo(udid, Clean(name) ?? Clean(product) ?? "iPhone", product, overNetwork);
            }
            finally
            {
                native.LockdownClientFree(lockdown);
            }
        }
        finally
        {
            native.DeviceFree(device);
        }
    }

    public IIosDevice Open(string udid)
    {
        var info = Describe(udid, overNetwork: false);
        return new NativeIosDevice(Required, info);
    }

    private static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }
        var chars = name.Trim().Select(c => c is '/' or '\\' || char.IsControl(c) ? ' ' : c).ToArray();
        return new string(chars).Trim();
    }
}
