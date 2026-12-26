using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NextCommander.Core.Config;
using Serilog;

namespace NextCommander.App.Services;

/// <summary>
/// Watches the system's clipboard for what other programs copy (user's request, 20 December 2026), for the clipboard
/// history: once a second a change number is read without the contents (<see cref="Platform.ClipboardChanges"/>);
/// only after a change are the formats read, and the files or text taken unless a concealed format marks them
/// (<see cref="ClipboardPrivacy"/>). Where the system has no change number (Linux) the formats and text are compared
/// every two seconds instead. The program's own copies are recorded where they are made and skipped here.
/// </summary>
public sealed class ClipboardWatcher : IDisposable
{
    private readonly Func<IClipboard?> _clipboard;
    private readonly Func<bool> _enabled;
    private readonly Action<ClipboardHistoryEntry> _record;
    private readonly DispatcherTimer _timer;
    private readonly Func<long?> _counter;
    private long? _last;
    private string? _lastSignature;
    private bool _skipNext;
    private bool _reading;
    private int _ticks;

    public ClipboardWatcher(Func<IClipboard?> clipboard, Func<bool> enabled, Action<ClipboardHistoryEntry> record, Func<long?>? counter = null)
    {
        _clipboard = clipboard;
        _enabled = enabled;
        _record = record;
        _counter = counter ?? Platform.ClipboardChanges.Count;
        _last = _counter(); // what was on the clipboard before the start is not taken
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, async (_, _) => await CheckAsync());
    }

    /// <summary>Starts watching.</summary>
    public void Start() => _timer.Start();

    /// <summary>The program changed the clipboard itself (recorded there): the change is not taken again.</summary>
    public void OwnChange()
    {
        _last = _counter();
        _skipNext = true;
    }

    /// <summary>One look at the clipboard (the timer; tests call it).</summary>
    public async Task CheckAsync()
    {
        if (_reading || !_enabled() || _clipboard() is not { } clipboard)
        {
            return;
        }
        var count = _counter();
        if (count is not null)
        {
            if (count == _last)
            {
                return;
            }
            _last = count;
            if (_skipNext)
            {
                _skipNext = false;
                return;
            }
        }
        else if (++_ticks % 2 != 0)
        {
            return; // no change number: the contents every two seconds
        }
        _reading = true;
        try
        {
            await ReadAsync(clipboard, compare: count is null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or TimeoutException)
        {
            Log.Debug(ex, "The clipboard could not be read");
        }
        finally
        {
            _reading = false;
        }
    }

    private async Task ReadAsync(IClipboard clipboard, bool compare)
    {
        var formats = (await clipboard.GetDataFormatsAsync()).Select(f => f.Identifier).ToList();
        byte[]? history = null;
        if (formats.Contains(ClipboardPrivacy.WindowsHistoryFormat, StringComparer.OrdinalIgnoreCase))
        {
            history = await clipboard.TryGetValueAsync(DataFormat.CreateBytesPlatformFormat(ClipboardPrivacy.WindowsHistoryFormat));
        }
        if (ClipboardPrivacy.IsConcealed(formats, history))
        {
            _lastSignature = null;
            return;
        }
        var files = await clipboard.TryGetFilesAsync();
        var paths = files?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        string? text = paths.Count == 0 ? await clipboard.TryGetTextAsync() : null;
        if (compare)
        {
            // Linux: a change only when the contents differ from the last look
            var signature = paths.Count > 0 ? "files:" + string.Join("\n", paths) : "text:" + text;
            var first = _lastSignature is null && !_seenOnce;
            _seenOnce = true;
            if (signature == _lastSignature || first)
            {
                _lastSignature = signature;
                return;
            }
            _lastSignature = signature;
            if (_skipNext)
            {
                _skipNext = false;
                return;
            }
        }
        if (paths.Count > 0)
        {
            _record(ClipboardHistoryEntry.ForFiles(paths, cut: await FileClipboard.CutByOtherProgramAsync(clipboard), DateTime.UtcNow));
        }
        else if (!string.IsNullOrEmpty(text))
        {
            _record(ClipboardHistoryEntry.ForText(text, DateTime.UtcNow));
        }
    }

    private bool _seenOnce;

    public void Dispose() => _timer.Stop();
}
