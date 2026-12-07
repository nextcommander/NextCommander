using NextCommander.Platform;

namespace NextCommander.Core.Tests;

/// <summary>macOS: a .dmg mounted like Finder does (user's request, 5 December 2026), through a fake hdiutil.</summary>
[Collection("DiskImages")]
public sealed class DmgMountTests
{
    private const string Image = "/Users/me/Downloads/Demo App.dmg";

    /// <summary>A fake hdiutil: the image's license / encryption, its calls (with the text given on input).</summary>
    private sealed class FakeHdiutil
    {
        public bool License { get; init; }
        public bool Encrypted { get; init; }
        public List<(string Arguments, string? Input)> Calls { get; } = [];
        private bool _mounted;

        public Task<(int, string, string)> Run(string program, IReadOnlyList<string> arguments, CancellationToken ct) =>
            RunWithInput(program, arguments, null, null, ct);

        public Task<(int, string, string)> RunWithInput(string program, IReadOnlyList<string> arguments, string? input, IReadOnlyDictionary<string, string>? environment, CancellationToken ct)
        {
            Assert.Equal("hdiutil", program);
            Calls.Add((string.Join(' ', arguments), input));
            switch (arguments[0])
            {
                case "info":
                    return Done(_mounted ? $"================================================\nimage-path      : {Image}\n/dev/disk5s1\t41504653\t/Volumes/Demo\n" : string.Empty);
                case "imageinfo":
                    if (Encrypted && arguments[1] != "-stdinpass")
                    {
                        Assert.Fail("hdiutil waits for the password of an encrypted image without -stdinpass");
                    }
                    if (Encrypted && input != "secret\0")
                    {
                        return Task.FromResult((1, string.Empty, "hdiutil: imageinfo failed - Authentication error"));
                    }
                    return Done($"Format: UDZO\nProperties:\n\tEncrypted: {(Encrypted ? "true" : "false")}\n\tSoftware License Agreement: {(License ? "true" : "false")}\n");
                case "isencrypted":
                    return Done(Encrypted ? "encrypted: YES\n" : "encrypted: NO\n");
                case "attach":
                    if (Encrypted)
                    {
                        Assert.Equal("-stdinpass", arguments[1]); // also the run reading the license
                        if (!(input ?? string.Empty).StartsWith("secret\0", StringComparison.Ordinal))
                        {
                            return Task.FromResult((1, string.Empty, "hdiutil: attach failed - Authentication error"));
                        }
                        input = input![7..]; // the password ends at its NUL: the rest answers the license
                    }
                    if (License && input is not { Length: > 0 } answer)
                    {
                        return Task.FromResult((1, string.Empty, "license not agreed"));
                    }
                    if (License && input!.StartsWith('N'))
                    {
                        Assert.Equal("cat", environment?["PAGER"]);
                        return Task.FromResult((1, "DEMO LICENSE\nYou may use it.\nAgree Y/N? ", string.Empty));
                    }
                    _mounted = true;
                    return Done("/dev/disk5          \tGUID_partition_scheme\t\n/dev/disk5s1        \tApple_HFS\t/Volumes/Demo\n");
                default:
                    return Done(string.Empty);
            }
        }

        private static Task<(int, string, string)> Done(string output) => Task.FromResult((0, output, string.Empty));
    }

    private static async Task<T> With<T>(FakeHdiutil fake, Func<Task<T>> body)
    {
        var (run, input) = (DiskImages.Run, DiskImages.RunWithInput);
        DiskImages.Run = fake.Run;
        DiskImages.RunWithInput = fake.RunWithInput;
        try
        {
            return await body();
        }
        finally
        {
            (DiskImages.Run, DiskImages.RunWithInput) = (run, input);
        }
    }

    [Fact]
    public void Dmg_images_are_mountable_on_macos_only()
    {
        Assert.Equal(OperatingSystem.IsMacOS(), DiskImages.CanMount("x.dmg"));
        Assert.Equal(OperatingSystem.IsMacOS(), DiskImages.CanMount("x.SPARSEIMAGE"));
        Assert.True(DiskImages.IsAppleImage("Demo.DMG"));
        Assert.False(DiskImages.IsAppleImage("Demo.iso"));
    }

    [Fact]
    public async Task A_dmg_is_attached_like_finder_and_only_once()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var fake = new FakeHdiutil();
        Assert.Equal("/Volumes/Demo", await With(fake, () => DiskImages.MountAsync(Image, null, CancellationToken.None)));
        var attach = fake.Calls.Single(c => c.Arguments.StartsWith("attach", StringComparison.Ordinal));
        Assert.Equal("attach " + Image, attach.Arguments); // shown in Finder's sidebar, writable when the image is
        Assert.Equal("/Volumes/Demo", await With(fake, () => DiskImages.MountAsync(Image, null, CancellationToken.None)));
        Assert.Single(fake.Calls, c => c.Arguments.StartsWith("attach", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_iso_keeps_its_read_only_hidden_attach()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var fake = new FakeHdiutil();
        await With(fake, () => DiskImages.MountAsync("/x/disc.iso", null, CancellationToken.None));
        Assert.Contains(fake.Calls, c => c.Arguments == "attach -readonly -nobrowse /x/disc.iso");
    }

    [Fact]
    public async Task The_license_is_shown_and_agreed_before_mounting()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        string? shown = null;
        var fake = new FakeHdiutil { License = true };
        var questions = new DiskImages.MountQuestions { AgreeToLicense = text => { shown = text; return Task.FromResult(true); } };
        Assert.Equal("/Volumes/Demo", await With(fake, () => DiskImages.MountAsync(Image, questions, CancellationToken.None)));
        Assert.Equal("DEMO LICENSE\nYou may use it.", shown);
        Assert.Contains(fake.Calls, c => c.Arguments.StartsWith("attach", StringComparison.Ordinal) && c.Input == "Y\n");

        // refused: nothing mounted, quietly cancelled
        var refused = new FakeHdiutil { License = true };
        var no = new DiskImages.MountQuestions { AgreeToLicense = _ => Task.FromResult(false) };
        await Assert.ThrowsAsync<OperationCanceledException>(() => With(refused, () => DiskImages.MountAsync(Image, no, CancellationToken.None)));
        Assert.DoesNotContain(refused.Calls, c => c.Input == "Y\n");
    }

    [Fact]
    public async Task An_encrypted_image_asks_for_its_password()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var fake = new FakeHdiutil { Encrypted = true };
        var asked = new List<bool>();
        var answers = new Queue<string>(["wrong", "secret"]);
        var questions = new DiskImages.MountQuestions { AskPassword = again => { asked.Add(again); return Task.FromResult<string?>(answers.Dequeue()); } };
        Assert.Equal("/Volumes/Demo", await With(fake, () => DiskImages.MountAsync(Image, questions, CancellationToken.None)));
        Assert.Equal([false, true], asked); // a wrong one asked again
        Assert.Contains(fake.Calls, c => c.Arguments == "attach -stdinpass " + Image && c.Input == "secret\0");

        var cancelled = new FakeHdiutil { Encrypted = true };
        var none = new DiskImages.MountQuestions { AskPassword = _ => Task.FromResult<string?>(null) };
        await Assert.ThrowsAsync<OperationCanceledException>(() => With(cancelled, () => DiskImages.MountAsync(Image, none, CancellationToken.None)));

        var giveUp = new FakeHdiutil { Encrypted = true };
        var wrong = new DiskImages.MountQuestions { AskPassword = _ => Task.FromResult<string?>("wrong") };
        var error = await Assert.ThrowsAsync<IOException>(() => With(giveUp, () => DiskImages.MountAsync(Image, wrong, CancellationToken.None)));
        Assert.Contains("Authentication error", error.Message, StringComparison.Ordinal);
        Assert.Equal(3, giveUp.Calls.Count(c => c.Arguments.StartsWith("imageinfo", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task An_encrypted_image_with_a_license_gets_its_password_before_the_answer()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var fake = new FakeHdiutil { Encrypted = true, License = true };
        var questions = new DiskImages.MountQuestions
        {
            AskPassword = _ => Task.FromResult<string?>("secret"),
            AgreeToLicense = _ => Task.FromResult(true),
        };
        Assert.Equal("/Volumes/Demo", await With(fake, () => DiskImages.MountAsync(Image, questions, CancellationToken.None)));
        Assert.Contains(fake.Calls, c => c.Arguments == "attach -stdinpass " + Image && c.Input == "secret\0N\n");
        Assert.Contains(fake.Calls, c => c.Arguments == "attach -stdinpass " + Image && c.Input == "secret\0Y\n");
    }

    /// <summary>
    /// Real images made with hdiutil (FM_TEST_MOUNT=1, macOS): an encrypted one, one with a license agreement (added with
    /// udifrez) and one with both, mounted through the program's own steps and ejected.
    /// </summary>
    [Fact]
    public async Task Real_encrypted_and_licensed_images_mount()
    {
        if (!OperatingSystem.IsMacOS() || Environment.GetEnvironmentVariable("FM_TEST_MOUNT") != "1")
        {
            return;
        }
        var folder = Path.Combine(Path.GetTempPath(), "nc-dmg-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "src", "readme.txt"), "hi");
        var sla = Path.Combine(folder, "sla.plist");
        File.WriteAllText(sla, LicenseResources("TEST LICENSE\rYou may use it."));
        try
        {
            foreach (var (name, encrypted, license) in new[] { ("NcEnc", true, false), ("NcLic", false, true), ("NcBoth", true, true) })
            {
                var image = Path.Combine(folder, name + ".dmg");
                List<string> create = ["create", "-quiet", "-srcfolder", Path.Combine(folder, "src"), "-volname", name, "-format", "UDZO"];
                if (encrypted)
                {
                    create.AddRange(["-encryption", "AES-128", "-stdinpass"]);
                }
                create.Add(image);
                Assert.Equal(0, (await DiskImages.RunWithInput("hdiutil", create, encrypted ? "secret" : string.Empty, null, CancellationToken.None)).Exit);
                if (license)
                {
                    List<string> rez = encrypted ? ["udifrez", "-stdinpass", "-xml", sla, "", image] : ["udifrez", "-xml", sla, "", image];
                    Assert.Equal(0, (await DiskImages.RunWithInput("hdiutil", rez, encrypted ? "secret" : string.Empty, null, CancellationToken.None)).Exit);
                }
                string? shown = null;
                var asked = 0;
                var questions = new DiskImages.MountQuestions
                {
                    AskPassword = again => { asked++; return Task.FromResult<string?>(again ? "secret" : "wrong"); },
                    AgreeToLicense = text => { shown = text; return Task.FromResult(true); },
                };
                var mounted = await DiskImages.MountAsync(image, questions, CancellationToken.None);
                try
                {
                    Assert.True(File.Exists(Path.Combine(mounted, "readme.txt")), name);
                    Assert.Equal(encrypted ? 2 : 0, asked); // the wrong one first, then the right one
                    if (license)
                    {
                        Assert.Contains("TEST LICENSE", shown, StringComparison.Ordinal);
                    }
                }
                finally
                {
                    await DiskImages.UnmountAsync(image, CancellationToken.None);
                }
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The resources of a license agreement as udifrez reads them (LPic, STR#, TEXT; English).</summary>
    private static string LicenseResources(string text)
    {
        static byte[] Pascal(string s) => [(byte)s.Length, .. System.Text.Encoding.ASCII.GetBytes(s)];
        string[] strings = ["English", "Agree", "Disagree", "Print", "Save...", "If you agree, click Agree."];
        byte[] list = [0, (byte)strings.Length, .. strings.SelectMany(Pascal)];
        byte[] lpic = [0, 0, 0, 1, 0, 0, 0, 0, 0, 0];
        static string Entry(byte[] data, string name) =>
            $"<dict><key>Attributes</key><string>0x0000</string><key>Data</key><data>{Convert.ToBase64String(data)}</data><key>ID</key><string>5000</string><key>Name</key><string>{name}</string></dict>";
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<plist version=\"1.0\"><dict>"
            + $"<key>LPic</key><array>{Entry(lpic, string.Empty)}</array>"
            + $"<key>STR#</key><array>{Entry(list, "English")}</array>"
            + $"<key>TEXT</key><array>{Entry(System.Text.Encoding.ASCII.GetBytes(text), "English SLA")}</array>"
            + "</dict></plist>\n";
    }

    [Fact]
    public async Task The_deprecation_warning_is_not_shown_as_the_reason()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var (run, input) = (DiskImages.Run, DiskImages.RunWithInput);
        DiskImages.Run = (_, arguments, _) => Task.FromResult(arguments[0] == "attach"
            ? (1, string.Empty, "hdiutil: WARNING: 'hdiutil attach ...' is deprecated. Please use 'diskutil image attach ...' instead.\nhdiutil: attach failed - no mountable file systems\n")
            : (0, string.Empty, string.Empty));
        try
        {
            var error = await Assert.ThrowsAsync<IOException>(() => DiskImages.MountAsync(Image, null, CancellationToken.None));
            Assert.Equal("Demo App.dmg could not be mounted: hdiutil: attach failed - no mountable file systems", error.Message);
        }
        finally
        {
            (DiskImages.Run, DiskImages.RunWithInput) = (run, input);
        }
    }
}
