using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NextCommander.Platform;

/// <summary>
/// Locked encrypted volumes in the drive list (user's request, 19 December 2026): a BitLocker drive of Windows (its
/// volume answers FVE_E_LOCKED_VOLUME) and a LUKS partition of Linux (lsblk's crypto_LUKS without an opened child). Choosing
/// one unlocks it: Windows shows its own unlock window (the shell's "unlock-bde" verb, as Explorer does; no administrator
/// needed), Linux asks for the passphrase and opens it with udisks (<c>udisksctl unlock</c>, polkit decides; then mounted).
/// Not yet tried on a real BitLocker or LUKS volume.
/// </summary>
public static partial class EncryptedDrives
{
    /// <summary>Test hook: unlocks instead of the system (the drive, the password asker) → the folder, or null.</summary>
    public static Func<DriveItem, Func<bool, Task<string?>>, Task<string?>>? Override { get; set; }

    /// <summary>How long Windows' unlock window is waited for.</summary>
    public static TimeSpan WindowsWait { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Unlocks <paramref name="drive"/> and returns its folder; null when the user gave up. <paramref name="askPassword"/>
    /// is called with true after a wrong passphrase (Linux; Windows asks in its own window). Throws <see cref="IOException"/>
    /// when it cannot be unlocked.
    /// </summary>
    public static async Task<string?> UnlockAsync(DriveItem drive, Func<bool, Task<string?>> askPassword, CancellationToken cancellationToken)
    {
        if (Override is { } fake)
        {
            return await fake(drive, askPassword).ConfigureAwait(false);
        }
        if (OperatingSystem.IsWindows())
        {
            return await UnlockWindowsAsync(drive, cancellationToken).ConfigureAwait(false);
        }
        if (OperatingSystem.IsLinux() && drive.Device is { } device)
        {
            return await UnlockLuksAsync(device, askPassword, cancellationToken).ConfigureAwait(false);
        }
        throw new IOException($"{drive.Name} cannot be unlocked here.");
    }

    // ---- Linux ----

    private static async Task<string?> UnlockLuksAsync(string device, Func<bool, Task<string?>> askPassword, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var password = await askPassword(attempt > 0).ConfigureAwait(false);
            if (password is null)
            {
                return null;
            }
            var (exit, output, error) = await Task.Run(() => RunWithInput("udisksctl", ["unlock", "-b", device, "--key-file", "/dev/stdin"], password),
                cancellationToken).ConfigureAwait(false);
            if (exit == 0 && OpenedDevice(output) is { } opened)
            {
                return await Linux.LinuxDisks.MountAsync(opened, cancellationToken).ConfigureAwait(false);
            }
            if (exit == -1)
            {
                throw new IOException($"{device} could not be unlocked: udisksctl is not there ({error.Trim()}).");
            }
            if (!IsWrongPassphrase(error))
            {
                throw new IOException($"{device} could not be unlocked: {(error.Length > 0 ? error.Trim() : output.Trim())}");
            }
        }
        return null;
    }

    /// <summary>"Unlocked /dev/sdb2 as /dev/dm-3." → /dev/dm-3.</summary>
    public static string? OpenedDevice(string output)
    {
        var at = output.LastIndexOf(" as ", StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }
        var device = output[(at + 4)..].Trim().TrimEnd('.');
        return device.StartsWith("/dev/", StringComparison.Ordinal) ? device : null;
    }

    /// <summary>udisks' answer to a wrong passphrase (cryptsetup's "No key available with this passphrase", "Operation not permitted").</summary>
    public static bool IsWrongPassphrase(string error) =>
        error.Contains("No key available", StringComparison.OrdinalIgnoreCase)
        || error.Contains("Operation not permitted", StringComparison.OrdinalIgnoreCase)
        || error.Contains("Failed to activate device", StringComparison.OrdinalIgnoreCase)
        || error.Contains("wrong passphrase", StringComparison.OrdinalIgnoreCase);

    private static (int Exit, string Output, string Error) RunWithInput(string program, string[] arguments, string input)
    {
        try
        {
            var info = new ProcessStartInfo(program)
            {
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, string.Empty, string.Empty);
            }
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(input); // the passphrase as it is, without a line end (a key file is read whole)
            process.StandardInput.Close();
            if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
            {
                process.Kill(entireProcessTree: true);
                return (1, string.Empty, "timed out");
            }
            return (process.ExitCode, output.Result, error.Result);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (-1, string.Empty, ex.Message);
        }
    }

    // ---- Windows ----

    /// <summary>FVE_E_LOCKED_VOLUME: "This drive is locked by BitLocker Drive Encryption."</summary>
    private const int LockedVolume = unchecked((int)0x80310000);

    /// <summary>Whether a drive letter's volume is locked by BitLocker (its volume information answers FVE_E_LOCKED_VOLUME).</summary>
    [SupportedOSPlatform("windows")]
    public static bool IsBitLockerLocked(string root)
    {
        var name = new char[261];
        var fileSystem = new char[261];
        return !GetVolumeInformationW(root, name, name.Length, out _, out _, out _, fileSystem, fileSystem.Length)
            && Marshal.GetLastWin32Error() == LockedVolume;
    }

    [SupportedOSPlatform("windows")]
    private static async Task<string?> UnlockWindowsAsync(DriveItem drive, CancellationToken cancellationToken)
    {
        var root = drive.RootPath;
        try
        {
            Process.Start(new ProcessStartInfo(root) { UseShellExecute = true, Verb = "unlock-bde" })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new IOException($"{drive.Name} could not be unlocked: {ex.Message}", ex);
        }
        var until = DateTime.UtcNow + WindowsWait;
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            if (!IsBitLockerLocked(root))
            {
                return root;
            }
        }
        return null; // the window was closed without unlocking
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVolumeInformationW(string root, [Out] char[] name, int nameSize, out uint serial, out uint maxComponent,
        out uint flags, [Out] char[] fileSystem, int fileSystemSize);
}
