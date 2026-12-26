using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using NextCommander.Platform.Windows;

namespace NextCommander.Core.Tests;

/// <summary>Windows' own OCR through Windows PowerShell (user's request, 19 December 2026): the script and its server.</summary>
[Collection("WindowsOcr")]
public sealed class WindowsOcrTests : IDisposable
{
    public void Dispose()
    {
        WindowsOcr.StartOverride = null;
        WindowsOcr.Reset();
    }

    /// <summary>A made-up server speaking the script's protocol; <paramref name="first"/> is its first line.</summary>
    private static (TextWriter, TextReader, IDisposable) FakeServer(string first, List<string> asked, int answers = int.MaxValue)
    {
        var toServer = new Pipe();
        var fromServer = new Pipe();
        var input = new StreamWriter(toServer.Writer.AsStream()) { AutoFlush = true };
        var output = new StreamReader(fromServer.Reader.AsStream());
        _ = Task.Run(async () =>
        {
            await using var writer = new StreamWriter(fromServer.Writer.AsStream()) { AutoFlush = true };
            using var reader = new StreamReader(toServer.Reader.AsStream());
            await writer.WriteLineAsync(first);
            while (answers-- > 0 && await reader.ReadLineAsync() is { } request)
            {
                var path = Encoding.UTF8.GetString(Convert.FromBase64String(request));
                asked.Add(path);
                if (path.EndsWith("bad.png", StringComparison.Ordinal))
                {
                    await writer.WriteLineAsync("NC-END 1");
                    continue;
                }
                await writer.WriteLineAsync("L Hello " + Path.GetFileName(path));
                await writer.WriteLineAsync("L NC-END is text here");
                await writer.WriteLineAsync("NC-END 0");
            }
        });
        return (input, output, input);
    }

    [Fact]
    public async Task One_server_reads_every_picture_and_a_lost_one_is_started_again()
    {
        var asked = new List<string>();
        var starts = 0;
        WindowsOcr.StartOverride = () =>
        {
            starts++;
            return FakeServer("NC-READY", asked, answers: starts == 1 ? 3 : int.MaxValue);
        };
        Assert.Equal("Hello a.png\nNC-END is text here", await WindowsOcr.RecognizeAsync("/x/a.png", CancellationToken.None)); // a line of text is never the end
        Assert.Null(await WindowsOcr.RecognizeAsync("/x/bad.png", CancellationToken.None));
        Assert.StartsWith("Hello b", await WindowsOcr.RecognizeAsync("/x/b.png", CancellationToken.None), StringComparison.Ordinal);
        Assert.Equal(1, starts);
        Assert.Equal(["/x/a.png", "/x/bad.png", "/x/b.png"], asked.Select(p => p.Replace('\\', '/')).Select(p => p[p.IndexOf("/x/", StringComparison.Ordinal)..]));

        // the first server has ended: the next picture starts another
        Assert.StartsWith("Hello c", await WindowsOcr.RecognizeAsync("/x/c.png", CancellationToken.None), StringComparison.Ordinal);
        Assert.Equal(2, starts);
    }

    [Fact]
    public async Task Without_an_ocr_language_it_is_not_started_again()
    {
        var starts = 0;
        WindowsOcr.StartOverride = () =>
        {
            starts++;
            return FakeServer("NC-NOENGINE", []);
        };
        Assert.Null(await WindowsOcr.RecognizeAsync("/x/a.png", CancellationToken.None));
        Assert.Null(await WindowsOcr.RecognizeAsync("/x/b.png", CancellationToken.None));
        Assert.Equal(1, starts);
    }

    [Fact]
    public void The_script_goes_whole_as_an_encoded_command()
    {
        var arguments = WindowsOcr.Arguments;
        Assert.Equal("-EncodedCommand", arguments[^2]);
        Assert.Equal(WindowsOcr.Script, Encoding.Unicode.GetString(Convert.FromBase64String(arguments[^1])));
        Assert.DoesNotContain("NC_OCR_PATH", string.Join(" ", arguments.Take(arguments.Count - 1)), StringComparison.Ordinal); // the path never in the command
    }

    [Fact]
    public async Task The_script_parses_in_powershell()
    {
        var pwsh = new[] { "/opt/homebrew/bin/pwsh", "/usr/local/bin/pwsh", "/usr/bin/pwsh", @"C:\Program Files\PowerShell\7\pwsh.exe" }.FirstOrDefault(File.Exists);
        if (pwsh is null)
        {
            return; // no PowerShell here to parse it with
        }
        var file = Path.Combine(Path.GetTempPath(), "nc-ocr-" + Guid.NewGuid().ToString("N") + ".ps1");
        File.WriteAllText(file, WindowsOcr.Script);
        try
        {
            var info = new ProcessStartInfo(pwsh) { RedirectStandardOutput = true, RedirectStandardError = true };
            info.ArgumentList.Add("-NoProfile");
            info.ArgumentList.Add("-Command");
            info.ArgumentList.Add("$e = $null; $null = [System.Management.Automation.Language.Parser]::ParseFile($env:NC_FILE, [ref]$null, [ref]$e); $e.Count; $e | ForEach-Object { $_.Message }");
            info.Environment["NC_FILE"] = file;
            using var process = Process.Start(info)!;
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.Equal("0", output.Trim());
        }
        finally
        {
            File.Delete(file);
        }
    }
}
