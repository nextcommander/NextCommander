using System.Globalization;
using NextCommander.App.Services;
using NextCommander.Core.Documents;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Remove personal data (user's request, 20 December 2026; nc_RemovePersonalData, Files menu and the file list's menu):
/// the selected local files, and the files inside selected folders, cleaned in place by a <see cref="PersonalDataJob"/>:
/// only the place of photos, or everything that tells who made a file (photos, Office and OpenDocument files, PDFs).
/// The originals go to the Recycle Bin, so Ctrl+Z brings them back.
/// </summary>
#pragma warning disable CA1863 // the patterns are translations of the running language
public partial class MainWindowViewModel
{
    /// <summary>Tests: exiftool's and qpdf's paths and the runner, instead of the installed ones.</summary>
    public string? PersonalDataExifTool { get; set; }

    public string? PersonalDataQpdf { get; set; }

    public NextCommander.Core.Ai.ProgramRunner? PersonalDataRunner { get; set; }

    /// <summary>An installed program of Extra programs by its id, else null.</summary>
    private static string? FindTool(string id) =>
        NextCommander.Platform.ExternalTools.All.FirstOrDefault(t => t.Id == id) is { } tool ? NextCommander.Platform.ExternalTools.Find(tool) : null;

    /// <summary>The most files one cleaning takes (selected folders are searched).</summary>
    public const int MaxPersonalDataFiles = 20_000;

    /// <summary>Whether the selection holds a local file the cleaning knows, or a local folder.</summary>
    public static bool PersonalDataAvailable(PanelViewModel panel) =>
        panel.GetSelectedEntries().Any(e => e.Path.IsLocal && (e.IsDirectory || PersonalData.KindOf(e.Extension) != PersonalDataKind.None));

    private async Task RemovePersonalDataAsync()
    {
        var panel = ActivePanel;
        var files = await Task.Run(() => PersonalDataFiles(panel.GetSelectedEntries().Where(e => e.Path.IsLocal).Select(e => (e.Path.Path, e.IsDirectory))));
        const string title = "Remove personal data";
        if (files.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "There are no photos, Office documents, OpenDocument files or PDFs of this computer among the selected items.");
            return;
        }
        var photos = files.Count(f => PersonalData.KindOf(Extension(f)) == PersonalDataKind.Photo);
        var pdfs = files.Count(f => PersonalData.KindOf(Extension(f)) == PersonalDataKind.Pdf);
        var documents = files.Count - photos - pdfs;
        // lines put together: each translated on its own
        var message = string.Join("\n",
            string.Format(CultureInfo.CurrentCulture, T("{0} photos, {1} documents, {2} PDF files."), photos, documents, pdfs),
            T("Only the location: the place photos were taken at."),
            T("All personal data: the photos' data (camera, dates, author, place; their orientation stays), the authors, editors and company of documents, the author, creator and keywords of PDF files."),
            T("The files are changed in place; the originals go to the Recycle Bin, so Ctrl+Z brings them back."));
        var choice = await _dialogs.ChooseAsync(title, message, ["Only the location", "All personal data", "Cancel"]);
        if (choice is not (0 or 1))
        {
            return;
        }
        var scope = choice == 0 ? PersonalDataScope.Location : PersonalDataScope.Everything;
        var sources = files.Where(f => PersonalData.Handles(PersonalData.KindOf(Extension(f)), scope)).ToList();
        if (sources.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "None of these files is a photo: only photos have a location.");
            return;
        }
        var job = new PersonalDataJob(sources, scope, TrashService)
        {
            CleanPhoto = Services.Pictures.PhotoCleaner.Clean,
            ExifTool = PersonalDataExifTool ?? FindTool("exiftool"),
            Qpdf = PersonalDataQpdf ?? FindTool("qpdf"),
            Run = PersonalDataRunner ?? NextCommander.Core.Cleanup.CleanupPrograms.RunAsync,
            Interaction = new UiJobInteraction(_dialogs),
        };
        panel.MarkWorkedHere();
        var entries = panel.GetSelectedEntries();
        await RunJobAsync(job, queue: false, panel, entries);
        if (job.NotCleaned.Count > 0 || job.Cleaned.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, PersonalDataSummary(job));
        }
    }

    private static string Extension(string path) => Path.GetExtension(path).TrimStart('.');

    /// <summary>The files to look at: the selected files the cleaning knows, and those inside selected folders.</summary>
    internal static List<string> PersonalDataFiles(IEnumerable<(string Path, bool IsDirectory)> selected)
    {
        var files = new List<string>();
        foreach (var (path, isDirectory) in selected)
        {
            if (!isDirectory)
            {
                if (PersonalData.KindOf(Extension(path)) != PersonalDataKind.None)
                {
                    files.Add(path);
                }
                continue;
            }
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                files.AddRange(Directory.EnumerateFiles(path, "*", options).Where(f => PersonalData.KindOf(Extension(f)) != PersonalDataKind.None)
                    .Take(MaxPersonalDataFiles - files.Count));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a folder that cannot be read: its files are left out
            }
            if (files.Count >= MaxPersonalDataFiles)
            {
                break;
            }
        }
        return [.. files.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>What the cleaning did, with the files it left as they were.</summary>
    internal static string PersonalDataSummary(PersonalDataJob job)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.CurrentCulture, T("Cleaned: {0} files. Nothing to remove: {1} files."), job.Cleaned.Count, job.Unchanged.Count),
        };
        if (job.NotCleaned.Count > 0)
        {
            lines.Add(string.Format(CultureInfo.CurrentCulture, T("Left as they were: {0} files."), job.NotCleaned.Count));
            lines.AddRange(job.NotCleaned.Take(10).Select(n => $"{Path.GetFileName(n.Path)}: {T(n.Reason)}"));
        }
        return string.Join("\n", lines);
    }
}
