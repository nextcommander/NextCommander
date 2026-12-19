using System.Diagnostics;
using NextCommander.Platform;

namespace NextCommander.Core.Tests;

/// <summary>"Who is using it?" (user's request, 19 December 2026): a made-up /proc, lsof's output, and a real holder.</summary>
public sealed class FileUsersTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nc-users-" + Guid.NewGuid().ToString("N")[..8]);

    public FileUsersTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Process(string proc, int id, string name, string? cwd, params string[] open)
    {
        var folder = Path.Combine(proc, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(Path.Combine(folder, "fd"));
        File.WriteAllText(Path.Combine(folder, "comm"), name + "\n");
        if (cwd is not null)
        {
            File.CreateSymbolicLink(Path.Combine(folder, "cwd"), cwd);
        }
        for (var i = 0; i < open.Length; i++)
        {
            File.CreateSymbolicLink(Path.Combine(folder, "fd", (i + 3).ToString(System.Globalization.CultureInfo.InvariantCulture)), open[i]);
        }
    }

    [Fact]
    public void Linux_processes_holding_a_file_or_working_in_a_folder_are_found()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var proc = Path.Combine(_dir, "proc");
        Directory.CreateDirectory(Path.Combine(proc, "self"));
        Process(proc, 100, "libreoffice", "/home/alex", "/home/alex/Documents/report.odt", "/home/alex/Documents/report.odt (deleted)");
        Process(proc, 200, "bash", "/home/alex/Documents/old");
        Process(proc, 300, "vim", "/tmp", "/home/alex/Documents-2/notes.txt"); // a folder of a similar name: not inside
        Process(proc, 400, "nextcommander", "/home/alex/Documents");

        Assert.Equal(["libreoffice"], FileUsers.FromProc(proc, "/home/alex/Documents/report.odt", self: 400).Select(u => u.Name));
        Assert.Equal([100, 200], FileUsers.FromProc(proc, "/home/alex/Documents", self: 400).Select(u => u.ProcessId).Order());
    }

    [Fact]
    public void Lsofs_fields_name_the_processes()
    {
        Assert.Equal([new FileUser(512, "Preview"), new FileUser(77, "zsh")], FileUsers.ParseLsof("p512\ncPreview\nf3\np77\nczsh\n"));
    }

    [Fact]
    public void A_program_keeping_a_file_open_is_found()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var file = Path.Combine(_dir, "held.txt");
        File.WriteAllText(file, "x");
        using var holder = System.Diagnostics.Process.Start(new ProcessStartInfo("/bin/sh", ["-c", "exec 3<\"$0\"; sleep 30", file]) { UseShellExecute = false })!;
        try
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            IReadOnlyList<FileUser> users = [];
            while (DateTime.UtcNow < deadline && (users = FileUsers.Of(file)).Count == 0)
            {
                Thread.Sleep(200);
            }
            Assert.Contains(users, u => u.ProcessId == holder.Id);
            Assert.Contains(FileUsers.Of(_dir), u => u.ProcessId == holder.Id); // the folder holding it
        }
        finally
        {
            holder.Kill(entireProcessTree: true);
        }
    }
}
