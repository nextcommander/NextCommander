using Avalonia.Controls;
using NextCommander.App.Services;

namespace NextCommander.App.Views;

/// <summary>
/// One tab of the internal terminal: a shell either on a pseudo terminal with a real terminal screen
/// (<see cref="EmulatedTerminal"/>) or with redirected input and output in a text area (<see cref="TerminalConsole"/>).
/// </summary>
public abstract class TerminalTab : Border
{
    protected TerminalTab(TerminalSession.ShellInfo shell, Func<string?> currentFolder)
    {
        Shell = shell;
        CurrentFolder = currentFolder;
    }

    /// <summary>The shell ended by itself (exit); the tab can be closed.</summary>
    public event EventHandler? ShellExited;

    public TerminalSession.ShellInfo Shell { get; }

    /// <summary>The local folder of the active panel (for a new shell and "Panel folder").</summary>
    public Func<string?> CurrentFolder { get; }

    /// <summary>Tab title: the shell's shown name.</summary>
    public virtual string Title => Shell.DisplayName;

    /// <summary>A session on another computer (Telnet): no local folder, not kept with the shells between starts.</summary>
    public virtual bool IsRemote => false;

    /// <summary>The connection of a remote session (SSH, Telnet ...); null for a local shell.</summary>
    public Core.Config.RemoteConnection? Connection { get; init; }

    /// <summary>The connection's own font (family and size; null parts: the terminal's).</summary>
    public (string? Family, double? Size) OwnFont { get; set; }

    /// <summary>The color of the tab (#RRGGBB; null: none).</summary>
    public string? TabColor { get; set; }

    /// <summary>The folder the shell reported last (OSC 7), null when it reports none.</summary>
    public virtual string? WorkingDirectory => null;

    /// <summary>What the terminal shows as text (output and, for the line console, the command being typed).</summary>
    public abstract string OutputText { get; }

    /// <summary>The folder the shell started in (the panel's folder, else the user's home).</summary>
    public string? StartFolder { get; protected set; }

    /// <summary>Starts the shell if none runs and takes the keyboard focus.</summary>
    public abstract void Activate();

    /// <summary>Stops the running program: the shell is ended and started again (in the folder of the active panel).</summary>
    public abstract void Restart();

    /// <summary>Removes the output.</summary>
    public abstract void Clear();

    /// <summary>Runs a command line in the shell, as if typed and Enter pressed.</summary>
    public abstract void Run(string line);

    /// <summary>Ends the shell (the tab was closed or the window closes).</summary>
    public abstract void Stop();

    /// <summary>The font of the terminal text (a fixed-width font; a list falls back in order).</summary>
    public abstract void SetFont(string family, double size);

    /// <summary>
    /// The font family of a font setting, with the default fixed-width fonts after it: a font that is not installed (settings
    /// of another computer) otherwise became the system's proportional one, and the cursor stood away from the text.
    /// </summary>
    protected internal static Avalonia.Media.FontFamily FontOf(string? family) => new(
        string.IsNullOrWhiteSpace(family) || family == Core.Config.AppSettings.DefaultTerminalFont
            ? Core.Config.AppSettings.DefaultTerminalFont
            : $"{family.Trim().TrimEnd(',')}, {Core.Config.AppSettings.DefaultTerminalFont}");

    /// <summary>Changes the shell's folder to the folder of the active panel.</summary>
    public void GoToPanelFolder()
    {
        if (!IsRemote && CurrentFolder() is { } folder)
        {
            Run(TerminalSession.ChangeDirectoryCommand(Shell, folder));
        }
    }

    protected void RaiseShellExited() => ShellExited?.Invoke(this, EventArgs.Empty);

    private volatile Core.Text.TerminalLog? _log;

    /// <summary>The log file the output goes to (null: not logged).</summary>
    public Core.Text.TerminalLog? Log => _log;

    /// <summary>Logging started or stopped.</summary>
    public event EventHandler? LogChanged;

    /// <summary>
    /// Writes the output from now on to a new file in <paramref name="folder"/> (empty: logs/terminal in the settings
    /// folder); false when the file cannot be made (the reason in <paramref name="error"/>).
    /// </summary>
    public bool StartLog(string? folder, out string? error)
    {
        error = null;
        if (_log is not null)
        {
            return true;
        }
        try
        {
            _log = Core.Text.TerminalLog.Start(folder, Connection is { } c ? Core.Net.ConnectionLog.NameOf(c) : Title);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
        LogChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Ends the log file (the tab goes on).</summary>
    public void StopLog()
    {
        if (_log is not { } log)
        {
            return;
        }
        _log = null;
        log.Dispose();
        LogChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Finds <paramref name="text"/> in the output and scrollback and shows the match: <paramref name="direction"/> 0 the
    /// newest one (the text changed), -1 the one before the current (older), +1 the one after it; it goes round at the
    /// ends. Returns the match shown (1 based, 0: none) and how many there are.
    /// </summary>
    public abstract (int Current, int Count) Find(string text, bool matchCase, int direction);

    /// <summary>Ends a search: the matches are no longer marked.</summary>
    public abstract void ClearFind();

    /// <summary>"Type in all": what is typed in another tab is typed here too (while it is on).</summary>
    public bool TypeInAllIncluded { get; set; } = true;

    /// <summary>The user typed into this tab (keys, a pasted text, a command line): "Type in all" passes it on.</summary>
    internal event Action<TerminalTab, string>? Typed;

    protected void RaiseTyped(string text) => Typed?.Invoke(this, text);

    /// <summary>Text typed as by the user (a saved command): goes on to the other tabs with "Type in all"; "\r" is Enter.</summary>
    public abstract void TypeText(string text);

    /// <summary>Text typed in another tab ("Type in all"): keys and pasted text, "\r" ends a line.</summary>
    public abstract void Receive(string text);

    /// <summary>Ctrl+Shift+F in the terminal: the find bar.</summary>
    public event EventHandler? FindRequested;

    internal void RequestFind() => FindRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Output of the session for the log (any thread).</summary>
    protected void LogOutput(string text) => _log?.Write(text);
}
