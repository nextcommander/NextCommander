using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LibVLCSharp.Shared;
using NextCommander.App.Services;
using NextCommander.App.Views.Lister;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>
/// The Lister's video drawn from VLC's frames (Wayland, user's report, 10 December 2026: VLC opened a window of its own)
/// and the audio file without an empty video area. Through the real VLC: skipped where it is not installed.
/// </summary>
public sealed class VideoFramesTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Vlcs_frames_reach_the_bitmap_in_their_colors()
    {
        if (MediaSupport.LibVlc is not { } libVlc)
        {
            return;
        }
        // a still picture plays as a video in VLC: red, 64 × 48
        var picture = _fx.L("red.png");
        using (var red = new WriteableBitmap(new PixelSize(64, 48), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque))
        {
            using (var buffer = red.Lock())
            {
                var pixels = new int[64 * 48];
                Array.Fill(pixels, unchecked((int)0xFFFF0000)); // BGRA in memory: B 0, G 0, R 255, A 255
                Marshal.Copy(pixels, 0, buffer.Address, pixels.Length);
            }
            red.SavePng(picture);
        }

        using var player = new MediaPlayer(libVlc) { Mute = true };
        using var frames = new VideoFrames(player);
        var started = false;
        frames.VideoStarted += (_, _) => started = true;
        using var media = new Media(libVlc, picture, FromType.FromPath, ":image-duration=10");
        player.Play(media);
        try
        {
            await WaitUntilAsync(() => started && frames.Source is WriteableBitmap, 10_000);
            var bitmap = (WriteableBitmap)frames.Source!;
            Assert.Equal(new PixelSize(64, 48), bitmap.PixelSize);
            using var shown = bitmap.Lock();
            var pixel = Marshal.ReadInt32(shown.Address + (shown.RowBytes * 24) + (32 * 4));
            Assert.Equal(0xFF0000, pixel & 0xFFFFFF); // red (the fourth byte is padding)
        }
        finally
        {
            player.Stop();
        }
    }

    [AvaloniaFact]
    public void An_audio_file_shows_its_name_not_an_empty_video_area()
    {
        if (MediaSupport.LibVlc is not { } libVlc)
        {
            return;
        }
        var song = _fx.L("song.mp3");
        File.WriteAllBytes(song, [0x49, 0x44, 0x33, 3, 0, 0, 0, 0, 0, 0]);
        using var view = new MediaView(libVlc, null);
        view.Play(song, song, null, audio: true);
        Assert.False(view.ShowsVideo);
        view.Stop();
    }
}
