using System.Buffers.Binary;
using System.Text;

namespace NextCommander.Tests.Shared;

/// <summary>Tiny songs made for the tests (shared by the Core and App tests): an MP3, a FLAC and a WAV, tagged or not, and a small PNG.</summary>
public static class TestSongs
{
    /// <summary>An MP3: an ID3v2.3 tag when any text is given (TIT2, TPE1, TALB, TRCK) and a few silent MPEG frames.</summary>
    public static byte[] Mp3(string title = "", string artist = "", string album = "", string track = "", Encoding? bytesOf = null)
    {
        // marked ISO-8859-1; bytesOf: the encoding a careless tagger really wrote the bytes in
        byte[] Frame(string id, string text)
        {
            var body = new byte[] { 0 }.Concat((bytesOf ?? Encoding.Latin1).GetBytes(text)).ToArray();
            var frame = new byte[10 + body.Length];
            Encoding.ASCII.GetBytes(id).CopyTo(frame, 0);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(4), body.Length);
            body.CopyTo(frame, 10);
            return frame;
        }
        var frames = new List<byte>();
        foreach (var (id, text) in new[] { ("TIT2", title), ("TPE1", artist), ("TALB", album), ("TRCK", track) })
        {
            if (text.Length > 0)
            {
                frames.AddRange(Frame(id, text));
            }
        }
        var size = frames.Count;
        byte[] header = frames.Count == 0 ? []
            : [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F)];
        // MPEG-1 Layer III, 128 kbps, 44.1 kHz: 417 bytes a frame
        var audio = new List<byte>();
        for (var i = 0; i < 4; i++)
        {
            audio.AddRange([0xFF, 0xFB, 0x90, 0x00]);
            audio.AddRange(new byte[413]);
        }
        return [.. header, .. frames, .. audio];
    }

    /// <summary>A FLAC of its STREAMINFO and a Vorbis comment block (and one frame header).</summary>
    public static byte[] Flac(params (string Key, string Value)[] comments)
    {
        var info = new byte[34];
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(0), 4096);
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(2), 4096);
        // 44100 Hz, 2 channels, 16 bits: 20 bits rate, 3 bits channels - 1, 5 bits bits - 1
        info[10] = 0x0A;
        info[11] = 0xC4;
        info[12] = 0x42;
        info[13] = 0xF0;
        var vendor = "test"u8.ToArray();
        var comment = new List<byte>();
        comment.AddRange(BitConverter.GetBytes(vendor.Length));
        comment.AddRange(vendor);
        comment.AddRange(BitConverter.GetBytes(comments.Length));
        foreach (var (key, value) in comments)
        {
            var text = Encoding.UTF8.GetBytes(key + "=" + value);
            comment.AddRange(BitConverter.GetBytes(text.Length));
            comment.AddRange(text);
        }
        static byte[] Block(int type, bool last, byte[] data) =>
            [(byte)(type | (last ? 0x80 : 0)), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length, .. data];
        return [.. "fLaC"u8.ToArray(), .. Block(0, false, info), .. Block(4, true, [.. comment]), 0xFF, 0xF8, 0, 0];
    }

    /// <summary>A WAV of a fmt chunk and a short silent data chunk (16-bit mono, 8 kHz), without tags.</summary>
    public static byte[] Wav()
    {
        var data = new byte[1600];
        var fmt = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(0), 1); // PCM
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4), 8000);
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8), 16000);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14), 16);
        static byte[] Chunk(string id, byte[] body)
        {
            var chunk = new byte[8 + body.Length];
            Encoding.ASCII.GetBytes(id).CopyTo(chunk, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(4), (uint)body.Length);
            body.CopyTo(chunk, 8);
            return chunk;
        }
        byte[] body = [.. "WAVE"u8.ToArray(), .. Chunk("fmt ", fmt), .. Chunk("data", data)];
        return Chunk("RIFF", body);
    }

    /// <summary>A 1 x 1 PNG (a cover).</summary>
    public static byte[] Png() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
}
