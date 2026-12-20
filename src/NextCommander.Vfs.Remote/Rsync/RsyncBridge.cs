using System.Runtime.InteropServices;

namespace NextCommander.Vfs.Remote.Rsync;

/// <summary>
/// The "remote shell" rsync starts for the delta copy: the program itself started with <see cref="Switch"/> (no window).
/// It writes the command rsync wants to run on the server into the folder's "args" file, then joins its standard input to
/// the folder's "up" pipe and the "down" pipe to its standard output, where the program waiting in <see cref="RsyncDelta"/>
/// runs the command on its SSH session. It ends when the server's side has ended (as ssh does), not waiting for rsync to
/// close its input.
/// <para>
/// rsync may hand over its socket non-blocking (openrsync, macOS' rsync, does): a plain <c>cat</c> stops at the first
/// "Resource temporarily unavailable". Reads and writes here wait with poll() on EAGAIN.
/// </para>
/// </summary>
public static partial class RsyncBridge
{
    /// <summary>The program's argument: <c>--rsync-bridge &lt;folder&gt; &lt;rsync's arguments ...&gt;</c>.</summary>
    public const string Switch = "--rsync-bridge";

    /// <summary>Runs the bridge; the exit code (0: the server's side ended, 1: the folder is not a bridge folder).</summary>
    public static int Run(string folder, IReadOnlyList<string> arguments)
    {
        if (OperatingSystem.IsWindows())
        {
            return 1;
        }
        var up = Path.Combine(folder, "up");
        var down = Path.Combine(folder, "down");
        if (!File.Exists(up) || !File.Exists(down) || File.Exists(Path.Combine(folder, "args")))
        {
            return 1;
        }
        var temporary = Path.Combine(folder, "args.tmp");
        File.WriteAllLines(temporary, arguments);
        File.Move(temporary, Path.Combine(folder, "args"));

        var toServer = new Thread(() =>
        {
            try
            {
                using var pipe = new FileStream(up, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1);
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = ReadFd(0, buffer)) > 0)
                {
                    pipe.Write(buffer, 0, read);
                    pipe.Flush();
                }
            }
            catch (IOException)
            {
                // the program stopped reading: nothing more to send
            }
        })
        { IsBackground = true, Name = "rsync bridge up" };
        toServer.Start();

        try
        {
            using var pipe = new FileStream(down, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = pipe.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (!WriteFd(1, buffer.AsSpan(0, read)))
                {
                    break; // rsync is gone
                }
            }
        }
        catch (IOException)
        {
            // the program went away
        }
        toServer.Join(TimeSpan.FromSeconds(1)); // what rsync still sent (its last words after the server's)
        return 0;
    }

    private const short PollIn = 0x1;
    private const short PollOut = 0x4;
    private const int Interrupted = 4; // EINTR, the same on Linux and macOS

    private static int WouldBlock => OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD() ? 35 : 11; // EAGAIN

    /// <summary>read(2), waiting on EAGAIN; 0 at the end (or an error).</summary>
    private static unsafe int ReadFd(int fd, byte[] buffer)
    {
        fixed (byte* pointer = buffer)
        {
            while (true)
            {
                var read = Native.Read(fd, pointer, buffer.Length);
                if (read >= 0)
                {
                    return (int)read;
                }
                var error = Marshal.GetLastPInvokeError();
                if (error == WouldBlock)
                {
                    Wait(fd, PollIn);
                }
                else if (error != Interrupted)
                {
                    return 0;
                }
            }
        }
    }

    /// <summary>write(2) of everything, waiting on EAGAIN; false when the other side is gone.</summary>
    private static unsafe bool WriteFd(int fd, ReadOnlySpan<byte> data)
    {
        fixed (byte* start = data)
        {
            var done = 0;
            while (done < data.Length)
            {
                var written = Native.Write(fd, start + done, data.Length - done);
                if (written >= 0)
                {
                    done += (int)written;
                    continue;
                }
                var error = Marshal.GetLastPInvokeError();
                if (error == WouldBlock)
                {
                    Wait(fd, PollOut);
                }
                else if (error != Interrupted)
                {
                    return false;
                }
            }
            return true;
        }
    }

    private static unsafe void Wait(int fd, short events)
    {
        var poll = new PollFd { Fd = fd, Events = events };
        _ = Native.Poll(&poll, 1, -1);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd
    {
        public int Fd;
        public short Events;
        public short Returned;
    }

    private static unsafe partial class Native
    {
        [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
        public static partial nint Read(int fd, byte* buffer, nint count);

        [LibraryImport("libc", EntryPoint = "write", SetLastError = true)]
        public static partial nint Write(int fd, byte* buffer, nint count);

        [LibraryImport("libc", EntryPoint = "poll", SetLastError = true)]
        public static partial int Poll(PollFd* fds, nuint count, int timeout); // nfds_t: 32 bits on macOS, 64 on Linux
    }
}
