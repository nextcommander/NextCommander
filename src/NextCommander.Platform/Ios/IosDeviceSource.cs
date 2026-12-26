using NextCommander.Platform.Mtp.LibMtp;

namespace NextCommander.Platform.Ios;

/// <summary>What the device source needs of libimobiledevice (the real one: <see cref="LibIMobileDevice.NativeLibIMobileDevice"/>; tests use a fake).</summary>
public interface ILibIMobileDevice
{
    /// <summary>False when libimobiledevice is not installed: no devices.</summary>
    bool IsAvailable { get; }

    /// <summary>The UDIDs usbmuxd knows now, with whether the device is reached over the network.</summary>
    IReadOnlyList<(string Udid, bool OverNetwork)> ListUdids();

    /// <summary>The name and model of a device (lockdownd without a session: works on a locked, untrusted device too).</summary>
    IosDeviceInfo Describe(string udid, bool overNetwork);

    IIosDevice Open(string udid);
}

/// <summary>
/// The iPhones and iPads of the system. usbmuxd is asked only when the USB devices change (<see cref="IUsbDevices.Signature"/>)
/// and an Apple device (vendor 0x05AC) is on the bus, for a while after a change (a device that was just plugged in is
/// listed by usbmuxd a moment later), or after <see cref="Rescan"/>. Without a USB view (Windows) at most every
/// <see cref="SearchEvery"/>. Names are read once per UDID.
/// </summary>
public sealed class IosDeviceSource(ILibIMobileDevice library, IUsbDevices? usb) : IIosDeviceSource
{
    /// <summary>Apple's USB vendor id.</summary>
    public const int AppleVendorId = 0x05AC;

    private readonly Lock _lock = new();
    private readonly Dictionary<string, IosDeviceInfo> _names = new(StringComparer.OrdinalIgnoreCase);
    private Func<DateTime> _now = () => DateTime.UtcNow;
    private string? _signature;
    private DateTime _changedAt;
    private DateTime _searchedAt = DateTime.MinValue;
    private IReadOnlyList<IosDeviceInfo> _devices = [];

    /// <summary>After the USB devices change, usbmuxd is asked again for this long (at most every <see cref="SearchEvery"/>).</summary>
    internal static TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(15);

    internal static TimeSpan SearchEvery { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>A clock for tests.</summary>
    internal Func<DateTime> Clock { set => _now = value; }

    /// <summary>The source of the system: libimobiledevice when it is installed, the platform's USB view.</summary>
    public static IIosDeviceSource ForSystem()
    {
        IUsbDevices? usb = OperatingSystem.IsMacOS() ? new MacUsbDevices() : OperatingSystem.IsLinux() ? new SysfsUsbDevices() : null;
        return new IosDeviceSource(LibIMobileDevice.NativeLibIMobileDevice.Instance, usb);
    }

    public void Rescan()
    {
        lock (_lock)
        {
            _signature = null;
            _searchedAt = DateTime.MinValue;
        }
    }

    public IReadOnlyList<IosDeviceInfo> GetDevices()
    {
        var now = _now();
        string? signature = null;
        try
        {
            signature = usb?.Signature();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
        }
        lock (_lock)
        {
            if (usb is not null && _signature is not null && signature != _signature)
            {
                _changedAt = now;
            }
            var settling = now - _changedAt < Settle && now - _searchedAt >= SearchEvery;
            var due = usb is null ? now - _searchedAt >= SearchEvery : signature != _signature || _signature is null || settling;
            if (!due)
            {
                return _devices;
            }
        }
        var devices = Search();
        lock (_lock)
        {
            if (usb is not null && _signature is null)
            {
                _changedAt = now; // the first search (or after Rescan): the device may still be coming
            }
            _signature = signature;
            _searchedAt = now;
            _devices = devices;
        }
        return devices;
    }

    private IReadOnlyList<IosDeviceInfo> Search()
    {
        try
        {
            // no Apple device on the bus: the library is not even loaded
            if (usb is not null && !usb.List().Any(d => d.VendorId == AppleVendorId))
            {
                return [];
            }
            if (!library.IsAvailable)
            {
                return [];
            }
            var result = new List<IosDeviceInfo>();
            foreach (var (udid, network) in library.ListUdids())
            {
                if (result.Any(d => string.Equals(d.Udid, udid, StringComparison.OrdinalIgnoreCase)))
                {
                    continue; // over USB and the network: once
                }
                IosDeviceInfo? info;
                lock (_lock)
                {
                    _names.TryGetValue(udid, out info);
                }
                if (info is null)
                {
                    try
                    {
                        info = library.Describe(udid, network);
                    }
                    catch (IOException ex)
                    {
                        System.Diagnostics.Trace.TraceWarning($"iOS device {udid} could not be described: {ex.Message}");
                        info = new IosDeviceInfo(udid, "iPhone", null, network); // not kept: asked again next time
                        result.Add(info);
                        continue;
                    }
                    lock (_lock)
                    {
                        _names[udid] = info;
                    }
                }
                result.Add(info with { OverNetwork = network });
            }
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            System.Diagnostics.Trace.TraceWarning("iOS devices could not be listed: " + ex.Message);
            return [];
        }
    }

    public IIosDevice Open(string udid) => library.Open(udid);
}
