using NextCommander.App.Services;
using NextCommander.Platform.Linux;
using Serilog;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Linux: NextCommander as the desktop's file manager and "Open in NextCommander" in Dolphin / GNOME Files (user's
/// request, 19 December 2026). Applied at start and after the Configuration window: the switches are compared with what
/// is in place (<see cref="DefaultFileManager"/>), and while NextCommander is the file manager it answers
/// org.freedesktop.FileManager1 (<see cref="FileManagerBus"/>).
/// </summary>
public partial class MainWindowViewModel
{
    private FileManagerBus? _fileManagerBus;

    /// <summary>Test hook: the program written into the menus and the activation file (else this program).</summary>
    internal static string? FileManagerProgramOverride { get; set; }

    /// <summary>Test hook: applies the switches on any system (the bus is not taken then).</summary>
    internal static bool FileManagerOnAnySystem { get; set; }

    /// <summary>Brings the main window forward (set by the window).</summary>
    public Action? BringToFront { get; set; }

    private static string FileManagerProgram => FileManagerProgramOverride ?? Environment.ProcessPath ?? "NextCommander";

    public void ApplyFileManagerSettings()
    {
        if (!OperatingSystem.IsLinux() && !FileManagerOnAnySystem)
        {
            return;
        }
        try
        {
            if (_settings.LinuxDefaultFileManager)
            {
                if (!DefaultFileManager.IsDefault() || !File.Exists(DefaultFileManager.ServiceFile))
                {
                    var previous = DefaultFileManager.MakeDefault(FileManagerProgram);
                    if (previous is not null)
                    {
                        _settings.LinuxPreviousFileManager = previous;
                    }
                }
            }
            else if (File.Exists(DefaultFileManager.ServiceFile))
            {
                DefaultFileManager.Restore(_settings.LinuxPreviousFileManager); // only what this program put in place
                _settings.LinuxPreviousFileManager = null;
            }
            if (_settings.LinuxOpenInMenus != DefaultFileManager.HasOpenInMenus())
            {
                DefaultFileManager.SetOpenInMenus(_settings.LinuxOpenInMenus, FileManagerProgram);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "The file manager settings could not be applied");
            _ = _dialogs.ShowMessageAsync("NextCommander", ex.Message);
        }
        if (!OperatingSystem.IsLinux())
        {
            return;
        }
        if (_settings.LinuxDefaultFileManager && _fileManagerBus is null)
        {
            var bus = new FileManagerBus { Show = ShowFromOtherProgramAsync };
            _fileManagerBus = bus;
            _ = bus.StartAsync();
        }
        else if (!_settings.LinuxDefaultFileManager && _fileManagerBus is { } running)
        {
            running.Dispose();
            _fileManagerBus = null;
        }
    }

    /// <summary>ShowFolders / ShowItems / ShowItemProperties of another program: as a second start would open them.</summary>
    internal async Task ShowFromOtherProgramAsync(IReadOnlyList<string> paths, bool properties)
    {
        BringToFront?.Invoke();
        await HandleArgumentsAsync(paths);
        if (properties)
        {
            await ExecuteAsync("nc_Properties");
        }
    }
}
