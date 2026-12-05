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
                    return Done($"Format: UDZO\nProperties:\n\tEncrypted: {(Encrypted ? "true" : "false")}\n\tSoftware License Agreement: {(License ? "true" : "false")}\n");
                case "isencrypted":
                    return Done(Encrypted ? "encrypted: YES\n" : "encrypted: NO\n");
                case "attach":
                    if (License && input is not { } answer)
                    {
                        return Task.FromResult((1, string.Empty, "license not agreed"));
                    }
                    if (License && input!.StartsWith('N'))
                    {
                        Assert.Equal("cat", environment?["PAGER"]);
                        return Task.FromResult((1, "DEMO LICENSE\nYou may use it.\nAgree Y/N? ", string.Empty));
                    }
                    if (Encrypted && !(input ?? string.Empty).Contains("secret", StringComparison.Ordinal))
                    {
                        return Task.FromResult((1, string.Empty, "hdiutil: attach failed - Authentication error"));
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
        var questions = new DiskImages.MountQuestions { AskPassword = () => Task.FromResult<string?>("secret") };
        Assert.Equal("/Volumes/Demo", await With(fake, () => DiskImages.MountAsync(Image, questions, CancellationToken.None)));
        Assert.Contains(fake.Calls, c => c.Arguments == "attach -stdinpass " + Image && c.Input == "secret");

        var cancelled = new FakeHdiutil { Encrypted = true };
        var none = new DiskImages.MountQuestions { AskPassword = () => Task.FromResult<string?>(null) };
        await Assert.ThrowsAsync<OperationCanceledException>(() => With(cancelled, () => DiskImages.MountAsync(Image, none, CancellationToken.None)));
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
