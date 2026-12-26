using System.Globalization;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Commands;
using NextCommander.Core.Documents;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;

using Nc = NextCommander.App.Services.Design.Nc;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The PDF tools (user's request, 19 December 2026), in Files > PDF tools and the file list menu's PDF tools while the
/// selection holds local PDFs: merge the selected PDFs into one, split each into parts, rotate or delete pages in place
/// (the original to the Recycle Bin, Ctrl+Z brings it back). PDFium does the work (<see cref="PdfJob"/>).
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterPdfCommands(CommandRegistry c)
    {
        c.Register("nc_PdfMerge", "Merge the selected PDF files into one", _ => PdfMergeAsync());
        c.Register("nc_PdfSplit", "Split the selected PDF files into parts (by page ranges, or one file a page)", _ => PdfSplitAsync());
        c.Register("nc_PdfRotate", "Rotate pages of the selected PDF files", _ => PdfRotateAsync());
        c.Register("nc_PdfDeletePages", "Delete pages of the selected PDF files", _ => PdfDeletePagesAsync());
    }

    /// <summary>The selection holds local PDF files (the menus show the PDF tools then).</summary>
    public static bool PdfToolsAvailable(PanelViewModel panel) =>
        panel.GetSelectedEntries().Any(IsLocalPdf) && PdfDocument.IsAvailable;

    private static bool IsLocalPdf(VfsEntry entry) =>
        !entry.IsDirectory && entry.Path.IsLocal && entry.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    /// <summary>The selected local PDFs in the panel's order; a message and nothing when there are none.</summary>
    private async Task<IReadOnlyList<VfsEntry>?> SelectedPdfsAsync(string title, int atLeast = 1)
    {
        if (!PdfDocument.IsAvailable)
        {
            await _dialogs.ShowMessageAsync(title, "PDF files cannot be changed: the PDFium library is missing.");
            return null;
        }
        var pdfs = ActivePanel.GetSelectedEntries().Where(IsLocalPdf).ToList();
        if (pdfs.Count < atLeast)
        {
            await _dialogs.ShowMessageAsync(title, atLeast == 1 ? "Select PDF files of this computer." : "Select at least two PDF files of this computer.");
            return null;
        }
        return pdfs;
    }

    public async Task PdfMergeAsync()
    {
        if (await SelectedPdfsAsync("Merge PDF files", atLeast: 2) is not { } selected || ActivePanel.CurrentPath is not { IsLocal: true } folder
            || await UnlockPdfsAsync("Merge PDF files", selected) is not { } unlocked || unlocked.Pdfs.Count < 2)
        {
            return;
        }
        var pdfs = unlocked.Pdfs;
        var suggested = Path.GetFileNameWithoutExtension(pdfs[0].Name) + " (merged).pdf";
        var message = unlocked.Passwords.Count > 0
            ? $"{pdfs.Count} files, in the panel's order, into (the merged file has no password):"
            : $"{pdfs.Count} files, in the panel's order, into:";
        var name = await _dialogs.PromptAsync("Merge PDF files", message, suggested, selectBaseName: true,
            new PromptOptions(Icon: Nc.Icons.File, ConfirmText: "Merge", Validate: NameProblem));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        name = name.Trim();
        if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            name += ".pdf";
        }
        var output = PdfJob.FreeName(Path.Combine(folder.Path, name));
        await RunPdfJobAsync(new PdfJob(PdfOperation.Merge, [.. pdfs.Select(p => p.Path.Path)], TrashService) { Output = output, Passwords = unlocked.Passwords },
            pdfs, Path.GetFileName(output));
    }

    public Task PdfSplitAsync() => PdfPagesJobAsync(PdfPagesMode.Split, "Split PDF files", PdfOperation.Split);

    public Task PdfRotateAsync() => PdfPagesJobAsync(PdfPagesMode.Rotate, "Rotate PDF pages", PdfOperation.Rotate);

    public Task PdfDeletePagesAsync() => PdfPagesJobAsync(PdfPagesMode.Delete, "Delete PDF pages", PdfOperation.DeletePages);

    /// <summary>
    /// Split / rotate / delete pages: the protected files unlocked, the pages chosen in the page picker (user's request,
    /// 20 December 2026: thumbnails instead of typing "1-3, 7"), then the job.
    /// </summary>
    private async Task PdfPagesJobAsync(PdfPagesMode mode, string title, PdfOperation operation)
    {
        if (await SelectedPdfsAsync(title) is not { } selected || await UnlockPdfsAsync(title, selected) is not { } unlocked)
        {
            return;
        }
        var pdfs = unlocked.Pdfs;
        var choice = await ChoosePdfPagesAsync(mode, title, pdfs, unlocked.Passwords);
        if (choice is null)
        {
            return;
        }
        await RunPdfJobAsync(new PdfJob(operation, [.. pdfs.Select(p => p.Path.Path)], TrashService)
        {
            Pages = choice.Pages,
            QuarterTurns = mode == PdfPagesMode.Rotate ? choice.QuarterTurns : 1,
            Passwords = unlocked.Passwords,
        }, pdfs, null);
    }

    /// <summary>
    /// The page picker over the first PDF; with several, the others' pages can be looked at too (each opened with its
    /// password when first shown, all closed with the picker).
    /// </summary>
    private async Task<PdfPagesChoice?> ChoosePdfPagesAsync(PdfPagesMode mode, string title, IReadOnlyList<VfsEntry> pdfs, IReadOnlyDictionary<string, string> passwords)
    {
        var opened = new Dictionary<int, PdfDocument>();
        async Task<PdfPagesFile?> OpenAsync(int index)
        {
            if (!opened.TryGetValue(index, out var document))
            {
                var path = pdfs[index].Path.Path;
                try
                {
                    document = await Task.Run(() => PdfDocument.Open(File.ReadAllBytes(path), passwords.GetValueOrDefault(path)));
                }
                catch (IOException ex)
                {
                    await _dialogs.ShowMessageAsync(title, ex.Message);
                    return null;
                }
                opened[index] = document;
            }
            var shown = document;
            Task<Avalonia.Media.Imaging.Bitmap?> Render(int page, int width) => Task.Run<Avalonia.Media.Imaging.Bitmap?>(() =>
            {
                try
                {
                    var (pageWidth, pageHeight) = shown.PageSize(page);
                    var (w, h) = Views.Lister.PdfView.PagePixels(width, pageWidth, pageHeight);
                    return Views.Lister.PdfView.ToBitmap(shown.Render(page, w, h), w, h);
                }
                catch (ObjectDisposedException)
                {
                    return null; // the picker was closed meanwhile
                }
            });
            return new PdfPagesFile(document.PageCount, Render);
        }
        try
        {
            if (await OpenAsync(0) is not { } first)
            {
                return null;
            }
            return await _dialogs.ChoosePdfPagesAsync(new PdfPagesRequest(mode, pdfs[0].Name, first.PageCount, first.Render, pdfs.Count)
            {
                FileNames = pdfs.Count > 1 ? [.. pdfs.Select(p => p.Name)] : null,
                OpenFile = pdfs.Count > 1 ? OpenAsync : null,
            });
        }
        finally
        {
            foreach (var document in opened.Values)
            {
                document.Dispose();
            }
        }
    }

    /// <summary>
    /// The passwords of the protected PDFs among <paramref name="pdfs"/>, asked one by one (again when wrong, three times
    /// at most); a file whose password is not given is left out and said. Null when none is left. The passwords stay in
    /// memory for the job only.
    /// </summary>
    private async Task<(IReadOnlyList<VfsEntry> Pdfs, IReadOnlyDictionary<string, string> Passwords)?> UnlockPdfsAsync(string title, IReadOnlyList<VfsEntry> pdfs)
    {
        var passwords = new Dictionary<string, string>(StringComparer.Ordinal);
        var kept = new List<VfsEntry>();
        var left = new List<string>();
        foreach (var pdf in pdfs)
        {
            string? password = null;
            var open = false;
            for (var attempt = 0; attempt <= 3; attempt++)
            {
                try
                {
                    var tried = password;
                    using var _ = await Task.Run(() => PdfDocument.Open(File.ReadAllBytes(pdf.Path.Path), tried));
                    open = true;
                    break;
                }
                catch (PdfPasswordException ex) when (attempt < 3)
                {
#pragma warning disable CA1863 // the pattern is the translation of the running language
                    password = await _dialogs.PromptPasswordAsync(title, ex.Wrong
                        ? string.Format(CultureInfo.CurrentCulture, Localizer.T("The password of {0} is not right. Enter it again:"), pdf.Name)
                        : string.Format(CultureInfo.CurrentCulture, Localizer.T("{0} is protected by a password. Its password:"), pdf.Name));
#pragma warning restore CA1863
                    if (string.IsNullOrEmpty(password))
                    {
                        break;
                    }
                }
                catch (PdfPasswordException)
                {
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    open = true; // the job says what is wrong with it
                    break;
                }
            }
            if (open)
            {
                kept.Add(pdf);
                if (password is not null)
                {
                    passwords[pdf.Path.Path] = password;
                }
            }
            else
            {
                left.Add(pdf.Name);
            }
        }
        if (left.Count > 0)
        {
            await _dialogs.ShowMessageAsync(title, Localizer.T("Left out (no password):") + "\n" + string.Join("\n", left));
        }
        return kept.Count == 0 ? null : (kept, passwords);
    }

    /// <summary>The Recycle Bin the PDF tools and encryption use (tests put a folder of their own here).</summary>
    internal ITrashService? TrashOverride { get; set; }

    private ITrashService? TrashService => TrashOverride ?? (_platform.IsAvailable ? _platform : null);

    private async Task RunPdfJobAsync(PdfJob job, IReadOnlyList<VfsEntry> sources, string? focus)
    {
        job.Interaction = new UiJobInteraction(_dialogs);
        var panel = ActivePanel;
        await RunJobAsync(job, queue: false, source: panel, sources);
        if (focus is not null && panel.CurrentPath is { } folder)
        {
            await panel.NavigateAsync(folder, focus);
        }
    }

    /// <summary>The pages typed can be read (the page count is checked for each file when it runs).</summary>
    private static string? PagesProblem(string text) => PdfPages.SyntaxProblem(text);

    private static string? NameProblem(string text) =>
        text.Trim().Length == 0 ? "Name the file." : text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || text.Contains('/', StringComparison.Ordinal) ? "The name cannot hold / or \\." : null;
}
