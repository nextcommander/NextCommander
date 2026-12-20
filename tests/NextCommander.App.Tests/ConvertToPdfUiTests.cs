using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Documents;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>Convert to PDF... (user's request, 20 December 2026): from the panel with a fake soffice, undo, no LibreOffice, the dialog.</summary>
public sealed class ConvertToPdfUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A soffice writing "PDF of &lt;contents&gt;" for every input.</summary>
    private sealed class FakeOffice : IOfficeRunner
    {
        public int Calls { get; private set; }

        public Task<OfficeRun> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Calls++;
            var at = arguments.ToList().IndexOf("--outdir");
            foreach (var input in arguments.Skip(at + 2))
            {
                File.WriteAllText(Path.Combine(arguments[at + 1], Path.GetFileNameWithoutExtension(input) + ".pdf"), "PDF of " + File.ReadAllText(input));
            }
            return Task.FromResult(new OfficeRun(0, string.Empty, false));
        }
    }

    private sealed class FolderTrash(string folder) : ITrashService
    {
        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Guid.NewGuid().ToString("N")));
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task Converts_the_selected_documents_into_the_other_panel_and_undoes()
    {
        File.WriteAllText(_fx.L("report.docx"), "R");
        var (_, vm) = await _fx.OpenAsync();
        vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        var office = new FakeOffice();
        vm.ConvertToPdfProgramOverride = "soffice";
        vm.ConvertToPdfRunnerOverride = office;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        await vm.Right.NavigateAsync(VfsPath.Local(_fx.R()));
        vm.Left.MarkNames(["report.docx", "a.txt", "b.log"]);
        Assert.True(ViewModels.MainWindowViewModel.ConvertToPdfAvailable(vm.Left));

        await vm.ExecuteAsync("nc_ConvertToPdf");
        var request = _fx.Dialogs.LastConvertToPdf!;
        Assert.Equal(["a.txt", "report.docx"], request.Names.Order()); // b.log is no document
        Assert.Equal(VfsPath.Local(_fx.R()).ToDisplayString(), request.OtherFolder);
        Assert.Equal(1, office.Calls);
        Assert.Equal("PDF of R", File.ReadAllText(_fx.R("report.pdf")));
        Assert.Equal("PDF of A", File.ReadAllText(_fx.R("a.pdf")));

        await UiFixture.WaitUntilAsync(() => vm.Undo.Count > 0);
        await vm.ExecuteAsync("nc_Undo");
        Assert.False(File.Exists(_fx.R("report.pdf")));
        Assert.False(File.Exists(_fx.R("a.pdf")));

        // beside each file, the choice kept for the next time
        _fx.Dialogs.ConvertToPdfHandler = r => new ConvertToPdfChoice(PdfTarget.NextToEach, PdfExisting.NewName);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "report.docx");
        await vm.ExecuteAsync("nc_ConvertToPdf");
        Assert.True(File.Exists(_fx.L("report.pdf")));
        _fx.Dialogs.ConvertToPdfHandler = null;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "report.docx");
        await vm.ExecuteAsync("nc_ConvertToPdf");
        Assert.Equal(PdfTarget.NextToEach, _fx.Dialogs.LastConvertToPdf!.Target);
        Assert.True(File.Exists(_fx.L("report (2).pdf")));
    }

    [AvaloniaFact]
    public async Task Without_libreoffice_extra_programs_are_offered_and_the_menu_shows_it_for_documents()
    {
        File.WriteAllText(_fx.L("sheet.xlsx"), "S");
        var (w, vm) = await _fx.OpenAsync();
        vm.ConvertToPdfProgramOverride = string.Empty;
        _fx.Dialogs.ConfirmAnswer = false;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "sheet.xlsx");
        await vm.ExecuteAsync("nc_ConvertToPdf");
        Assert.Contains("needs LibreOffice", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.Null(_fx.Dialogs.LastConvertToPdf);

        var panel = w.GetVisualDescendants().OfType<Views.FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        Assert.Contains(panel.MenuShown(), i => i.Text == "PDF tools" && i.Visible);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "b.log");
        Assert.False(ViewModels.MainWindowViewModel.ConvertToPdfAvailable(vm.Left));
        await vm.ExecuteAsync("nc_ConvertToPdf");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Select documents LibreOffice can convert", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void The_dialog_offers_the_other_panel_only_when_there_is_one()
    {
        var dialog = new ConvertToPdfDialog(new ConvertToPdfRequest(["a.docx", "b.odt"], "/tmp/out", PdfTarget.Folder, PdfExisting.Skip));
        Assert.Equal(PdfTarget.Folder, dialog.Target);
        Assert.Equal(PdfExisting.Skip, dialog.Existing);
        Assert.Equal("/tmp/out", dialog.WhereText);
        dialog.Choose(PdfTarget.NextToEach, PdfExisting.Overwrite);
        Assert.Equal(PdfTarget.NextToEach, dialog.Target);
        Assert.Equal(PdfExisting.Overwrite, dialog.Existing);
        Assert.Equal("Each PDF goes into its document's folder.", dialog.WhereText);

        var without = new ConvertToPdfDialog(new ConvertToPdfRequest(["a.docx"], null, PdfTarget.Folder, PdfExisting.NewName));
        Assert.Equal(PdfTarget.NextToEach, without.Target);
        Assert.Equal(PdfExisting.NewName, without.Existing);
    }
}
