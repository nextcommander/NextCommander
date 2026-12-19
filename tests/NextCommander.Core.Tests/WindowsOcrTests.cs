using System.Diagnostics;
using System.Text;
using NextCommander.Platform.Windows;

namespace NextCommander.Core.Tests;

/// <summary>Windows' own OCR through Windows PowerShell (user's request, 19 December 2026): the script itself.</summary>
public sealed class WindowsOcrTests
{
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
