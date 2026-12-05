using System.Text;
using NextCommander.Core.Ai;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Search;

/// <summary>A file found by meaning: how close it is (cosine, 1 = the same meaning), and the part that came closest.</summary>
public sealed record SemanticHit(VfsEntry Entry, double Score, int Line, string Preview);

/// <summary>
/// The search by meaning (user's request, 5 December 2026): files are cut into parts of about <see cref="ChunkLength"/>
/// characters at line ends, each part becomes a vector (<see cref="IEmbeddingClient"/>), and a question is answered by the
/// files whose parts come closest to it. The vectors are kept per file (path, size, last change) in one file of the
/// settings folder for one model, at most <see cref="MaxChunks"/> parts (the least recently used files go first), so a
/// folder is read and sent once and a search after it only sends the question.
/// </summary>
public sealed class SemanticIndex
{
    public const int ChunkLength = 1200;

    /// <summary>At most this many parts of one file (its start).</summary>
    public const int MaxChunksPerFile = 12;

    /// <summary>The bound of the index: about 30,000 × 768 floats (~90 MB on disk at most).</summary>
    public const int MaxChunks = 30_000;

    /// <summary>Texts sent in one request.</summary>
    public const int Batch = 16;

    private const string Magic = "NCSI1";

    private readonly Dictionary<string, FileVectors> _files = new(StringComparer.Ordinal);

    public SemanticIndex(string model) => Model = model;

    /// <summary>The service and model the vectors come from (another model's vectors cannot be compared).</summary>
    public string Model { get; }

    public int FileCount => _files.Count;

    public int ChunkCount => _files.Values.Sum(f => f.Chunks.Count);

    /// <summary>A file's parts: the line it starts at, its first words and its vector (unit length).</summary>
    public sealed record Chunk(int Line, string Preview, float[] Vector);

    private sealed class FileVectors(long ticks, long size, List<Chunk> chunks)
    {
        public long Ticks { get; } = ticks;
        public long Size { get; } = size;
        public List<Chunk> Chunks { get; } = chunks;
        public long Used { get; set; }
    }

    /// <summary>The parts of a text: about <see cref="ChunkLength"/> characters each, cut at line ends, blank lines dropped.</summary>
    public static List<(int Line, string Text)> Split(string text)
    {
        var chunks = new List<(int, string)>();
        var current = new StringBuilder();
        var start = 1;
        var line = 0;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            line++;
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }
            if (current.Length == 0)
            {
                start = line;
            }
            current.Append(trimmed.Length > ChunkLength ? trimmed[..ChunkLength] : trimmed).Append('\n');
            if (current.Length >= ChunkLength)
            {
                chunks.Add((start, current.ToString().TrimEnd()));
                current.Clear();
                if (chunks.Count >= MaxChunksPerFile)
                {
                    return chunks;
                }
            }
        }
        if (current.Length > 0)
        {
            chunks.Add((start, current.ToString().TrimEnd()));
        }
        return chunks;
    }

    /// <summary>Whether a file has to be read (not in the index, or changed since).</summary>
    public bool NeedsReading(VfsEntry file) =>
        !_files.TryGetValue(file.Path.ToString(), out var known) || known.Ticks != file.LastWriteTime.ToUniversalTime().Ticks || known.Size != file.Size;

    /// <summary>Whether the index holds <see cref="MaxChunks"/> parts (the background indexing stops there).</summary>
    public bool IsFull => ChunkCount >= MaxChunks;

    /// <summary>
    /// The files closest in meaning to <paramref name="question"/>, best first. Files not in the index (or changed) are read
    /// with <paramref name="readText"/> (null: no text, left out) and their parts embedded, <see cref="Batch"/> at a time.
    /// </summary>
    public async Task<IReadOnlyList<SemanticHit>> SearchAsync(IReadOnlyList<VfsEntry> files, string question, IEmbeddingClient client,
        Func<VfsEntry, CancellationToken, Task<string?>> readText, IProgress<(int Done, int Total)>? progress, CancellationToken cancellationToken)
    {
        await AddAsync(files, client, readText, progress, cancellationToken).ConfigureAwait(false);
        var wanted = files.ToDictionary(f => f.Path.ToString(), StringComparer.Ordinal);
        return await RankAsync(question, client, key => wanted.GetValueOrDefault(key), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The files of the index closest in meaning to <paramref name="question"/>, nothing read (the background index):
    /// <paramref name="include"/> chooses by path, at most <paramref name="limit"/> hits.
    /// </summary>
    public Task<IReadOnlyList<SemanticHit>> SearchIndexedAsync(string question, IEmbeddingClient client, Func<VfsPath, bool> include, int limit, CancellationToken cancellationToken) =>
        RankAsync(question, client, key =>
        {
            var path = VfsPath.Parse(key);
            if (!include(path))
            {
                return null;
            }
            var file = _files[key];
            return new VfsEntry { Name = path.Name, Path = path, Size = file.Size, LastWriteTime = new DateTime(file.Ticks, DateTimeKind.Utc).ToLocalTime() };
        }, cancellationToken, limit);

    /// <summary>
    /// Reads and embeds the files that are not in the index or changed (<see cref="Batch"/> parts a request); the number of
    /// files read. A file's vectors are kept once all its parts are in.
    /// </summary>
    public async Task<int> AddAsync(IReadOnlyList<VfsEntry> files, IEmbeddingClient client, Func<VfsEntry, CancellationToken, Task<string?>> readText,
        IProgress<(int Done, int Total)>? progress, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow.Ticks;
        var pending = new List<(VfsEntry Entry, int Line, string Text)>();
        var done = 0;
        var read = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = file.Path.ToString();
            if (!NeedsReading(file))
            {
                _files[key].Used = now;
            }
            else if (await readText(file, cancellationToken).ConfigureAwait(false) is { Length: > 0 } text)
            {
                _files.Remove(key);
                pending.AddRange(Split(text).Select(c => (file, c.Line, c.Text)));
                read++;
            }
            else
            {
                _files.Remove(key);
            }
            progress?.Report((++done, files.Count));
        }
        var collected = new Dictionary<string, (VfsEntry Entry, List<Chunk> Chunks)>(StringComparer.Ordinal);
        for (var i = 0; i < pending.Count; i += Batch)
        {
            var batch = pending.Skip(i).Take(Batch).ToList();
            var vectors = await client.EmbedAsync([.. batch.Select(p => p.Text)], cancellationToken).ConfigureAwait(false);
            for (var j = 0; j < batch.Count; j++)
            {
                var (entry, line, text) = batch[j];
                var key = entry.Path.ToString();
                if (!collected.TryGetValue(key, out var item))
                {
                    item = (entry, []);
                    collected[key] = item;
                }
                item.Chunks.Add(new Chunk(line, Preview(text), Normalized(vectors[j])));
            }
            progress?.Report((files.Count, files.Count));
        }
        foreach (var (key, (entry, chunks)) in collected)
        {
            _files[key] = new FileVectors(entry.LastWriteTime.ToUniversalTime().Ticks, entry.Size, chunks) { Used = now };
        }
        Trim();
        return read;
    }

    /// <summary>Forgets the files <paramref name="gone"/> says are gone (deleted, or out of the indexed folders).</summary>
    public int Forget(Func<VfsPath, bool> gone)
    {
        var keys = _files.Keys.Where(k => gone(VfsPath.Parse(k))).ToList();
        foreach (var key in keys)
        {
            _files.Remove(key);
        }
        return keys.Count;
    }

    private async Task<IReadOnlyList<SemanticHit>> RankAsync(string question, IEmbeddingClient client, Func<string, VfsEntry?> entryOf,
        CancellationToken cancellationToken, int limit = int.MaxValue)
    {
        var query = Normalized((await client.EmbedAsync([question.Trim()], cancellationToken).ConfigureAwait(false))[0]);
        var hits = new List<SemanticHit>();
        foreach (var (key, vectors) in _files)
        {
            if (vectors.Chunks.Count == 0 || entryOf(key) is not { } entry)
            {
                continue;
            }
            var best = vectors.Chunks.Select(c => (Chunk: c, Score: Dot(c.Vector, query))).MaxBy(c => c.Score);
            hits.Add(new SemanticHit(entry, best.Score, best.Chunk.Line, best.Chunk.Preview));
        }
        return [.. hits.OrderByDescending(h => h.Score).Take(limit)];
    }

    private static string Preview(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > 200 ? line[..200] + "…" : line;
    }

    private static float[] Normalized(float[] vector)
    {
        double sum = 0;
        foreach (var v in vector)
        {
            sum += v * v;
        }
        var length = Math.Sqrt(sum);
        return length == 0 ? vector : [.. vector.Select(v => (float)(v / length))];
    }

    private static double Dot(float[] a, float[] b)
    {
        double sum = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            sum += a[i] * b[i];
        }
        return sum;
    }

    /// <summary>The least recently used files go until the index is within <see cref="MaxChunks"/>.</summary>
    private void Trim()
    {
        var total = ChunkCount;
        foreach (var (key, file) in _files.OrderBy(f => f.Value.Used).ToList())
        {
            if (total <= MaxChunks)
            {
                break;
            }
            _files.Remove(key);
            total -= file.Chunks.Count;
        }
    }

    /// <summary>The text of a file that is read for its meaning: at most this many characters (its start).</summary>
    public const int TextLength = 64 * 1024;

    /// <summary>A document (PDF, Office) larger than this is left out.</summary>
    private const long DocumentLimit = 30L << 20;

    private static readonly HashSet<string> s_textExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "txt", "md", "markdown", "rst", "org", "csv", "tsv", "json", "xml", "yaml", "yml", "ini", "cfg", "conf", "toml", "log", "nfo",
        "srt", "vtt", "html", "htm", "css", "sql", "cs", "js", "ts", "tsx", "jsx", "py", "sh", "ps1", "bat", "cmd", "java", "kt", "swift",
        "c", "cpp", "h", "hpp", "go", "rs", "rb", "php", "tex", "rtf", "eml", "ics", "vcf", "ipynb",
    };

    /// <summary>Whether <see cref="ReadTextAsync"/> reads files of this name (by the extension).</summary>
    public static bool CanRead(string name)
    {
        var extension = Path.GetExtension(name).TrimStart('.');
        return s_textExtensions.Contains(extension) || Compare.DocumentText.Supports(extension);
    }

    /// <summary>
    /// The text of a file for <see cref="SearchAsync"/>: text files by their extension (no NUL in the first 4 KB), PDF and
    /// Office documents through <see cref="Compare.DocumentText"/>; null when it has none or cannot be read.
    /// </summary>
    public static async Task<string?> ReadTextAsync(IFileSystemProvider provider, VfsEntry entry, CancellationToken cancellationToken)
    {
        if (entry.IsDirectory || entry.Size == 0)
        {
            return null;
        }
        var extension = Path.GetExtension(entry.Name).TrimStart('.');
        try
        {
            if (Compare.DocumentText.Supports(extension))
            {
                if (entry.Size > DocumentLimit)
                {
                    return null;
                }
                await using var document = await provider.OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false);
                var bytes = await Text.LimitedRead.ReadAllAsync(document, DocumentLimit, entry.Name, cancellationToken).ConfigureAwait(false);
                var text = string.Join('\n', Compare.DocumentText.Lines(extension, bytes));
                return text.Length > TextLength ? text[..TextLength] : text;
            }
            if (!s_textExtensions.Contains(extension))
            {
                return null;
            }
            await using var stream = await provider.OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false);
            var buffer = new byte[TextLength];
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            var sample = buffer.AsSpan(0, read);
            if (sample[..Math.Min(read, 4096)].Contains((byte)0))
            {
                return null;
            }
            var encoding = Text.EncodingDetector.Detect(sample, out var bom);
            return encoding.GetString(sample[bom..]).TrimEnd('\uFFFD');
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Forgets every vector.</summary>
    public void Clear() => _files.Clear();

    /// <summary>The index of a file for <paramref name="model"/>; an empty one when the file is missing, damaged or of another model.</summary>
    public static SemanticIndex Load(string path, string model)
    {
        var index = new SemanticIndex(model);
        if (!File.Exists(path))
        {
            return index;
        }
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (reader.ReadString() != Magic || reader.ReadString() != model)
            {
                return index;
            }
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var key = reader.ReadString();
                var ticks = reader.ReadInt64();
                var size = reader.ReadInt64();
                var used = reader.ReadInt64();
                var chunkCount = reader.ReadInt32();
                var chunks = new List<Chunk>(chunkCount);
                for (var c = 0; c < chunkCount; c++)
                {
                    var line = reader.ReadInt32();
                    var preview = reader.ReadString();
                    var length = reader.ReadInt32();
                    var vector = new float[length];
                    for (var v = 0; v < length; v++)
                    {
                        vector[v] = reader.ReadSingle();
                    }
                    chunks.Add(new Chunk(line, preview, vector));
                }
                index._files[key] = new FileVectors(ticks, size, chunks) { Used = used };
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or FormatException or UnauthorizedAccessException or OutOfMemoryException)
        {
            index._files.Clear(); // made again as files are searched
        }
        return index;
    }

    /// <summary>Writes the index (to a temporary file first, then over the old one).</summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var writer = new BinaryWriter(File.Create(temp), Encoding.UTF8))
        {
            writer.Write(Magic);
            writer.Write(Model);
            writer.Write(_files.Count);
            foreach (var (key, file) in _files)
            {
                writer.Write(key);
                writer.Write(file.Ticks);
                writer.Write(file.Size);
                writer.Write(file.Used);
                writer.Write(file.Chunks.Count);
                foreach (var chunk in file.Chunks)
                {
                    writer.Write(chunk.Line);
                    writer.Write(chunk.Preview);
                    writer.Write(chunk.Vector.Length);
                    foreach (var v in chunk.Vector)
                    {
                        writer.Write(v);
                    }
                }
            }
        }
        File.Move(temp, path, overwrite: true);
    }
}
