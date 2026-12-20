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

    /// <summary>An AIFF of a COMM chunk and a short silent SSND chunk (16-bit mono, 8 kHz), without tags.</summary>
    public static byte[] Aiff()
    {
        const int frames = 800;
        var comm = new byte[18];
        BinaryPrimitives.WriteInt16BigEndian(comm.AsSpan(0), 1); // channels
        BinaryPrimitives.WriteUInt32BigEndian(comm.AsSpan(2), frames);
        BinaryPrimitives.WriteInt16BigEndian(comm.AsSpan(6), 16);
        // 8000 as an 80-bit extended number: exponent 16383 + 12, mantissa 8000 << 51
        BinaryPrimitives.WriteUInt16BigEndian(comm.AsSpan(8), 16383 + 12);
        BinaryPrimitives.WriteUInt64BigEndian(comm.AsSpan(10), 8000UL << 51);
        var ssnd = new byte[8 + frames * 2]; // offset, block size, the samples
        static byte[] Chunk(string id, byte[] body)
        {
            var chunk = new byte[8 + body.Length + (body.Length & 1)];
            Encoding.ASCII.GetBytes(id).CopyTo(chunk, 0);
            BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(4), (uint)body.Length);
            body.CopyTo(chunk, 8);
            return chunk;
        }
        return Chunk("FORM", [.. "AIFF"u8.ToArray(), .. Chunk("COMM", comm), .. Chunk("SSND", ssnd)]);
    }

    /// <summary>An Ogg Vorbis file: its three header packets (the setup one made up) and one page of audio.</summary>
    public static byte[] OggVorbis()
    {
        var id = new List<byte> { 1 };
        id.AddRange("vorbis"u8.ToArray());
        id.AddRange(BitConverter.GetBytes(0)); // version
        id.Add(1); // channels
        id.AddRange(BitConverter.GetBytes(8000));
        id.AddRange(BitConverter.GetBytes(0));
        id.AddRange(BitConverter.GetBytes(16000));
        id.AddRange(BitConverter.GetBytes(0));
        id.Add(0xB8); // block sizes 256 / 2048
        id.Add(1); // framing
        byte[] setup = [5, .. "vorbis"u8.ToArray(), 0, 0, 0, 0, 1];
        return Ogg([[.. id], [3, .. "vorbis"u8.ToArray(), .. EmptyComments(), 1], setup], [0, 0, 0], 8000);
    }

    /// <summary>An Ogg Opus file: OpusHead, OpusTags and one page of audio.</summary>
    public static byte[] Opus()
    {
        var head = new List<byte>();
        head.AddRange("OpusHead"u8.ToArray());
        head.Add(1); // version
        head.Add(1); // channels
        head.AddRange(BitConverter.GetBytes((ushort)312)); // pre-skip
        head.AddRange(BitConverter.GetBytes(48000));
        head.AddRange(BitConverter.GetBytes((short)0));
        head.Add(0); // mapping family
        return Ogg([[.. head], [.. "OpusTags"u8.ToArray(), .. EmptyComments()]], [0, 0], 48000 + 312);
    }

    private static byte[] EmptyComments()
    {
        var vendor = "test"u8.ToArray();
        return [.. BitConverter.GetBytes(vendor.Length), .. vendor, .. BitConverter.GetBytes(0)];
    }

    /// <summary>Ogg pages: each header packet on a page of its own, then one page of a small audio packet.</summary>
    private static byte[] Ogg(byte[][] headers, long[] granules, long lastGranule)
    {
        var file = new List<byte>();
        var sequence = 0;
        for (var i = 0; i < headers.Length; i++)
        {
            file.AddRange(OggPage(headers[i], i == 0 ? 2 : 0, granules[i], sequence++, last: false));
        }
        file.AddRange(OggPage([0xFC, 0xFF, 0xFE], 0, lastGranule, sequence, last: true));
        return [.. file];
    }

    private static byte[] OggPage(byte[] packet, int flags, long granule, int sequence, bool last)
    {
        var lacing = new List<byte>();
        var left = packet.Length;
        while (left >= 255)
        {
            lacing.Add(255);
            left -= 255;
        }
        lacing.Add((byte)left);
        var page = new List<byte>();
        page.AddRange("OggS"u8.ToArray());
        page.Add(0);
        page.Add((byte)(flags | (last ? 4 : 0)));
        page.AddRange(BitConverter.GetBytes(granule));
        page.AddRange(BitConverter.GetBytes(0x1234)); // serial
        page.AddRange(BitConverter.GetBytes(sequence));
        page.AddRange(BitConverter.GetBytes(0)); // the CRC, set below
        page.Add((byte)lacing.Count);
        page.AddRange(lacing);
        page.AddRange(packet);
        var bytes = page.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(22), OggCrc(bytes));
        return bytes;
    }

    private static uint OggCrc(byte[] data)
    {
        uint crc = 0;
        foreach (var b in data)
        {
            crc ^= (uint)b << 24;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04C11DB7 : crc << 1;
            }
        }
        return crc;
    }

    /// <summary>A WavPack file: one block header (16-bit mono, 44.1 kHz, 1,000 samples) without audio, without tags.</summary>
    public static byte[] WavPack()
    {
        var block = new byte[32];
        "wvpk"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 24); // the block's size after these 8 bytes
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), 0x410); // version
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(12), 1000); // total samples
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(16), 0); // block index
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(20), 1000); // block samples
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(24), 1u | 4u | (9u << 23)); // 2 bytes a sample, mono, 44.1 kHz
        return block;
    }

    /// <summary>A Monkey's Audio file: the descriptor and header of version 3.99 (16-bit mono, 44.1 kHz), without audio or tags.</summary>
    public static byte[] MonkeysAudio()
    {
        var file = new byte[52 + 24];
        "MAC "u8.CopyTo(file);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), 3990);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), 52); // descriptor bytes
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), 24); // header bytes
        var header = file.AsSpan(52);
        BinaryPrimitives.WriteUInt16LittleEndian(header, 2000); // compression level
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], 73728); // blocks a frame
        BinaryPrimitives.WriteUInt32LittleEndian(header[8..], 1000); // blocks of the last frame
        BinaryPrimitives.WriteUInt32LittleEndian(header[12..], 1); // frames
        BinaryPrimitives.WriteUInt16LittleEndian(header[16..], 16); // bits a sample
        BinaryPrimitives.WriteUInt16LittleEndian(header[18..], 1); // channels
        BinaryPrimitives.WriteUInt32LittleEndian(header[20..], 44100);
        return file;
    }

    /// <summary>A Windows Media Audio (ASF) file: a header object with a header extension and an empty data object, without tags.</summary>
    public static byte[] Wma()
    {
        static byte[] Object(string guid, byte[] body) =>
            [.. new Guid(guid).ToByteArray(), .. BitConverter.GetBytes((ulong)(24 + body.Length)), .. body];
        var extension = Object("5FBF03B5-A92E-11CF-8EE3-00C00C205365",
            [.. new Guid("ABD3D211-A9BA-11CF-8EE6-00C00C205365").ToByteArray(), .. BitConverter.GetBytes((ushort)6), .. BitConverter.GetBytes(0)]);
        var header = Object("75B22630-668E-11CF-A6D9-00AA0062CE6C", [.. BitConverter.GetBytes(1), 1, 2, .. extension]);
        var data = Object("75B22636-668E-11CF-A6D9-00AA0062CE6C", [.. Guid.Empty.ToByteArray(), .. BitConverter.GetBytes(0UL), 1, 1]);
        return [.. header, .. data];
    }

    /// <summary>An AAC .m4a made by macOS's afconvert from <see cref="Wav"/>; null where afconvert is not there.</summary>
    public static byte[]? M4a()
    {
        if (!File.Exists("/usr/bin/afconvert"))
        {
            return null;
        }
        var folder = Directory.CreateTempSubdirectory("nc-m4a-").FullName;
        try
        {
            var wav = Path.Combine(folder, "a.wav");
            var m4a = Path.Combine(folder, "a.m4a");
            File.WriteAllBytes(wav, Wav());
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/afconvert", ["-f", "m4af", "-d", "aac", wav, m4a])
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            })!;
            process.WaitForExit(20_000);
            return process.ExitCode == 0 && File.Exists(m4a) ? File.ReadAllBytes(m4a) : null;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>A 1 x 1 PNG (a cover).</summary>
    public static byte[] Png() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
}
