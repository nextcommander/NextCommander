using System.Net.Http.Headers;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NextCommander.Core.Net;

namespace NextCommander.App.Services.Maps;

/// <summary>
/// The map tiles of OpenStreetMap for the map of photos (user's request, 6 December 2026): asked for by the map while
/// it draws, loaded in the background (at most two downloads at a time, as the tile usage policy asks, with a
/// User-Agent naming the program), kept on disk for 30 days (<c>tiles/z/x/y.png</c> in the settings folder, at most
/// 300 MB) and the last 300 in memory. <see cref="TileArrived"/> tells the map to draw again.
/// </summary>
public sealed class MapTiles : IDisposable
{
    /// <summary>The address of a tile.</summary>
    public const string UrlPattern = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    /// <summary>Shown on the map, as the tiles' license asks.</summary>
    public const string Attribution = "© OpenStreetMap contributors";

    private const int MemoryTiles = 300;
    private static readonly TimeSpan s_maxAge = TimeSpan.FromDays(30);
    private static readonly TimeSpan s_retryAfter = TimeSpan.FromSeconds(30);
    private const long DiskLimit = 300L * 1024 * 1024;

    private static HttpClient? s_client;
    private static int s_clientProxyVersion;

    private readonly string? _folder;
    private readonly Dictionary<(int Z, int X, int Y), LinkedListNode<((int Z, int X, int Y) Key, Bitmap Bitmap)>> _memory = [];
    private readonly LinkedList<((int Z, int X, int Y) Key, Bitmap Bitmap)> _order = new();
    private readonly HashSet<(int Z, int X, int Y)> _loading = [];
    private readonly Dictionary<(int Z, int X, int Y), DateTime> _failed = [];
    private readonly SemaphoreSlim _downloads = new(2);
    private readonly CancellationTokenSource _cts = new();

    public MapTiles(string? cacheFolder)
    {
        _folder = cacheFolder;
        if (_folder is not null)
        {
            _ = Task.Run(Prune);
        }
    }

    /// <summary>Tests: tiles from here instead of the network (z, x, y → PNG bytes).</summary>
    public static Func<int, int, int, CancellationToken, Task<byte[]>>? FetchOverride { get; set; }

    /// <summary>A tile came (on the UI thread).</summary>
    public event EventHandler? TileArrived;

    /// <summary>How many tiles were downloaded (tests).</summary>
    public int Downloads { get; private set; }

    /// <summary>The tile if it is at hand; else null, and it is loaded (call on the UI thread).</summary>
    public Bitmap? Get(int z, int x, int y)
    {
        var key = (z, x, y);
        if (_memory.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value.Bitmap;
        }
        if (_cts.IsCancellationRequested || _loading.Contains(key) || (_failed.TryGetValue(key, out var failed) && DateTime.UtcNow - failed < s_retryAfter))
        {
            return null;
        }
        _loading.Add(key);
        _ = LoadAsync(key, _cts.Token);
        return null;
    }

    private async Task LoadAsync((int Z, int X, int Y) key, CancellationToken ct)
    {
        Bitmap? bitmap = null;
        try
        {
            var data = ReadDisk(key);
            if (data is null)
            {
                await _downloads.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    data = await FetchAsync(key, ct).ConfigureAwait(false);
                    Downloads++;
                }
                finally
                {
                    _downloads.Release();
                }
                WriteDisk(key, data);
            }
            bitmap = await Task.Run(() => new Bitmap(new MemoryStream(data)), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            // no tile (offline, refused, a broken file): tried again later
        }
        var loaded = bitmap;
        Dispatcher.UIThread.Post(() =>
        {
            _loading.Remove(key);
            if (loaded is null)
            {
                _failed[key] = DateTime.UtcNow;
                return;
            }
            if (_cts.IsCancellationRequested)
            {
                loaded.Dispose();
                return;
            }
            _memory[key] = _order.AddFirst((key, loaded));
            while (_order.Count > MemoryTiles && _order.Last is { } last)
            {
                _order.RemoveLast();
                _memory.Remove(last.Value.Key);
                last.Value.Bitmap.Dispose();
            }
            TileArrived?.Invoke(this, EventArgs.Empty);
        });
    }

    private static async Task<byte[]> FetchAsync((int Z, int X, int Y) key, CancellationToken ct)
    {
        if (FetchOverride is { } fetch)
        {
            return await fetch(key.Z, key.X, key.Y, ct).ConfigureAwait(false);
        }
        var address = UrlPattern.Replace("{z}", key.Z.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{x}", key.X.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{y}", key.Y.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        using var response = await Client().GetAsync(new Uri(address), ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The client with the program's proxy (made again when it changes) and a User-Agent naming the program.</summary>
    private static HttpClient Client()
    {
        if (s_client is null || s_clientProxyVersion != WebProxyConfig.Version)
        {
            s_clientProxyVersion = WebProxyConfig.Version;
            var client = new HttpClient(WebProxyConfig.CreateHandler()) { Timeout = TimeSpan.FromSeconds(20) };
            var version = typeof(MapTiles).Assembly.GetName().Version?.ToString(3) ?? "1.0";
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NextCommander", version));
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(+https://nextcommander.github.io/NextCommander/)"));
            s_client = client;
        }
        return s_client;
    }

    private string? PathOf((int Z, int X, int Y) key) => _folder is null ? null
        : Path.Combine(_folder, key.Z.ToString(System.Globalization.CultureInfo.InvariantCulture),
            key.X.ToString(System.Globalization.CultureInfo.InvariantCulture), key.Y.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".png");

    private byte[]? ReadDisk((int Z, int X, int Y) key)
    {
        if (PathOf(key) is not { } path || !File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > s_maxAge)
        {
            return null;
        }
        return File.ReadAllBytes(path);
    }

    private void WriteDisk((int Z, int X, int Y) key, byte[] data)
    {
        if (PathOf(key) is not { } path)
        {
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // kept in memory only
        }
    }

    /// <summary>Tiles older than 30 days are deleted, then the oldest until the folder is under 300 MB.</summary>
    private void Prune()
    {
        try
        {
            if (_folder is null || !Directory.Exists(_folder))
            {
                return;
            }
            var files = new DirectoryInfo(_folder).EnumerateFiles("*.png", SearchOption.AllDirectories).ToList();
            var now = DateTime.UtcNow;
            var kept = new List<FileInfo>();
            foreach (var file in files)
            {
                if (now - file.LastWriteTimeUtc > s_maxAge)
                {
                    file.Delete();
                }
                else
                {
                    kept.Add(file);
                }
            }
            var total = kept.Sum(f => f.Length);
            foreach (var file in kept.OrderBy(f => f.LastWriteTimeUtc))
            {
                if (total <= DiskLimit)
                {
                    break;
                }
                total -= file.Length;
                file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // pruned at the next map
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var (_, bitmap) in _order)
        {
            bitmap.Dispose();
        }
        _order.Clear();
        _memory.Clear();
    }
}
