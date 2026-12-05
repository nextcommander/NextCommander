using System.Diagnostics;

namespace NextCommander.Platform;

/// <summary>
/// macOS: installing what a mounted .dmg holds (user's request, 5 December 2026): an app bundle is copied into
/// Applications with ditto (links, extended attributes and signatures kept; the quarantine mark too, so Gatekeeper checks
/// the app at its first start as after a copy in Finder); an installer package (.pkg) opens in Apple's Installer.
/// </summary>
public static class MacAppInstaller
{
    /// <summary>An installer package Apple's Installer opens.</summary>
    public static bool IsPackage(string path) =>
        path.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mpkg", StringComparison.OrdinalIgnoreCase);

    /// <summary>The apps (not links to them) and installer packages at the top of a folder, by name.</summary>
    public static IReadOnlyList<string> FindInstallables(string folder)
    {
        var found = new List<string>();
        try
        {
            foreach (var info in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (info.LinkTarget is not null)
                {
                    continue;
                }
                if ((info is DirectoryInfo && MacApplications.IsBundle(info.FullName)) || IsPackage(info.Name))
                {
                    found.Add(info.FullName);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // an unreadable folder holds nothing to install
        }
        return [.. found.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Where apps go: <paramref name="applications"/> (/Applications) when this user may write there, else the user's
    /// own Applications folder in <paramref name="home"/> (created).
    /// </summary>
    public static string TargetFolder(string applications = "/Applications", string? home = null)
    {
        if (IsWritable(applications))
        {
            return applications;
        }
        var own = Path.Combine(home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications");
        Directory.CreateDirectory(own);
        return own;
    }

    private static bool IsWritable(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }
        var probe = Path.Combine(folder, ".nc-write-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The bytes of the files in a folder (links not followed): how much an install copies.</summary>
    public static long SizeOf(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }
        long total = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
        {
            total += file.Length;
        }
        return total;
    }

    /// <summary>Copies the app into the folder and gives its new path; an app of the same name there is an error.</summary>
    public static async Task<string> InstallAppAsync(string app, string targetFolder, CancellationToken cancellationToken)
    {
        var target = Path.Combine(targetFolder, Path.GetFileName(app.TrimEnd('/')));
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new IOException($"{Path.GetFileName(target)} is already in {targetFolder}.");
        }
        var info = new ProcessStartInfo("ditto") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(app);
        info.ArgumentList.Add(target);
        using var process = Process.Start(info) ?? throw new IOException("ditto did not start.");
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        _ = process.StandardOutput.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        if (process.ExitCode != 0)
        {
            var reason = (await error.ConfigureAwait(false)).Trim();
            throw new IOException($"{Path.GetFileName(target)} could not be installed: {(reason.Length > 0 ? reason : "exit code " + process.ExitCode)}");
        }
        return target;
    }
}
