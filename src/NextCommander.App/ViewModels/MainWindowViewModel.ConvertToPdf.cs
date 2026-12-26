using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Commands;
using NextCommander.Core.Documents;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Convert to PDF... (user's request, 20 December 2026): the selected documents turned into PDFs by LibreOffice, in Tools
/// > PDF tools and the file list menu while the selection holds documents it converts. Asks where the PDFs go and what
/// to do with taken names (<see cref="ConvertToPdfDialog"/>), then runs a <see cref="ConvertToPdfJob"/>; Ctrl+Z
/// removes the PDFs made. Without LibreOffice it offers Tools > Extra programs.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Tests: the soffice program (else the installed one; empty: none) and the runner of the job.</summary>
    internal string? ConvertToPdfProgramOverride { get; set; }

    internal IOfficeRunner? ConvertToPdfRunnerOverride { get; set; }

    private void RegisterConvertToPdfCommands(CommandRegistry c) =>
        c.Register("nc_ConvertToPdf", "Convert the selected documents to PDF with LibreOffice", _ => ConvertToPdfAsync());

    /// <summary>The selection holds documents LibreOffice converts (the file list menu shows Convert to PDF... then).</summary>
    public static bool ConvertToPdfAvailable(PanelViewModel panel) => panel.GetSelectedEntries().Any(IsConvertible);

    private static bool IsConvertible(VfsEntry entry) => !entry.IsDirectory && PdfConversion.CanConvert(entry.Name);

    /// <summary>soffice, from the program's own search or the Extra programs' table; null when LibreOffice is not installed.</summary>
    private string? SofficeProgram()
    {
        if (ConvertToPdfProgramOverride is { } program)
        {
            return program.Length > 0 ? program : null;
        }
        LibreOffice.SearchAgain();
        if (LibreOffice.Program is { } found)
        {
            return found;
        }
        return NextCommander.Platform.ExternalTools.All.FirstOrDefault(t => t.Id == "libreoffice") is { } tool ? NextCommander.Platform.ExternalTools.Find(tool) : null;
    }

    public async Task ConvertToPdfAsync()
    {
        const string title = "Convert to PDF";
        var panel = ActivePanel;
        var documents = panel.GetSelectedEntries().Where(IsConvertible).ToList();
        if (documents.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "Select documents LibreOffice can convert (Word, Excel, PowerPoint, OpenDocument, RTF, text, HTML ...).");
            return;
        }
        if (SofficeProgram() is not { } soffice)
        {
            if (await _dialogs.ConfirmAsync(title, "Converting documents to PDF needs LibreOffice. Install it under Tools > Extra programs?", "Extra programs..."))
            {
                await ExecuteAsync("nc_ExternalTools");
            }
            return;
        }
        var other = OtherPanel is { IsVirtual: false, CurrentPath: { } otherPath } && !ReferenceEquals(OtherPanel, panel) ? otherPath : null;
        var choice = await _dialogs.AskConvertToPdfAsync(new ConvertToPdfRequest(
            [.. documents.Select(d => d.Name)], other?.ToDisplayString(), Settings.ConvertToPdfTarget, Settings.ConvertToPdfExisting));
        if (choice is null)
        {
            return;
        }
        if (choice.Target != Settings.ConvertToPdfTarget || choice.Existing != Settings.ConvertToPdfExisting)
        {
            Settings.ConvertToPdfTarget = choice.Target;
            Settings.ConvertToPdfExisting = choice.Existing;
            SaveSettings();
        }
        var folder = choice.Target == PdfTarget.Folder ? other : null;
        var job = new ConvertToPdfJob(documents, folder, choice.Existing, _registry.Resolve, soffice, TrashService)
        {
            Runner = ConvertToPdfRunnerOverride ?? PdfConversion.ProcessRunner,
            Interaction = new UiJobInteraction(_dialogs),
        };
        await RunJobAsync(job, queue: false, source: panel, documents);
        if (job.Skipped.Count > 0 && job.MadePaths.Count == 0 && job.Errors.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "Every PDF was there already: nothing was converted.");
        }
    }
}
