using NextCommander.Platform.Linux;

namespace NextCommander.Platform;

/// <summary>A program NextCommander uses when it is installed, and its package of each package manager.</summary>
public sealed record ExternalTool(string Id, string Name, string Purpose, string[] Programs)
{
    /// <summary>Where Windows' installer puts it when it does not go onto the PATH (environment variables expanded).</summary>
    public string[] WindowsPaths { get; init; } = [];

    /// <summary>macOS: where its app or program is besides the PATH.</summary>
    public string[] MacPaths { get; init; } = [];

    public string? Winget { get; init; }

    public string[] Apt { get; init; } = [];

    public string[] Dnf { get; init; } = [];

    public string[] Zypper { get; init; } = [];

    public string[] Pacman { get; init; } = [];

    /// <summary>Homebrew's formula (or cask, with <see cref="BrewCask"/>).</summary>
    public string? Brew { get; init; }

    public bool BrewCask { get; init; }
}

/// <summary>
/// The programs some features need (user's request, 19 December 2026): 7-Zip, VLC, ffmpeg, Tesseract, Git, rclone, age, GnuPG, which
/// of them are there, and installing one through the system's package manager: winget on Windows, apt-get / dnf / zypper
/// / pacman behind pkexec on Linux, Homebrew on macOS. Not yet tried on a real Windows or Linux.
/// </summary>
public static class ExternalTools
{
    /// <summary>Test hook: the system ("windows", "linux", "macos"), else this one.</summary>
    public static string? SystemOverride { get; set; }

    /// <summary>The programs run (the Linux installer's, a fake one in tests).</summary>
    public static ILinuxPackageTools Runner { get; set; } = LinuxPackageInstaller.Tools;

    /// <summary>Test hook: whether a file is there (else the disk).</summary>
    public static Func<string, bool>? FileExistsOverride { get; set; }

    private static string System => SystemOverride ?? (OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux");

    public static IReadOnlyList<ExternalTool> All { get; } =
    [
        new("7zip", "7-Zip", "Writes 7z archives", ["7z", "7zz", "7za"])
        {
            WindowsPaths = [@"%ProgramFiles%\7-Zip\7z.exe"], Winget = "7zip.7zip",
            Apt = ["p7zip-full"], Dnf = ["p7zip", "p7zip-plugins"], Zypper = ["7zip"], Pacman = ["7zip"], Brew = "sevenzip",
        },
        new("vlc", "VLC", "Plays videos and music in the Lister", ["vlc"])
        {
            WindowsPaths = [@"%ProgramFiles%\VideoLAN\VLC\vlc.exe"], MacPaths = ["/Applications/VLC.app/Contents/MacOS/VLC"], Winget = "VideoLAN.VLC",
            Apt = ["vlc"], Dnf = ["vlc"], Zypper = ["vlc"], Pacman = ["vlc"], Brew = "vlc", BrewCask = true,
        },
        new("ffmpeg", "FFmpeg", "Records speech for the assistant", ["ffmpeg"])
        {
            Winget = "Gyan.FFmpeg", Apt = ["ffmpeg"], Dnf = ["ffmpeg"], Zypper = ["ffmpeg"], Pacman = ["ffmpeg"], Brew = "ffmpeg",
        },
        new("tesseract", "Tesseract", "Reads the text in pictures (OCR)", ["tesseract"])
        {
            WindowsPaths = [@"%ProgramFiles%\Tesseract-OCR\tesseract.exe"], Winget = "UB-Mannheim.TesseractOCR",
            Apt = ["tesseract-ocr"], Dnf = ["tesseract"], Zypper = ["tesseract-ocr"], Pacman = ["tesseract"], Brew = "tesseract",
        },
        new("git", "Git", "The Git plugin: history, columns, changes", ["git"])
        {
            WindowsPaths = [@"%ProgramFiles%\Git\cmd\git.exe"], Winget = "Git.Git",
            Apt = ["git"], Dnf = ["git"], Zypper = ["git"], Pacman = ["git"], Brew = "git",
        },
        new("rclone", "rclone", "The rclone plugin's remotes", ["rclone"])
        {
            Winget = "Rclone.Rclone", Apt = ["rclone"], Dnf = ["rclone"], Zypper = ["rclone"], Pacman = ["rclone"], Brew = "rclone",
        },
        new("age", "age", "Encrypts files for your key or other people's", ["age"])
        {
            Winget = "FiloSottile.age", Apt = ["age"], Dnf = ["age"], Zypper = ["age"], Pacman = ["age"], Brew = "age",
        },
        new("gnupg", "GnuPG", "Encrypts files with a password; opens .gpg files", ["gpg", "gpg2"])
        {
            WindowsPaths = [@"%ProgramFiles(x86)%\GnuPG\bin\gpg.exe", @"%ProgramFiles%\GnuPG\bin\gpg.exe"], MacPaths = ["/usr/local/MacGPG2/bin/gpg"],
            Winget = "GnuPG.GnuPG", Apt = ["gnupg"], Dnf = ["gnupg2"], Zypper = ["gpg2"], Pacman = ["gnupg"], Brew = "gnupg",
        },
        new("exiftool", "ExifTool", "Removes personal data from HEIC and RAW photos", ["exiftool"])
        {
            Winget = "OliverBetz.ExifTool", Apt = ["libimage-exiftool-perl"], Dnf = ["perl-Image-ExifTool"], Zypper = ["exiftool"],
            Pacman = ["perl-image-exiftool"], Brew = "exiftool",
        },
        new("qpdf", "qpdf", "Removes personal data from compressed PDFs", ["qpdf"])
        {
            Winget = "QPDF.QPDF", Apt = ["qpdf"], Dnf = ["qpdf"], Zypper = ["qpdf"], Pacman = ["qpdf"], Brew = "qpdf",
        },
        new("libreoffice", "LibreOffice", "Converts documents to PDF; previews old Office files", ["soffice", "libreoffice"])
        {
            WindowsPaths = [@"%ProgramFiles%\LibreOffice\program\soffice.exe", @"%ProgramFiles(x86)%\LibreOffice\program\soffice.exe"],
            MacPaths = ["/Applications/LibreOffice.app/Contents/MacOS/soffice"], Winget = "TheDocumentFoundation.LibreOffice",
            Apt = ["libreoffice"], Dnf = ["libreoffice"], Zypper = ["libreoffice"], Pacman = ["libreoffice-fresh"], Brew = "libreoffice", BrewCask = true,
        },
    ];

    /// <summary>Where the tool is, or null when it is not installed.</summary>
    public static string? Find(ExternalTool tool)
    {
        foreach (var program in tool.Programs)
        {
            if (Runner.Find(program) is { } found)
            {
                return found;
            }
        }
        var places = System switch
        {
            "windows" => tool.WindowsPaths.Select(Environment.ExpandEnvironmentVariables),
            "macos" => tool.MacPaths.Concat(tool.Programs.SelectMany(p => new[] { "/opt/homebrew/bin/" + p, "/usr/local/bin/" + p })),
            _ => [],
        };
        return places.FirstOrDefault(p => FileExistsOverride?.Invoke(p) ?? File.Exists(p));
    }

    /// <summary>The command installing the tool here, or null (no package manager for it; Linux: no pkexec).</summary>
    public static (string Program, IReadOnlyList<string> Arguments)? InstallCommand(ExternalTool tool)
    {
        switch (System)
        {
            case "windows":
                return tool.Winget is { } id && Runner.Find("winget") is { } winget
                    ? (winget, ["install", "--id", id, "--exact", "--silent", "--accept-package-agreements", "--accept-source-agreements"])
                    : null;
            case "macos":
                return tool.Brew is { } formula && (Runner.Find("brew") ?? Existing("/opt/homebrew/bin/brew", "/usr/local/bin/brew")) is { } brew
                    ? (brew, tool.BrewCask ? ["install", "--cask", formula] : ["install", formula])
                    : null;
        }
        List<string>? command = null;
        if (tool.Apt.Length > 0 && Runner.Find("apt-get") is { } apt)
        {
            command = [Runner.Find("env") ?? "/usr/bin/env", "DEBIAN_FRONTEND=noninteractive", apt, "install", "-y", .. tool.Apt];
        }
        else if (tool.Dnf.Length > 0 && Runner.Find("dnf") is { } dnf)
        {
            command = [dnf, "install", "-y", .. tool.Dnf];
        }
        else if (tool.Zypper.Length > 0 && Runner.Find("zypper") is { } zypper)
        {
            command = [zypper, "--non-interactive", "install", .. tool.Zypper];
        }
        else if (tool.Pacman.Length > 0 && Runner.Find("pacman") is { } pacman)
        {
            command = [pacman, "-S", "--noconfirm", "--needed", .. tool.Pacman];
        }
        if (command is null)
        {
            return null;
        }
        if (Runner.IsRoot)
        {
            return (command[0], command[1..]);
        }
        return Runner.Find("pkexec") is { } pkexec ? (pkexec, command) : null;
    }

    private static string? Existing(params string[] paths) => paths.FirstOrDefault(p => FileExistsOverride?.Invoke(p) ?? File.Exists(p));

    /// <summary>
    /// Installs the tool (the output's lines to <paramref name="line"/>). Throws <see cref="OperationCanceledException"/>
    /// when Linux' password dialog was dismissed, an <see cref="IOException"/> with the last lines when it failed.
    /// </summary>
    public static async Task InstallAsync(ExternalTool tool, Action<string>? line, CancellationToken cancellationToken)
    {
        if (InstallCommand(tool) is not { } command)
        {
            throw new IOException(System switch
            {
                "windows" => "winget is not there: install the App Installer from the Microsoft Store.",
                "macos" => "Homebrew is not there: see https://brew.sh.",
                _ => "No apt-get, dnf, zypper or pacman here (and pkexec is needed to ask for the password).",
            });
        }
        var tail = new Queue<string>();
        var exit = await Runner.RunAsync(command.Program, command.Arguments, l =>
        {
            line?.Invoke(l);
            lock (tail)
            {
                tail.Enqueue(l);
                if (tail.Count > 6)
                {
                    tail.Dequeue();
                }
            }
        }, cancellationToken).ConfigureAwait(false);
        if (exit == 0)
        {
            return;
        }
        if (Path.GetFileName(command.Program) == "pkexec" && exit is 126 or 127)
        {
            throw new OperationCanceledException("The password was not given.");
        }
        string reason;
        lock (tail)
        {
            reason = string.Join('\n', tail).Trim();
        }
        throw new IOException(reason.Length > 0 ? reason : "Exit code " + exit + ".");
    }
}
