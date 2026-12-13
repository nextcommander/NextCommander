using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NextCommander.Platform.Audio;

/// <summary>Records the microphone into a WAV (16 kHz, mono, 16 bit: what speech-to-text services take).</summary>
public interface IAudioRecorder : IDisposable
{
    /// <summary>What records ("Windows", "pw-record" ...), for messages.</summary>
    string Name { get; }

    bool IsRecording { get; }

    /// <summary>Starts recording; an <see cref="InvalidOperationException"/> with a message when the microphone cannot be opened.</summary>
    void Start();

    /// <summary>Stops and returns the recording as a WAV file's bytes.</summary>
    Task<byte[]> StopAsync();

    /// <summary>Stops and throws the recording away.</summary>
    void Cancel();
}

/// <summary>
/// The microphone of this system (user's request, 29 November 2026: speech into the assistant's prompt box): Windows'
/// own wave input (winmm), on Linux PipeWire's / PulseAudio's / ALSA's recorder, on macOS sox or ffmpeg when installed.
/// </summary>
public static class AudioRecorder
{
    public const int SampleRate = 16000;

    /// <summary>A recorder for this system, or null (with <paramref name="why"/>) when there is none.</summary>
    public static IAudioRecorder? Create(out string? why)
    {
        why = null;
        if (OperatingSystem.IsWindows())
        {
            return new WindowsAudioRecorder();
        }
        (string Tool, Func<string, string> Arguments)[] tools = OperatingSystem.IsMacOS()
            ?
            [
                ("rec", file => $"-q -r {SampleRate} -c 1 -b 16 \"{file}\""),
                ("ffmpeg", file => $"-loglevel quiet -f avfoundation -i \":0\" -ar {SampleRate} -ac 1 -y \"{file}\""),
            ]
            :
            [
                ("pw-record", file => $"--rate {SampleRate} --channels 1 --format s16 \"{file}\""),
                ("parecord", file => $"--rate={SampleRate} --channels=1 --format=s16le --file-format=wav \"{file}\""),
                ("arecord", file => $"-q -f S16_LE -r {SampleRate} -c 1 -t wav \"{file}\""),
            ];
        foreach (var (tool, arguments) in tools)
        {
            if (FindOnPath(tool) is { } path)
            {
                return new CommandAudioRecorder(tool, path, arguments);
            }
        }
        why = OperatingSystem.IsMacOS()
            ? "No recorder was found: install sox (brew install sox) or ffmpeg."
            : "No recorder was found: pw-record (PipeWire), parecord (PulseAudio) or arecord (ALSA) is needed.";
        return null;
    }

    private static string? FindOnPath(string tool) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, tool)).FirstOrDefault(File.Exists);
}

/// <summary>WAV files: a header for raw samples, and a header put right again (a recorder stopped by a signal leaves sizes unset).</summary>
public static class Wav
{
    /// <summary>A WAV file of 16-bit mono PCM samples.</summary>
    public static byte[] FromPcm(ReadOnlySpan<byte> pcm, int sampleRate = AudioRecorder.SampleRate)
    {
        var wav = new byte[44 + pcm.Length];
        void Text(int at, string text) => Encoding.ASCII.GetBytes(text).CopyTo(wav, at);
        void Int(int at, int value) => BitConverter.TryWriteBytes(wav.AsSpan(at, 4), value);
        void Short(int at, short value) => BitConverter.TryWriteBytes(wav.AsSpan(at, 2), value);
        Text(0, "RIFF");
        Int(4, 36 + pcm.Length);
        Text(8, "WAVE");
        Text(12, "fmt ");
        Int(16, 16);
        Short(20, 1); // PCM
        Short(22, 1); // mono
        Int(24, sampleRate);
        Int(28, sampleRate * 2);
        Short(32, 2);
        Short(34, 16);
        Text(36, "data");
        Int(40, pcm.Length);
        pcm.CopyTo(wav.AsSpan(44));
        return wav;
    }

    /// <summary>The RIFF and data sizes set from the file's length (the data chunk last, as recorders write it).</summary>
    public static byte[] FixSizes(byte[] wav)
    {
        if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF")
        {
            return wav;
        }
        BitConverter.TryWriteBytes(wav.AsSpan(4, 4), wav.Length - 8);
        for (var at = 12; at + 8 <= wav.Length;)
        {
            var id = Encoding.ASCII.GetString(wav, at, 4);
            var size = BitConverter.ToInt32(wav, at + 4);
            if (id == "data")
            {
                BitConverter.TryWriteBytes(wav.AsSpan(at + 4, 4), wav.Length - at - 8);
                break;
            }
            if (size < 0 || at + 8 + size > wav.Length)
            {
                break;
            }
            at += 8 + size + (size & 1);
        }
        return wav;
    }

    /// <summary>How long the samples of a 16-bit mono WAV play.</summary>
    public static TimeSpan Length(byte[] wav, int sampleRate = AudioRecorder.SampleRate) =>
        TimeSpan.FromSeconds(Math.Max(0, wav.Length - 44) / (2.0 * sampleRate));
}

/// <summary>Windows' wave input (winmm): a few buffers in unmanaged memory handed back and forth while it records.</summary>
internal sealed partial class WindowsAudioRecorder : IAudioRecorder
{
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint WhdrDone = 1;
    private const int Buffers = 4;
    private const int BufferBytes = AudioRecorder.SampleRate * 2 / 10; // 100 ms each

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public nint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nint Reserved;
    }

    [LibraryImport("winmm.dll")]
    private static partial uint waveInOpen(out nint handle, uint deviceId, ref WaveFormat format, nint callback, nint instance, uint flags);

    [LibraryImport("winmm.dll")]
    private static unsafe partial uint waveInPrepareHeader(nint handle, WaveHeader* header, uint size);

    [LibraryImport("winmm.dll")]
    private static unsafe partial uint waveInUnprepareHeader(nint handle, WaveHeader* header, uint size);

    [LibraryImport("winmm.dll")]
    private static unsafe partial uint waveInAddBuffer(nint handle, WaveHeader* header, uint size);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInStart(nint handle);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInReset(nint handle);

    [LibraryImport("winmm.dll")]
    private static partial uint waveInClose(nint handle);

    private nint _handle;
    private unsafe WaveHeader*[] _headers = [];
    private readonly MemoryStream _pcm = new();
    private Thread? _thread;
    private volatile bool _recording;

    public string Name => "Windows";

    public bool IsRecording => _recording;

    public unsafe void Start()
    {
        if (_recording)
        {
            return;
        }
        var format = new WaveFormat
        {
            FormatTag = 1, Channels = 1, SamplesPerSec = AudioRecorder.SampleRate, AvgBytesPerSec = AudioRecorder.SampleRate * 2, BlockAlign = 2, BitsPerSample = 16,
        };
        var result = waveInOpen(out _handle, WaveMapper, ref format, 0, 0, 0);
        if (result != 0)
        {
            throw new InvalidOperationException($"The microphone could not be opened (winmm error {result}). Is one connected and allowed in Windows' privacy settings?");
        }
        _pcm.SetLength(0);
        _headers = new WaveHeader*[Buffers];
        for (var i = 0; i < Buffers; i++)
        {
            var header = (WaveHeader*)NativeMemory.AllocZeroed((nuint)sizeof(WaveHeader));
            header->Data = (nint)NativeMemory.Alloc(BufferBytes);
            header->BufferLength = BufferBytes;
            _headers[i] = header;
            if (waveInPrepareHeader(_handle, header, (uint)sizeof(WaveHeader)) != 0 || waveInAddBuffer(_handle, header, (uint)sizeof(WaveHeader)) != 0)
            {
                Close();
                throw new InvalidOperationException("The microphone's buffers could not be set up.");
            }
        }
        _recording = true;
        if (waveInStart(_handle) != 0)
        {
            _recording = false;
            Close();
            throw new InvalidOperationException("The microphone could not start recording.");
        }
        _thread = new Thread(Collect) { IsBackground = true, Name = "Microphone" };
        _thread.Start();
    }

    /// <summary>Takes the filled buffers and hands them back while recording.</summary>
    private void Collect()
    {
        while (_recording)
        {
            Take(requeue: true);
            Thread.Sleep(30);
        }
    }

    private unsafe void Take(bool requeue)
    {
        foreach (var header in _headers)
        {
            if ((Volatile.Read(ref header->Flags) & WhdrDone) == 0)
            {
                continue;
            }
            if (header->BytesRecorded > 0)
            {
                lock (_pcm)
                {
                    _pcm.Write(new ReadOnlySpan<byte>((void*)header->Data, (int)header->BytesRecorded));
                }
            }
            header->BytesRecorded = 0;
            header->Flags &= ~WhdrDone;
            if (requeue)
            {
                _ = waveInAddBuffer(_handle, header, (uint)sizeof(WaveHeader));
            }
        }
    }

    public async Task<byte[]> StopAsync()
    {
        if (!_recording)
        {
            return Wav.FromPcm([]);
        }
        _recording = false;
        if (_thread is { } thread)
        {
            await Task.Run(() => thread.Join(1000)).ConfigureAwait(false);
        }
        _ = waveInReset(_handle); // hands back the buffers being filled, marked done
        Take(requeue: false);
        Close();
        lock (_pcm)
        {
            return Wav.FromPcm(_pcm.ToArray());
        }
    }

    public void Cancel()
    {
        if (!_recording)
        {
            return;
        }
        _recording = false;
        _thread?.Join(1000);
        _ = waveInReset(_handle);
        Close();
        _pcm.SetLength(0);
    }

    private unsafe void Close()
    {
        foreach (var header in _headers)
        {
            if (header is null)
            {
                continue;
            }
            _ = waveInUnprepareHeader(_handle, header, (uint)sizeof(WaveHeader));
            NativeMemory.Free((void*)header->Data);
            NativeMemory.Free(header);
        }
        _headers = [];
        _ = waveInClose(_handle);
        _handle = 0;
    }

    public void Dispose() => Cancel();
}

/// <summary>A command-line recorder writing a WAV file until it gets SIGINT (which lets it finish the file).</summary>
internal sealed class CommandAudioRecorder(string name, string path, Func<string, string> arguments) : IAudioRecorder
{
    private Process? _process;
    private string? _file;

    public string Name => name;

    public bool IsRecording => _process is { HasExited: false };

    public void Start()
    {
        if (IsRecording)
        {
            return;
        }
        _file = Path.Combine(NextCommander.Core.Config.PrivateTemp.Root, $"nc-speech-{Guid.NewGuid():N}.wav");
        try
        {
            _process = Process.Start(new ProcessStartInfo(path, arguments(_file)) { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException($"{name} could not be started: {ex.Message}", ex);
        }
        if (_process is null)
        {
            throw new InvalidOperationException($"{name} could not be started.");
        }
    }

    public async Task<byte[]> StopAsync()
    {
        if (_process is not { } process || _file is not { } file)
        {
            return Wav.FromPcm([]);
        }
        Interrupt(process);
        using (var wait = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
        {
            try
            {
                await process.WaitForExitAsync(wait.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill();
            }
        }
        if (!process.HasExited && process.ExitCode != 0 && !File.Exists(file))
        {
            throw new InvalidOperationException($"{name} recorded nothing (exit code {process.ExitCode}).");
        }
        process.Dispose();
        _process = null;
        try
        {
            return File.Exists(file) ? Wav.FixSizes(await File.ReadAllBytesAsync(file).ConfigureAwait(false)) : Wav.FromPcm([]);
        }
        finally
        {
            TryDelete(file);
        }
    }

    /// <summary>SIGINT (the recorders then write the end of their file); ffmpeg also takes "q".</summary>
    private void Interrupt(Process process)
    {
        try
        {
            if (name == "ffmpeg")
            {
                process.StandardInput.Write('q');
                process.StandardInput.Flush();
                return;
            }
            using var kill = Process.Start(new ProcessStartInfo("kill", $"-INT {process.Id}") { UseShellExecute = false, CreateNoWindow = true });
            kill?.WaitForExit(2000);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // stopped below
        }
    }

    public void Cancel()
    {
        if (_process is { } process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // ended meanwhile
            }
            process.Dispose();
            _process = null;
        }
        if (_file is { } file)
        {
            TryDelete(file);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temp file left behind
        }
    }

    public void Dispose() => Cancel();
}
