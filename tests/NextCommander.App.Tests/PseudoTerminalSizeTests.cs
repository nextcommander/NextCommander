using System.Text;
using NextCommander.App.Services.Terminal;

namespace NextCommander.App.Tests;

/// <summary>The size the shell sees must be the size the screen draws (on macOS the window size ioctl failed silently:
/// the prompt started at the bottom and ls laid its columns out for another width).</summary>
public sealed class PseudoTerminalSizeTests
{
    [Fact]
    public async Task The_shell_sees_the_size_given_at_start_and_after_a_resize()
    {
        if (OperatingSystem.IsWindows() || !File.Exists("/bin/sh"))
        {
            return;
        }
        var text = new StringBuilder();
        using var terminal = PseudoTerminal.Start("/bin/sh", "", Path.GetTempPath(), 97, 31);
        terminal.Output += s => { lock (text) { text.Append(s); } };

        Assert.True(await AskSizeAsync(terminal, text, "31 97"), Seen(text));
        terminal.Resize(143, 44);
        Assert.True(await AskSizeAsync(terminal, text, "44 143"), Seen(text));
    }

    private static async Task<bool> AskSizeAsync(PseudoTerminal terminal, StringBuilder text, string expected)
    {
        terminal.Write(Encoding.UTF8.GetBytes("stty size\r"));
        for (var i = 0; i < 100; i++)
        {
            lock (text)
            {
                if (text.ToString().Contains(expected, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            await Task.Delay(50);
        }
        return false;
    }

    private static string Seen(StringBuilder text)
    {
        lock (text)
        {
            return text.ToString();
        }
    }
}
