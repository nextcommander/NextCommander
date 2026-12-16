using System.Runtime.InteropServices;

namespace NextCommander.App.Services;

/// <summary>
/// The macOS account: its full name ("Muhammed Şahin", the name the login window shows) and its own home folder, both
/// from Foundation, read once. The home folder comes from the directory service, not from $HOME, so a home set by the
/// documentation screenshots is told apart from the account's.
/// </summary>
public static partial class MacUser
{
    private static bool s_read;
    private static string? s_fullName;
    private static string? s_home;

    /// <summary>Tests and the screenshots: the full name to use (null: none, the folder's name is shown).</summary>
    public static Func<string?>? FullNameOverride { get; set; }

    /// <summary>The account's full name, or null (not macOS, none set).</summary>
    public static string? FullName => FullNameOverride is { } fake ? fake() : Read().FullName;

    /// <summary>The account's own home folder (not $HOME), or null.</summary>
    public static string? Home => Read().Home;

    /// <summary>
    /// The name of a home folder as the sidebar shows it: the account's full name when it is the account's own home
    /// (user's request, 16 December 2026), else the folder's name.
    /// </summary>
    public static string NameOf(string home)
    {
        var trimmed = home.Length > 1 ? home.TrimEnd('/') : home;
        var folder = Path.GetFileName(trimmed);
        if (FullName?.Trim() is not { Length: > 0 } full)
        {
            return folder;
        }
        var own = FullNameOverride is null ? Home?.TrimEnd('/') : trimmed; // a test's name stands for any home
        return string.Equals(own, trimmed, StringComparison.Ordinal) ? full : folder;
    }

    private static (string? FullName, string? Home) Read()
    {
        if (!s_read)
        {
            s_read = true;
            if (OperatingSystem.IsMacOS())
            {
                try
                {
                    s_fullName = Text(NSFullUserName())?.Trim();
                    s_home = Text(NSHomeDirectoryForUser(NSUserName()));
                }
                catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
                {
                    s_fullName = s_home = null;
                }
            }
        }
        return (s_fullName, s_home);
    }

    private static string? Text(IntPtr nsString) =>
        nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(nsString, sel_registerName("UTF8String")));

    private const string Foundation = "/System/Library/Frameworks/Foundation.framework/Foundation";

    [LibraryImport(Foundation)]
    private static partial IntPtr NSFullUserName();

    [LibraryImport(Foundation)]
    private static partial IntPtr NSUserName();

    [LibraryImport(Foundation)]
    private static partial IntPtr NSHomeDirectoryForUser(IntPtr userName);

    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);
}
