using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Services;
using NextCommander.Core.Documents;
using NextCommander.Core.Vfs;
using NextCommander.Tests.Shared;

namespace NextCommander.App.Tests;

/// <summary>The PDF tools (user's request, 19 December 2026): merge, split, rotate, delete pages from the panel, undo.</summary>
public sealed class PdfToolsUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private void MakePdf(string name, int pages, string prefix) =>
        File.WriteAllBytes(_fx.L(name), TestDocuments.Pdf(pages, text: i => $"{prefix} {i + 1}"));

    private static List<string> Texts(string path)
    {
        using var document = PdfDocument.Open(File.ReadAllBytes(path));
        return [.. Enumerable.Range(0, document.PageCount).Select(i => document.PageText(i).Trim())];
    }

    /// <summary>A Recycle Bin in a folder of the test, so nothing goes to the user's real one.</summary>
    private sealed class FolderTrash(string folder) : NextCommander.Core.Vfs.ITrashService
    {
        public List<string> Moved { get; } = [];

        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(nativePath)));
            Moved.Add(nativePath);
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task Merges_splits_rotates_and_deletes_pages_of_the_selected_pdfs()
    {
        MakePdf("one.pdf", 2, "A");
        MakePdf("two.pdf", 3, "B");
        var (_, vm) = await _fx.OpenAsync();
        var trash = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        vm.TrashOverride = trash;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        vm.Left.MarkNames(["one.pdf", "two.pdf"]);
        Assert.True(ViewModels.MainWindowViewModel.PdfToolsAvailable(vm.Left));

        _fx.Dialogs.NextPrompt = "both";
        await vm.ExecuteAsync("nc_PdfMerge");
        Assert.Equal(["A 1", "A 2", "B 1", "B 2", "B 3"], Texts(_fx.L("both.pdf")));
        Assert.Equal("both.pdf", vm.Left.CursorItem?.FullName); // the new file under the cursor

        // undo takes the merged file away
        await UiFixture.WaitUntilAsync(() => vm.Undo.Count > 0);
        await vm.ExecuteAsync("nc_Undo");
        Assert.Contains("The file made is", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.False(File.Exists(_fx.L("both.pdf")));

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "two.pdf");
        _fx.Dialogs.PdfPagesHandler = request =>
        {
            Assert.Equal(Views.Dialogs.PdfPagesMode.Split, request.Mode);
            Assert.Equal(("two.pdf", 3), (request.FileName, request.PageCount));
            return new Views.Dialogs.PdfPagesChoice("1, 2-3", 0);
        };
        await vm.ExecuteAsync("nc_PdfSplit");
        Assert.Equal(["B 1"], Texts(_fx.L("two - 1.pdf")));
        Assert.Equal(["B 2", "B 3"], Texts(_fx.L("two - 2-3.pdf")));

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "two.pdf");
        _fx.Dialogs.PdfPagesHandler = _ => new Views.Dialogs.PdfPagesChoice("2", 2);
        await vm.ExecuteAsync("nc_PdfRotate");
        using (var document = PdfDocument.Open(File.ReadAllBytes(_fx.L("two.pdf"))))
        {
            Assert.Equal([0, 2, 0], Enumerable.Range(0, 3).Select(document.Rotation));
        }

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "two.pdf");
        _fx.Dialogs.PdfPagesHandler = _ => new Views.Dialogs.PdfPagesChoice("1-2", 0);
        await vm.ExecuteAsync("nc_PdfDeletePages");
        Assert.Equal(["B 3"], Texts(_fx.L("two.pdf")));
        Assert.Equal([_fx.L("both.pdf"), _fx.L("two.pdf"), _fx.L("two.pdf")], trash.Moved); // the undone merge, the two originals
    }

    [AvaloniaFact]
    public async Task The_menus_offer_the_tools_only_for_pdfs_and_merge_needs_two()
    {
        MakePdf("one.pdf", 1, "A");
        var (w, vm) = await _fx.OpenAsync();
        vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        Assert.False(ViewModels.MainWindowViewModel.PdfToolsAvailable(vm.Left));

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "one.pdf");
        Assert.True(ViewModels.MainWindowViewModel.PdfToolsAvailable(vm.Left));
        await vm.ExecuteAsync("nc_PdfMerge");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("at least two PDF files", StringComparison.Ordinal));

        var panel = w.GetVisualDescendants().OfType<Views.FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        Assert.Contains(panel.MenuShown(), i => i.Text == "PDF tools" && i.Visible);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "b.log"); // a.txt shows them since Convert to PDF
        Assert.Contains(panel.MenuShown(), i => i.Text == "PDF tools" && !i.Visible);
    }
    [AvaloniaFact]
    public async Task The_page_picker_follows_clicks_and_the_box_and_draws_the_pages()
    {
        // user's request, 20 December 2026: pages chosen on thumbnails instead of typing "1-3, 7"
        using var document = PdfDocument.Open(TestDocuments.Pdf(6, text: i => $"P {i + 1}"));
        var drawn = new List<int>();
        Task<Avalonia.Media.Imaging.Bitmap?> Render(int page, int width)
        {
            lock (drawn)
            {
                drawn.Add(page);
            }
            var (w, h) = Views.Lister.PdfView.PagePixels(width, 200, 100);
            return Task.FromResult<Avalonia.Media.Imaging.Bitmap?>(Views.Lister.PdfView.ToBitmap(document.Render(page, w, h), w, h));
        }
        var dialog = new Views.Dialogs.PdfPagesDialog(new Views.Dialogs.PdfPagesRequest(Views.Dialogs.PdfPagesMode.Delete, "six.pdf", 6, Render));
        dialog.Show();
        await UiFixture.WaitUntilAsync(() => dialog.DrawnPages == 6);
        Assert.Equal(6, drawn.Distinct().Count());

        Assert.NotNull(dialog.Problem); // nothing chosen to delete
        dialog.Click(1);
        dialog.Click(3, shift: true);
        dialog.Click(5);
        Assert.Equal("2-4, 6", dialog.PagesText);
        Assert.Null(dialog.Problem);
        dialog.Click(2); // off again
        Assert.Equal("2, 4, 6", dialog.PagesText);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            await UiFixture.SettleAsync(2);
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(dialog)!.SavePng(Path.Combine(shots, "pdf-pages.png"));
        }

        dialog.PagesText = "1-6";
        Assert.Equal([0, 1, 2, 3, 4, 5], dialog.Chosen);
        Assert.Contains("without pages", dialog.Problem, StringComparison.Ordinal);
        dialog.PagesText = "x";
        Assert.NotNull(dialog.Problem);
        dialog.PagesText = "3";
        dialog.Accept();
        Assert.Equal(new Views.Dialogs.PdfPagesChoice("3", 0), dialog.Result);

        var rotate = new Views.Dialogs.PdfPagesDialog(new Views.Dialogs.PdfPagesRequest(Views.Dialogs.PdfPagesMode.Rotate, "six.pdf", 6, Render, Files: 2));
        rotate.Show();
        Assert.Null(rotate.Problem); // empty: every page
        rotate.Turn(-1);
        rotate.Click(0);
        rotate.Accept();
        Assert.Equal(new Views.Dialogs.PdfPagesChoice("1", -1), rotate.Result);
    }

    [AvaloniaFact]
    public async Task With_several_pdfs_the_picker_shows_the_pages_of_any_of_them()
    {
        // user's request, 20 December 2026: the picker showed only the first of several PDFs
        using var three = PdfDocument.Open(TestDocuments.Pdf(3));
        using var five = PdfDocument.Open(TestDocuments.Pdf(5));
        Func<int, int, Task<Avalonia.Media.Imaging.Bitmap?>> RenderOf(PdfDocument document) => (page, width) =>
        {
            var (w, h) = Views.Lister.PdfView.PagePixels(width, 200, 100);
            return Task.FromResult<Avalonia.Media.Imaging.Bitmap?>(Views.Lister.PdfView.ToBitmap(document.Render(page, w, h), w, h));
        };
        var opened = new List<int>();
        var dialog = new Views.Dialogs.PdfPagesDialog(new Views.Dialogs.PdfPagesRequest(Views.Dialogs.PdfPagesMode.Rotate, "a.pdf", 3, RenderOf(three), Files: 2)
        {
            FileNames = ["a.pdf", "b.pdf"],
            OpenFile = index =>
            {
                opened.Add(index);
                return Task.FromResult<Views.Dialogs.PdfPagesFile?>(new(5, RenderOf(five)));
            },
        });
        dialog.Show();
        await UiFixture.WaitUntilAsync(() => dialog.DrawnPages == 3);
        dialog.Click(1);
        Assert.Equal("2", dialog.PagesText);

        await dialog.ShowFileAsync(1);
        Assert.Equal([1], opened);
        Assert.Equal(1, dialog.ShownFile);
        Assert.Equal(5, dialog.ShownPageCount);
        await UiFixture.WaitUntilAsync(() => dialog.DrawnPages == 5);
        Assert.Equal(5, dialog.DrawnPages);
        Assert.Equal("2", dialog.PagesText); // the choice applies to both
        Assert.Equal([1], dialog.Chosen);
        dialog.Click(4);
        Assert.Equal("2, 5", dialog.PagesText);
        dialog.Accept();
        Assert.Equal(new Views.Dialogs.PdfPagesChoice("2, 5", 1), dialog.Result);
    }

    [AvaloniaFact]
    public async Task A_protected_pdf_asks_its_password_again_when_wrong_and_stays_protected()
    {
        File.WriteAllBytes(_fx.L("secret.pdf"), TestDocuments.Pdf(3, password: "s3cret", text: i => $"S {i + 1}"));
        var (_, vm) = await _fx.OpenAsync();
        vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "secret.pdf");
        _fx.Dialogs.Passwords.Enqueue("wrong");
        _fx.Dialogs.Passwords.Enqueue("s3cret");
        _fx.Dialogs.PdfPagesHandler = request =>
        {
            Assert.Equal(3, request.PageCount); // opened with the password
            return new Views.Dialogs.PdfPagesChoice("1", 0);
        };
        await vm.ExecuteAsync("nc_PdfDeletePages");
        Assert.Throws<PdfPasswordException>(() => PdfDocument.Open(File.ReadAllBytes(_fx.L("secret.pdf"))).Dispose());
        using (var document = PdfDocument.Open(File.ReadAllBytes(_fx.L("secret.pdf")), "s3cret"))
        {
            Assert.Equal(2, document.PageCount);
        }

        // no password: the file is left out and said
        _fx.Dialogs.PdfPagesHandler = _ => throw new InvalidOperationException("the picker is not shown");
        await vm.ExecuteAsync("nc_PdfDeletePages");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("secret.pdf", StringComparison.Ordinal));
    }
}
