using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LibVLCSharp.Shared;

namespace NextCommander.App.Views.Lister;

/// <summary>
/// The video drawn by the program from VLC's frames, where VLC cannot draw into the window itself (user's report,
/// 10 December 2026: on Wayland LibVLCSharp.Avalonia's VideoView has no X11 window to hand over, so VLC opened a window of
/// its own, the video showed twice, and closing that window locked the program). VLC decodes into a buffer of ours
/// (RV32 = BGRA, scaled by VLC to at most <see cref="MaxFrameWidth"/> × <see cref="MaxFrameHeight"/>), and each shown frame is
/// copied into a bitmap on the UI thread.
/// </summary>
internal sealed class VideoFrames : Image, IDisposable
{
    private const uint MaxFrameWidth = 1920;
    private const uint MaxFrameHeight = 1080;

    private readonly object _gate = new();
    // the delegates VLC calls: kept here so the garbage collector does not take them while VLC holds them
    private readonly MediaPlayer.LibVLCVideoFormatCb _format;
    private readonly MediaPlayer.LibVLCVideoCleanupCb _cleanup;
    private readonly MediaPlayer.LibVLCVideoLockCb _lock;
    private readonly MediaPlayer.LibVLCVideoUnlockCb _unlock;
    private readonly MediaPlayer.LibVLCVideoDisplayCb _display;
    private IntPtr _buffer;
    private int _width;
    private int _height;
    private int _pitch;
    private int _pending;
    private WriteableBitmap? _bitmap;

    public VideoFrames(MediaPlayer player)
    {
        Stretch = Stretch.Uniform;
        _format = Format;
        _cleanup = Cleanup;
        _lock = LockFrame;
        _unlock = UnlockFrame;
        _display = Display;
        player.SetVideoFormatCallbacks(_format, _cleanup);
        player.SetVideoCallbacks(_lock, _unlock, _display);
    }

    /// <summary>A video track started (its frames come here): the media view shows the video area then.</summary>
    public event EventHandler? VideoStarted;

    private uint Format(ref IntPtr opaque, IntPtr chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines)
    {
        Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
        var scale = Math.Min(1.0, Math.Min(MaxFrameWidth / (double)Math.Max(1, width), MaxFrameHeight / (double)Math.Max(1, height)));
        width = Math.Max(2, (uint)(width * scale) & ~1u);
        height = Math.Max(2, (uint)(height * scale) & ~1u);
        pitches = width * 4;
        lines = height;
        lock (_gate)
        {
            Free();
            _width = (int)width;
            _height = (int)height;
            _pitch = (int)pitches;
            _buffer = Marshal.AllocHGlobal(_pitch * _height);
        }
        Dispatcher.UIThread.Post(() => VideoStarted?.Invoke(this, EventArgs.Empty));
        return 1; // one picture buffer
    }

    private void Cleanup(ref IntPtr opaque)
    {
        lock (_gate)
        {
            Free();
        }
    }

    // the decoder writes the frame between lock and unlock (one thread): the UI's copy waits meanwhile, so no torn frame
    private IntPtr LockFrame(IntPtr opaque, IntPtr planes)
    {
        Monitor.Enter(_gate);
        Marshal.WriteIntPtr(planes, _buffer);
        return IntPtr.Zero;
    }

    private void UnlockFrame(IntPtr opaque, IntPtr picture, IntPtr planes) => Monitor.Exit(_gate);

    private void Display(IntPtr opaque, IntPtr picture)
    {
        // at most one copy waiting on the UI thread: a slow UI skips frames instead of piling them up
        if (Interlocked.Exchange(ref _pending, 1) == 0)
        {
            Dispatcher.UIThread.Post(Present, DispatcherPriority.Render);
        }
    }

    private void Present()
    {
        Interlocked.Exchange(ref _pending, 0);
        lock (_gate)
        {
            if (_buffer == IntPtr.Zero)
            {
                return;
            }
            if (_bitmap is null || _bitmap.PixelSize.Width != _width || _bitmap.PixelSize.Height != _height)
            {
                _bitmap?.Dispose();
                _bitmap = new WriteableBitmap(new PixelSize(_width, _height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                Source = _bitmap;
            }
            using var target = _bitmap.Lock();
            unsafe
            {
                var rowBytes = Math.Min(_pitch, target.RowBytes);
                for (var row = 0; row < _height; row++)
                {
                    Buffer.MemoryCopy((byte*)_buffer + ((long)row * _pitch), (byte*)target.Address + ((long)row * target.RowBytes), target.RowBytes, rowBytes);
                }
            }
        }
        InvalidateVisual();
    }

    private void Free()
    {
        if (_buffer != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_buffer);
            _buffer = IntPtr.Zero;
        }
    }

    /// <summary>Clears the last frame (another file is played).</summary>
    public void Clear()
    {
        Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
    }

    /// <summary>After the player stopped: the buffer and the bitmap go.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            Free();
        }
        Clear();
    }
}
