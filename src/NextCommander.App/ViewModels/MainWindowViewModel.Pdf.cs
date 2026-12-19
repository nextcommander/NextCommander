using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Commands;
using NextCommander.Core.Documents;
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
        if (await SelectedPdfsAsync("Merge PDF files", atLeast: 2) is not { } pdfs || ActivePanel.CurrentPath is not { IsLocal: true } folder)
        {
            return;
        }
        var suggested = Path.GetFileNameWithoutExtension(pdfs[0].Name) + " (merged).pdf";
        var name = await _dialogs.PromptAsync("Merge PDF files", $"{pdfs.Count} files, in the panel's order, into:", suggested, selectBaseName: true,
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
        await RunPdfJobAsync(new PdfJob(PdfOperation.Merge, [.. pdfs.Select(p => p.Path.Path)], TrashService) { Output = output }, pdfs, Path.GetFileName(output));
    }

    public async Task PdfSplitAsync()
    {
        if (await SelectedPdfsAsync("Split PDF files") is not { } pdfs)
        {
            return;
        }
        var pages = await _dialogs.PromptAsync("Split PDF files", "A file for each part (e.g. 1-3, 5, 8-). Empty: a file for each page.", string.Empty, false,
            new PromptOptions(Icon: Nc.Icons.File, ConfirmText: "Split", Validate: PagesProblem));
        if (pages is null)
        {
            return;
        }
        await RunPdfJobAsync(new PdfJob(PdfOperation.Split, [.. pdfs.Select(p => p.Path.Path)], TrashService) { Pages = pages }, pdfs, null);
    }

    public async Task PdfRotateAsync()
    {
        if (await SelectedPdfsAsync("Rotate PDF pages") is not { } pdfs)
        {
            return;
        }
        var turn = await _dialogs.ShowQuickListAsync("Rotate PDF pages",
        [
            new QuickListItem("90° clockwise", null, 1),
            new QuickListItem("180°", null, 2),
            new QuickListItem("90° counterclockwise", null, -1),
        ]);
        if (turn?.Item.Value is not int quarterTurns)
        {
            return;
        }
        var pages = await _dialogs.PromptAsync("Rotate PDF pages", "Pages to rotate (e.g. 1-3, 5, 8-). Empty: every page.", string.Empty, false,
            new PromptOptions(Icon: Nc.Icons.Reset, ConfirmText: "Rotate", Validate: PagesProblem));
        if (pages is null)
        {
            return;
        }
        await RunPdfJobAsync(new PdfJob(PdfOperation.Rotate, [.. pdfs.Select(p => p.Path.Path)], TrashService) { Pages = pages, QuarterTurns = quarterTurns }, pdfs, null);
    }

    public async Task PdfDeletePagesAsync()
    {
        if (await SelectedPdfsAsync("Delete PDF pages") is not { } pdfs)
        {
            return;
        }
        var pages = await _dialogs.PromptAsync("Delete PDF pages", "Pages to delete (e.g. 1-3, 5, 8-). The original goes to the Recycle Bin.", string.Empty, false,
            new PromptOptions(Icon: Nc.Icons.Trash, ConfirmText: "Delete", Validate: text => text.Trim().Length == 0 ? "Name the pages to delete." : PagesProblem(text)));
        if (string.IsNullOrWhiteSpace(pages))
        {
            return;
        }
        await RunPdfJobAsync(new PdfJob(PdfOperation.DeletePages, [.. pdfs.Select(p => p.Path.Path)], TrashService) { Pages = pages }, pdfs, null);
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
