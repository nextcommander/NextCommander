using Avalonia.Headless.XUnit;
using NextCommander.Core.Search;
using NextCommander.Platform;
using NextCommander.Platform.MacOS;
using SkiaSharp;

namespace NextCommander.App.Tests;

/// <summary>Offline OCR (user's request, 19 December 2026): a picture with words drawn on it read by macOS' Vision.</summary>
public sealed class TextRecognitionTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "nc-ocr-" + Guid.NewGuid().ToString("N")[..8]);

    public TextRecognitionTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        PictureText.Forget();
        Directory.Delete(_folder, recursive: true);
    }

    internal static string DrawWords(string folder, string name, params string[] lines)
    {
        var path = Path.Combine(folder, name);
        using var bitmap = new SKBitmap(1200, 120 + (100 * lines.Length));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var font = new SKFont(SKTypeface.Default, 64);
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            for (var i = 0; i < lines.Length; i++)
            {
                canvas.DrawText(lines[i], 60, 120 + (100 * i), font, paint);
            }
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [AvaloniaFact]
    public async Task Vision_reads_the_words_of_a_picture_top_to_bottom()
    {
        if (!MacTextRecognition.Available)
        {
            return;
        }
        var picture = DrawWords(_folder, "scan.png", "Invoice number 4711", "Total amount 250 EUR");
        var text = await TextRecognition.RecognizeAsync(picture, CancellationToken.None);
        Assert.NotNull(text);
        var lines = text.Split('\n');
        Assert.Contains("4711", lines[0], StringComparison.Ordinal);
        Assert.Contains("250", lines[^1], StringComparison.Ordinal);
        Assert.Equal(string.Empty, await TextRecognition.RecognizeAsync(DrawWords(_folder, "empty.png"), CancellationToken.None));
        Assert.Null(await TextRecognition.RecognizeAsync(Path.Combine(_folder, "none.png"), CancellationToken.None));
    }

    [AvaloniaFact]
    public async Task A_scanned_pdf_is_read_page_by_page()
    {
        if (!MacTextRecognition.Available)
        {
            return;
        }
        // a PDF holding only a picture of the words, as a scanner makes it
        var picture = DrawWords(_folder, "page.png", "Contract signed 2026");
        var pdf = Path.Combine(_folder, "scan.pdf");
        using (var stream = File.Create(pdf))
        using (var document = SKDocument.CreatePdf(stream))
        using (var image = SKImage.FromEncodedData(picture))
        {
            var canvas = document.BeginPage(612, 792);
            canvas.DrawImage(image, new SKRect(36, 36, 576, 36 + (540f * image.Height / image.Width)));
            document.EndPage();
            document.Close();
        }
        var text = await Services.PictureTextReader.ReadAsync(pdf, CancellationToken.None);
        Assert.NotNull(text);
        Assert.Contains("Contract", text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_text_of_the_selected_pictures_opens_in_the_lister()
    {
        using var fx = new UiFixture();
        var (_, vm) = await fx.OpenAsync();
        File.WriteAllText(fx.L("scan.png"), "x");
        PictureText.Recognizer = (_, _) => Task.FromResult<string?>("Invoice 4711");
        try
        {
            await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(fx.L()), "scan.png");
            Assert.True(NextCommander.App.ViewModels.MainWindowViewModel.PictureTextAvailable(vm.Left));
            await vm.ExecuteAsync("nc_PictureText");
            var shown = Assert.Single(fx.Dialogs.LastLister!.Files);
            Assert.Equal("scan.txt", shown.Name);
            Assert.Equal("Invoice 4711", File.ReadAllText(shown.Path.Path));

            await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(fx.L()), "a.txt");
            Assert.False(NextCommander.App.ViewModels.MainWindowViewModel.PictureTextAvailable(vm.Left));
        }
        finally
        {
            PictureText.Recognizer = null;
        }
    }
}
