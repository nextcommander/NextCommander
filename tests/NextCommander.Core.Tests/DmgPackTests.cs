using System.Diagnostics;
using System.IO.Compression;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Archive;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Packing into a macOS disk image (.dmg) through hdiutil.</summary>
[Collection("DiskImages")]
public sealed class DmgPackTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Arguments_follow_the_level_and_the_password()
    {
        Assert.Equal(["-format", "UDRO"], DmgWriter.FormatArguments(CompressionLevel.NoCompression));
        Assert.Equal(["-format", "ULMO"], DmgWriter.FormatArguments(CompressionLevel.SmallestSize));
        Assert.Equal(["-format", "ULFO"], DmgWriter.FormatArguments(CompressionLevel.Optimal));
        var arguments = DmgWriter.Arguments("/src", "/out/a.dmg", "Vol", CompressionLevel.Fastest, encrypted: true);
        Assert.Equal("create", arguments[0]);
        Assert.Contains("-stdinpass", arguments);
        Assert.Equal("/out/a.dmg", arguments[^1]);
        Assert.DoesNotContain("-encryption", DmgWriter.Arguments("/src", "/out/a.dmg", "Vol", CompressionLevel.Optimal, encrypted: false));
        Assert.Equal(".dmg", PackJob.Extension(PackFormat.Dmg));
    }

    [Fact]
    public void Puppet_strings_give_the_percent()
    {
        Assert.Equal(37, DmgWriter.PercentOf("PERCENT:37.512"));
        Assert.Null(DmgWriter.PercentOf("PERCENT:-1.000000"));
        Assert.Null(DmgWriter.PercentOf("created: /tmp/a.dmg"));
    }

    [Fact]
    public async Task A_folder_is_packed_into_a_dmg_that_mounts_with_its_files()
    {
        if (!DmgWriter.IsAvailable)
        {
            Assert.Skip("hdiutil is only on macOS.");
        }
        var source = Path.Combine(_dir.Root, "Project");
        Directory.CreateDirectory(Path.Combine(source, "docs"));
        await File.WriteAllTextAsync(Path.Combine(source, "docs", "read me.txt"), "hello dmg");
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var folder = (await registry.Resolve(VfsPath.Local(source)).GetEntryAsync(VfsPath.Local(source), CancellationToken.None))!;
        var target = Path.Combine(_dir.Root, "Project.dmg");

        var job = new PackJob(registry, [folder], VfsPath.Local(target), new PackOptions { Format = PackFormat.Dmg });
        await job.RunAsync();

        Assert.Empty(job.Errors);
        Assert.True(File.Exists(target));
        Assert.False(File.Exists(target + ".part.dmg"));
        var mount = Path.Combine(_dir.Root, "mnt");
        Directory.CreateDirectory(mount);
        Assert.Equal(0, Run("attach", "-nobrowse", "-readonly", "-mountpoint", mount, target));
        try
        {
            Assert.Equal("hello dmg", await File.ReadAllTextAsync(Path.Combine(mount, "Project", "docs", "read me.txt")));
        }
        finally
        {
            Run("detach", mount, "-force");
        }
    }

    [Fact]
    public async Task A_password_makes_an_encrypted_image()
    {
        if (!DmgWriter.IsAvailable)
        {
            Assert.Skip("hdiutil is only on macOS.");
        }
        var source = Path.Combine(_dir.Root, "Secret");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "a.txt"), "x");
        var target = Path.Combine(_dir.Root, "Secret.dmg");

        await DmgWriter.CreateAsync(source, target + ".part", "Secret", CompressionLevel.Optimal, "pässword 1", null, CancellationToken.None);
        File.Move(target + ".part", target);

        var info = new ProcessStartInfo("/usr/bin/hdiutil", ["isencrypted", target]) { RedirectStandardOutput = true, UseShellExecute = false };
        using var process = Process.Start(info)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Contains("encrypted: YES", output, StringComparison.Ordinal);
    }

    private static int Run(params string[] arguments)
    {
        var info = new ProcessStartInfo("/usr/bin/hdiutil", arguments) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode;
    }
}
