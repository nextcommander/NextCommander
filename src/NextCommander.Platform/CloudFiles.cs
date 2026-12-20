using NextCommander.Platform.MacOS;
using NextCommander.Platform.Windows;

namespace NextCommander.Platform;

/// <summary>The files a cloud client keeps (macOS: iCloud Drive and the File Providers; Windows: the Cloud Files clients).</summary>
public static class CloudFiles
{
    public static bool Available => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    public static bool IsInCloud(string path) =>
        OperatingSystem.IsWindows() ? WindowsCloudFiles.IsInCloud(path) : MacCloudFiles.IsInCloud(path);

    /// <summary>The system is downloading the item now (macOS; false elsewhere).</summary>
    public static bool IsDownloading(string path) => OperatingSystem.IsMacOS() && MacCloudFiles.IsDownloading(path);

    /// <summary>Download now / Always keep on this device; the error, or null.</summary>
    public static string? Download(string path) =>
        OperatingSystem.IsWindows() ? WindowsCloudFiles.Download(path) : MacCloudFiles.Download(path);

    /// <summary>Remove download / Free up space; the error, or null.</summary>
    public static string? RemoveDownload(string path) =>
        OperatingSystem.IsWindows() ? WindowsCloudFiles.RemoveDownload(path) : MacCloudFiles.RemoveDownload(path);
}
