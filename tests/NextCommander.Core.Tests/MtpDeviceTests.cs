using System.Diagnostics;
using NextCommander.Core.Vfs;
using NextCommander.Platform.Mtp;
using NextCommander.Platform.Mtp.LibMtp;
using Xunit;

namespace NextCommander.Core.Tests;

/// <summary>
/// A real phone or camera through libmtp (Linux, macOS), run only with <c>FM_TEST_MTP=1</c> and the device plugged in,
/// unlocked and in "File transfer" mode (on macOS libmtp comes from the installed app or <c>FM_LIBMTP</c>). Everything is
/// done in a folder of its own on the first storage, which is deleted at the end; nothing else on the device is touched.
/// </summary>
public sealed class MtpDeviceTests(ITestOutputHelper output)
{
    private static bool Enabled => Environment.GetEnvironmentVariable("FM_TEST_MTP") == "1" && !OperatingSystem.IsWindows();

    private static IUsbDevices Usb() => OperatingSystem.IsMacOS() ? new MacUsbDevices() : new SysfsUsbDevices();

    [Fact]
    public async Task A_real_device_lists_reads_writes_renames_and_deletes()
    {
        if (!Enabled)
        {
            return;
        }
        Assert.True(NativeLibMtp.Instance.IsAvailable, "libmtp was not found (FM_LIBMTP names the file)");
        var source = new LibMtpDeviceSource(NativeLibMtp.Instance, Usb());
        using var provider = new MtpFileSystemProvider(source);
        var clock = Stopwatch.StartNew();

        var devices = await provider.ListAsync(MtpFileSystemProvider.Root, CancellationToken.None);
        output.WriteLine($"devices ({clock.ElapsedMilliseconds} ms): {string.Join(", ", devices.Select(d => d.Name))}");
        var device = Assert.Single(devices);

        clock.Restart();
        var storages = await provider.ListAsync(device.Path, CancellationToken.None);
        output.WriteLine($"storages ({clock.ElapsedMilliseconds} ms): {string.Join(", ", storages.Select(s => s.Name))}");
        var storage = storages.First(s => s.IsDirectory);

        clock.Restart();
        var top = await provider.ListAsync(storage.Path, CancellationToken.None);
        output.WriteLine($"{storage.Name} ({clock.ElapsedMilliseconds} ms): {top.Count} entries, {string.Join(", ", top.Take(12).Select(e => e.Name))}");
        Assert.NotEmpty(top);

        var folder = storage.Path.Combine("nc-mtp-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            await provider.CreateDirectoryAsync(folder, CancellationToken.None);
            var data = new byte[3 * 1024 * 1024 + 17];
            new Random(5).NextBytes(data);
            clock.Restart();
            await using (var write = await provider.OpenWriteAsync(folder.Combine("a.bin"), overwrite: false, CancellationToken.None))
            {
                await write.WriteAsync(data);
            }
            output.WriteLine($"wrote 3 MB ({clock.ElapsedMilliseconds} ms)");

            clock.Restart();
            var copy = new MemoryStream();
            await using (var read = await provider.OpenReadAsync(folder.Combine("a.bin"), CancellationToken.None))
            {
                await read.CopyToAsync(copy);
            }
            output.WriteLine($"read 3 MB ({clock.ElapsedMilliseconds} ms)");
            Assert.True(data.AsSpan().SequenceEqual(copy.ToArray()), "the bytes read differ from the bytes written");

            await provider.MoveAsync(folder.Combine("a.bin"), folder.Combine("b.bin"), overwrite: false, CancellationToken.None);
            var entries = await provider.ListAsync(folder, CancellationToken.None);
            var entry = Assert.Single(entries);
            Assert.Equal("b.bin", entry.Name);
            Assert.Equal(data.Length, entry.Size);
        }
        finally
        {
            await provider.DeleteAsync(folder, recursive: true, CancellationToken.None);
        }
        Assert.Null(await provider.GetEntryAsync(folder, CancellationToken.None));
    }
}
