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

    /// <summary>
    /// Whether the selection holds a file the cleaning knows (here or in another place), or a local folder. Folders of
    /// other places are not searched.
    /// </summary>
    public static bool PersonalDataAvailable(PanelViewModel panel) =>
        panel.GetSelectedEntries().Any(e => (e.IsDirectory ? e.Path.IsLocal : PersonalData.KindOf(e.Extension) != PersonalDataKind.None));

    private async Task RemovePersonalDataAsync()
    {
        var panel = ActivePanel;
        var selected = panel.GetSelectedEntries();
        var files = await Task.Run(() => PersonalDataFiles(selected.Where(e => e.Path.IsLocal).Select(e => (e.Path.Path, e.IsDirectory))));
        var remote = selected.Where(e => !e.Path.IsLocal && !e.IsDirectory && PersonalData.KindOf(e.Extension) != PersonalDataKind.None)
            .Select(e => e.Path).ToList();
        const string title = "Remove personal data";
        if (files.Count + remote.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "There are no photos, Office documents, OpenDocument files or PDFs among the selected items.");
            return;
        }
        var names = files.Concat(remote.Select(r => r.Name)).ToList();
        var photos = names.Count(f => PersonalData.KindOf(Extension(f)) == PersonalDataKind.Photo);
        var pdfs = names.Count(f => PersonalData.KindOf(Extension(f)) == PersonalDataKind.Pdf);
        var documents = names.Count - photos - pdfs;
        // lines put together: each translated on its own
        var lines = new List<string>
        {
            string.Format(CultureInfo.CurrentCulture, T("{0} photos, {1} documents, {2} PDF files."), photos, documents, pdfs),
            T("Only the location: the place photos were taken at."),
            T("All personal data: the photos' data (camera, dates, author, place; their orientation stays), the authors, editors and company of documents, the author, creator and keywords of PDF files."),
            T("The files are changed in place; the originals go to the Recycle Bin, so Ctrl+Z brings them back."),
        };
        if (remote.Count > 0)
        {
            lines.Add(T("Files of other places are copied here, cleaned and written back; Ctrl+Z writes the originals back."));
        }
        var choice = await _dialogs.ChooseAsync(title, string.Join("\n", lines), ["Only the location", "All personal data", "Cancel"]);
        if (choice is not (0 or 1))
        {
            return;
        }
        var scope = choice == 0 ? PersonalDataScope.Location : PersonalDataScope.Everything;
        var sources = files.Where(f => PersonalData.Handles(PersonalData.KindOf(Extension(f)), scope)).ToList();
        var remoteSources = remote.Where(r => PersonalData.Handles(PersonalData.KindOf(Extension(r.Name)), scope)).ToList();
        if (sources.Count + remoteSources.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "None of these files is a photo: only photos have a location.");
            return;
        }
        panel.MarkWorkedHere();
        var summary = new List<string>();
        var cleaned = 0;
        var unchanged = 0;
        var notCleaned = new List<(string Name, string Reason)>();
        if (sources.Count > 0)
        {
            var job = NewPersonalDataJob(sources, scope);
            job.Interaction = new UiJobInteraction(_dialogs);
            await RunJobAsync(job, queue: false, panel, selected);
            cleaned += job.Cleaned.Count;
            unchanged += job.Unchanged.Count;
            notCleaned.AddRange(job.NotCleaned.Select(n => (Path.GetFileName(n.Path), n.Reason)));
        }
        if (remoteSources.Count > 0)
        {
            var job = new RemotePersonalDataJob(_registry, remoteSources, scope)
            {
                CleanPhoto = Services.Pictures.PhotoCleaner.Clean,
                ExifTool = PersonalDataExifTool ?? FindTool("exiftool"),
                Qpdf = PersonalDataQpdf ?? FindTool("qpdf"),
                Run = PersonalDataRunner ?? NextCommander.Core.Cleanup.CleanupPrograms.RunAsync,
                Interaction = new UiJobInteraction(_dialogs),
            };
            await RunJobAsync(job, queue: false, panel, selected);
            cleaned += job.Cleaned.Count;
            unchanged += job.Unchanged.Count;
            notCleaned.AddRange(job.NotCleaned.Select(n => (n.Path.Name, n.Reason)));
        }
        if (notCleaned.Count > 0 || cleaned == 0)
        {
            await _dialogs.ShowMessageAsync(title, PersonalDataSummary(cleaned, unchanged, notCleaned));
        }
    }

    /// <summary>Ctrl+Z of a cleaning in other places: the originals written back.</summary>
    private UndoStep? RemotePersonalDataUndo(RemotePersonalDataJob job)
    {
        if (job.Cleaned.Count == 0)
        {
            return null;
        }
        var title = job.Cleaned.Count == 1 ? $"{job.Title}: “{job.Cleaned[0].Path.Name}”" : $"{job.Title}: {job.Cleaned.Count} items";
        return new UndoStep(title, async ct =>
        {
            var back = job.UndoEdits();
            await _jobs.RunAsync(back);
            ct.ThrowIfCancellationRequested();
            return new UndoResult(job.Cleaned.Count - back.Errors.Count, [.. back.Errors.Select(e => $"{e.Item}: {e.Message}")]);
        })
        {
            Files = [.. job.Cleaned.Select(c => c.Path.ToDisplayString())],
        };
    }

    /// <summary>The cleaning job with this computer's programs (also made again by the session restore).</summary>
    private PersonalDataJob NewPersonalDataJob(IReadOnlyList<string> files, PersonalDataScope scope) => new(files, scope, TrashService)
    {
        CleanPhoto = Services.Pictures.PhotoCleaner.Clean,
        ExifTool = PersonalDataExifTool ?? FindTool("exiftool"),
        Qpdf = PersonalDataQpdf ?? FindTool("qpdf"),
        Run = PersonalDataRunner ?? NextCommander.Core.Cleanup.CleanupPrograms.RunAsync,
    };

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
    internal static string PersonalDataSummary(PersonalDataJob job) =>
        PersonalDataSummary(job.Cleaned.Count, job.Unchanged.Count, [.. job.NotCleaned.Select(n => (Path.GetFileName(n.Path), n.Reason))]);

    internal static string PersonalDataSummary(int cleaned, int unchanged, IReadOnlyList<(string Name, string Reason)> notCleaned)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.CurrentCulture, T("Cleaned: {0} files. Nothing to remove: {1} files."), cleaned, unchanged),
        };
        if (notCleaned.Count > 0)
        {
            lines.Add(string.Format(CultureInfo.CurrentCulture, T("Left as they were: {0} files."), notCleaned.Count));
            lines.AddRange(notCleaned.Take(10).Select(n => $"{n.Name}: {T(n.Reason)}"));
        }
        return string.Join("\n", lines);
    }
}
