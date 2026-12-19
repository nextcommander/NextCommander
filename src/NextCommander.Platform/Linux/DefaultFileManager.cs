using System.Diagnostics;

namespace NextCommander.Platform.Linux;

/// <summary>
/// NextCommander as the desktop's file manager (user's request, 19 December 2026): the default program of folders
/// (<c>xdg-mime default nextcommander.desktop inode/directory</c>, the program there before kept to give back), a D-Bus
/// activation file for <c>org.freedesktop.FileManager1</c> (other programs' "Show in folder" starts NextCommander, which
/// then answers on the bus: App <c>Services/FileManagerBus</c>), and "Open in NextCommander" in Dolphin (a KIO service
/// menu) and GNOME Files (a Nautilus script). Not yet tried on a real Linux desktop.
/// </summary>
public static class DefaultFileManager
{
    public const string BusName = "org.freedesktop.FileManager1";

    public const string DesktopFile = "nextcommander.desktop";

    private const string Folders = "inode/directory";

    /// <summary>Test hook: the home folder (else the user's).</summary>
    public static string? HomeOverride { get; set; }

    /// <summary>Test hook: runs xdg-mime (arguments → exit code, output) instead of the program.</summary>
    public static Func<string[], (int Exit, string Output)>? XdgMimeOverride { get; set; }

    private static string Home => HomeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static string DataHome =>
        HomeOverride is null && Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data ? data : Path.Combine(Home, ".local", "share");

    /// <summary>The D-Bus activation file of the file manager's name.</summary>
    public static string ServiceFile => Path.Combine(DataHome, "dbus-1", "services", BusName + ".service");

    /// <summary>Dolphin's service menu (KDE 5 and 6 read this folder).</summary>
    public static string DolphinMenu => Path.Combine(DataHome, "kio", "servicemenus", "nextcommander.desktop");

    /// <summary>GNOME Files' script (its Scripts submenu).</summary>
    public static string NautilusScript => Path.Combine(DataHome, "nautilus", "scripts", "Open in NextCommander");

    /// <summary>The program of folders now (a .desktop file name), or null.</summary>
    public static string? Current()
    {
        var (exit, output) = XdgMime("query", "default", Folders);
        return exit == 0 && output.Trim() is { Length: > 0 } name ? name : null;
    }

    /// <summary>Whether NextCommander opens folders.</summary>
    public static bool IsDefault() => string.Equals(Current(), DesktopFile, StringComparison.Ordinal);

    /// <summary>
    /// Makes NextCommander the program of folders and of "Show in folder"; returns the program that was there (to give it
    /// back with <see cref="Restore"/>). Throws <see cref="IOException"/> when xdg-mime is not there or fails.
    /// </summary>
    public static string? MakeDefault(string program)
    {
        var previous = Current();
        var (exit, output) = XdgMime("default", DesktopFile, Folders);
        if (exit != 0)
        {
            throw new IOException($"NextCommander could not be made the program of folders: {output.Trim()}");
        }
        Write(ServiceFile, $"[D-BUS Service]\nName={BusName}\nExec={Quote(program)}\n", executable: false);
        return string.Equals(previous, DesktopFile, StringComparison.Ordinal) ? null : previous;
    }

    /// <summary>Gives folders back to <paramref name="previous"/> (when there was one) and removes the activation file.</summary>
    public static void Restore(string? previous)
    {
        if (previous is { Length: > 0 } && IsDefault())
        {
            XdgMime("default", previous, Folders);
        }
        Delete(ServiceFile);
    }

    /// <summary>Whether the Dolphin / GNOME Files menu items are there.</summary>
    public static bool HasOpenInMenus() => File.Exists(DolphinMenu) || File.Exists(NautilusScript);

    /// <summary>Adds or removes "Open in NextCommander" in Dolphin and GNOME Files.</summary>
    public static void SetOpenInMenus(bool on, string program)
    {
        if (!on)
        {
            Delete(DolphinMenu);
            Delete(NautilusScript);
            return;
        }
        Write(DolphinMenu, $"""
            [Desktop Entry]
            Type=Service
            MimeType=inode/directory;application/octet-stream;
            Actions=openInNextCommander
            X-KDE-Priority=TopLevel

            [Desktop Action openInNextCommander]
            Name=Open in NextCommander
            Name[tr]=NextCommander'da aç
            Name[de]=In NextCommander öffnen
            Name[es]=Abrir en NextCommander
            Name[fr]=Ouvrir dans NextCommander
            Name[zh_CN]=在 NextCommander 中打开
            Icon=nextcommander
            Exec={Quote(program)} %F

            """.Replace("\r\n", "\n", StringComparison.Ordinal), executable: true);
        Write(NautilusScript, $"""
            #!/bin/sh
            # Open in NextCommander: the selected files and folders, else the folder shown
            if [ -n "$NAUTILUS_SCRIPT_SELECTED_FILE_PATHS" ]; then
              printf '%s' "$NAUTILUS_SCRIPT_SELECTED_FILE_PATHS" | tr '\n' '\0' | xargs -0 {Quote(program)}
            else
              exec {Quote(program)} "$(pwd)"
            fi

            """.Replace("\r\n", "\n", StringComparison.Ordinal), executable: true);
    }

    /// <summary>The local paths of the file:// URIs of a FileManager1 call (others left out).</summary>
    public static IReadOnlyList<string> PathsOf(IEnumerable<string> uris)
    {
        var result = new List<string>();
        foreach (var text in uris)
        {
            if (text.StartsWith('/'))
            {
                result.Add(text);
            }
            else if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                result.Add(Uri.UnescapeDataString(uri.AbsolutePath));
            }
        }
        return result;
    }

    private static string Quote(string program) => program.Contains(' ', StringComparison.Ordinal) ? $"\"{program}\"" : program;

    private static void Write(string path, string text, bool executable)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        if (executable && !OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }
    }

    private static void Delete(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static (int Exit, string Output) XdgMime(params string[] arguments)
    {
        if (XdgMimeOverride is { } fake)
        {
            return fake(arguments);
        }
        try
        {
            var info = new ProcessStartInfo("xdg-mime") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var argument in arguments)
            {
                info.ArgumentList.Add(argument);
            }
            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
            {
                process.Kill(entireProcessTree: true);
                return (1, "xdg-mime did not answer");
            }
            return (process.ExitCode, process.ExitCode == 0 ? output.Result : error.Result);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return (1, "xdg-mime is not there: " + ex.Message);
        }
    }
}
