namespace NextCommander.App.Views.Tools;

/// <summary>
/// A tool shown in place of the other panel that Maximize moves to a page of its own with a tab (the picture tool,
/// the map of photos; user's requests, 6 December 2026). The main window hosts it (<c>MainWindow.PanelTool.cs</c>).
/// </summary>
public interface IPanelTool
{
    /// <summary>The name in its title line and on its page's tab.</summary>
    string ToolName { get; }

    /// <summary>The command that opens it: the icon of its page's tab.</summary>
    string ToolCommand { get; }

    /// <summary>The tip of its page's tab.</summary>
    string PageText { get; }

    /// <summary>What it was opened with (the view model's <c>PanelTool</c>).</summary>
    object Request { get; }

    /// <summary>Raised by its own Close / Esc: the main window takes it away and calls <see cref="Release"/>.</summary>
    event EventHandler? CloseRequested;

    /// <summary>Done with it: work in progress stops and what it holds is freed.</summary>
    void Release();
}
