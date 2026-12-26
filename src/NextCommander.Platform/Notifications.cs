using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NextCommander.Platform;

/// <summary>
/// The system's notifications (user's request, 19 December 2026: a long job that finished while the window was in the
/// background): Linux through notify-send, else the desktop's D-Bus service through gdbus; Windows a balloon of the
/// program's own notification-area icon, which Windows 10 / 11 show as a notification of the program; macOS through
/// osascript (shown as Script Editor's).
/// </summary>
public static class Notifications
{
    /// <summary>Tests: the notifications in place of the system's (title, text).</summary>
    public static Action<string, string>? Override { get; set; }

    public static bool Available => Override is not null || OperatingSystem.IsLinux() || OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>Shows a notification (in the background; nothing when the system cannot).</summary>
    /// <param name="window">Windows: the main window's handle, which owns the balloon's icon.</param>
    public static void Show(string title, string text, IntPtr window = default)
    {
        if (Override is { } fake)
        {
            fake(title, text);
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    WindowsBalloon.Show(window, title, text);
                }
                else if (OperatingSystem.IsLinux())
                {
                    if (!Run("notify-send", ["--app-name=NextCommander", "--icon=nextcommander", title, text]))
                    {
                        Run("gdbus", ["call", "--session", "--dest", "org.freedesktop.Notifications", "--object-path", "/org/freedesktop/Notifications",
                            "--method", "org.freedesktop.Notifications.Notify", "NextCommander", "0", "nextcommander", title, text, "[]", "{}", "8000"]);
                    }
                }
                else if (OperatingSystem.IsMacOS())
                {
                    Run("/usr/bin/osascript", ["-e", "on run argv", "-e", "display notification (item 2 of argv) with title \"NextCommander\" subtitle (item 1 of argv)",
                        "-e", "end run", title, text]);
                }
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ExternalException)
            {
            }
        });
    }

    private static bool Run(string program, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return false;
            }
            _ = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10_000))
            {
                process.Kill();
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Windows: a notification-area icon of the program with a balloon (NIF_INFO), taken away again after a while.</summary>
    private static class WindowsBalloon
    {
        private const uint Add = 0, Delete = 2;
        private const uint MessageFlag = 0x1, IconFlag = 0x2, TipFlag = 0x4, InfoFlag = 0x10;
        private const uint InfoIcon = 0x1;
        private const uint Id = 0x4E43; // "NC"

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NotifyIconData
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public uint Flags;
            public uint CallbackMessage;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Tip;
            public uint State;
            public uint StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string Info;
            public uint TimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
            public string InfoTitle;
            public uint InfoFlags;
            public Guid Item;
            public IntPtr BalloonIcon;
        }

        public static void Show(IntPtr window, string title, string text)
        {
            if (window == IntPtr.Zero)
            {
                return;
            }
            var icon = ExtractIconW(IntPtr.Zero, Environment.ProcessPath ?? string.Empty, 0);
            var data = new NotifyIconData
            {
                Size = (uint)Marshal.SizeOf<NotifyIconData>(),
                Window = window,
                Id = Id,
                Flags = MessageFlag | IconFlag | TipFlag | InfoFlag,
                CallbackMessage = 0x8000 + 0x4E, // WM_APP + n: nothing listens
                Icon = icon,
                Tip = "NextCommander",
                Info = text.Length > 255 ? text[..255] : text,
                InfoTitle = title.Length > 63 ? title[..63] : title,
                InfoFlags = InfoIcon,
            };
            Shell_NotifyIconW(Delete, ref data); // an earlier one still there
            if (Shell_NotifyIconW(Add, ref data))
            {
                Thread.Sleep(TimeSpan.FromSeconds(15)); // the balloon is shown; the icon must stay until then
                Shell_NotifyIconW(Delete, ref data);
            }
            if (icon != IntPtr.Zero)
            {
                DestroyIcon(icon);
            }
        }

#pragma warning disable SYSLIB1054 // DllImport: the structure's fixed-size strings
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Shell_NotifyIconW(uint message, ref NotifyIconData data);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr ExtractIconW(IntPtr instance, string file, int index);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr icon);
#pragma warning restore SYSLIB1054
    }
}
