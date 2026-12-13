using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote.Link;

/// <summary>
/// A computer asking to connect: its name, certificate fingerprint and the pairing code both screens show.
/// <paramref name="Cancelled"/> is raised when the question is over without this user (the other computer refused or
/// went away): its dialog is closed.
/// </summary>
public sealed record LinkApprovalRequest(string Name, string Fingerprint, string Code, IPEndPoint From, CancellationToken Cancelled = default);

/// <summary>What the sharing side needs: its identity and name, the shared folders, who may connect.</summary>
public sealed class LinkServerOptions
{
    public required X509Certificate2 Identity { get; init; }

    public required string Name { get; init; }

    /// <summary>TCP port (0: any free one, for tests).</summary>
    public int Port { get; init; } = AppSettings.DefaultLinkPort;

    /// <summary>Only the loopback address (tests).</summary>
    public bool LoopbackOnly { get; init; }

    /// <summary>The shared folders, read again for every request (a change in the settings applies at once).</summary>
    public required Func<IReadOnlyList<LinkShare>> Shares { get; init; }

    /// <summary>Whether a fingerprint was allowed before (no question then).</summary>
    public required Func<string, bool> IsTrusted { get; init; }

    /// <summary>
    /// Asks this computer's user about an unknown computer (true: allowed). With <see cref="Remember"/> set, remembering it
    /// is that callback's part, called only when the other computer's user accepted the code too.
    /// </summary>
    public required Func<LinkApprovalRequest, Task<bool>> Approve { get; init; }

    /// <summary>Stores an allowed computer, after both users accepted the code (without it, <see cref="Approve"/> does).</summary>
    public Action<LinkApprovalRequest>? Remember { get; init; }

    /// <summary>How long the users may take to compare the code (the question to this user and the other computer's answer).</summary>
    public TimeSpan ApprovalTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>The local file system the shares are on.</summary>
    public required IFileSystemProvider Local { get; init; }

    /// <summary>A line for the program log.</summary>
    public Action<string>? Log { get; init; }
}

/// <summary>
/// The sharing side of PC link: a TLS server on a TCP port that offers the shared folders of the settings to other
/// NextCommanders. Paths of the other side are "/share/rest"; nothing outside a shared folder is reachable ("..", other
/// roots and links out are refused), read-only shares refuse changes. One task per connection.
/// </summary>
public sealed class LinkServer : IDisposable
{
    private readonly LinkServerOptions _options;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _approvals = new(1, 1);
    private readonly string _fingerprint;
    private int _connections;
    private readonly Dictionary<IPAddress, (int Connections, int Pairings)> _perAddress = [];

    public LinkServer(LinkServerOptions options)
    {
        _options = options;
        _fingerprint = LinkProtocol.Fingerprint(options.Identity);
        if (options.LoopbackOnly)
        {
            _listener = new TcpListener(IPAddress.Loopback, options.Port);
        }
        else
        {
            _listener = new TcpListener(IPAddress.IPv6Any, options.Port);
            _listener.Server.DualMode = true; // IPv4 (169.254.x.x on a direct cable) and IPv6 (fe80::)
        }
    }

    /// <summary>The port the server listens on.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Computers connected now (connections, several per computer).</summary>
    public int Connections => Volatile.Read(ref _connections);

    /// <summary>Starts listening; an <see cref="IOException"/> when the port is in use.</summary>
    public void Start()
    {
        try
        {
            _listener.Start();
        }
        catch (SocketException ex)
        {
            throw new IOException($"PC link: port {_options.Port} cannot be opened ({ex.Message}).", ex);
        }
        _ = Task.Run(AcceptLoopAsync);
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient tcp;
            try
            {
                tcp = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            if (Connections >= MaxConnections)
            {
                // a computer opening connections without end is not served (memory audit, 4 December 2026)
                _options.Log?.Invoke($"PC link: a connection from {tcp.Client.RemoteEndPoint} was refused ({MaxConnections} are open).");
                tcp.Dispose();
                continue;
            }
            var address = AddressOf(tcp);
            if (!TryTake(address, pairing: false))
            {
                _options.Log?.Invoke($"PC link: a connection from {address} was refused ({MaxConnectionsPerAddress} are open from it).");
                tcp.Dispose();
                continue;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await ServeAsync(tcp).ConfigureAwait(false);
                }
                finally
                {
                    Release(address, pairing: false);
                }
            });
        }
    }

    private static IPAddress AddressOf(TcpClient tcp) =>
        tcp.Client.RemoteEndPoint is IPEndPoint { Address: var a } ? (a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a) : IPAddress.None;

    /// <summary>One computer may hold this many connections: the others' share of <see cref="MaxConnections"/> stays free.</summary>
    internal const int MaxConnectionsPerAddress = 16;

    /// <summary>Questions to the user about one computer at once (a computer asking again and again is not asked again).</summary>
    internal const int MaxPairingsPerAddress = 2;

    private bool TryTake(IPAddress address, bool pairing)
    {
        lock (_perAddress)
        {
            var (connections, pairings) = _perAddress.GetValueOrDefault(address);
            if (pairing ? pairings >= MaxPairingsPerAddress : connections >= MaxConnectionsPerAddress)
            {
                return false;
            }
            _perAddress[address] = pairing ? (connections, pairings + 1) : (connections + 1, pairings);
            return true;
        }
    }

    private void Release(IPAddress address, bool pairing)
    {
        lock (_perAddress)
        {
            var (connections, pairings) = _perAddress.GetValueOrDefault(address);
            var next = pairing ? (connections, Math.Max(0, pairings - 1)) : (Math.Max(0, connections - 1), pairings);
            if (next == (0, 0))
            {
                _perAddress.Remove(address);
            }
            else
            {
                _perAddress[address] = next;
            }
        }
    }

    /// <summary>The most connections served at once (a client uses a few; each holds a TLS stream and buffers).</summary>
    internal const int MaxConnections = 64;

    /// <summary>The longest hello: a name and a version (an unpaired computer could send 64 MB before).</summary>
    internal const int MaxHello = 64 * 1024;

    private async Task ServeAsync(TcpClient tcp)
    {
        Interlocked.Increment(ref _connections);
        var from = tcp.Client.RemoteEndPoint as IPEndPoint ?? new IPEndPoint(IPAddress.None, 0);
        try
        {
            using (tcp)
            {
                tcp.NoDelay = true;
                X509Certificate? clientCertificate = null;
                await using var ssl = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
                using (var handshake = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
                {
                    handshake.CancelAfter(TimeSpan.FromSeconds(20));
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _options.Identity,
                        ClientCertificateRequired = true,
                        // self-signed on both sides: the fingerprint and the pairing code decide (in HelloAsync)
                        RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                        {
                            clientCertificate = certificate;
                            return certificate is not null;
                        },
                    }, handshake.Token).ConfigureAwait(false);
                }
                if (clientCertificate is null || !await HelloAsync(ssl, LinkProtocol.Fingerprint(clientCertificate), from).ConfigureAwait(false))
                {
                    return;
                }
                await RequestLoopAsync(ssl).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or InvalidDataException or AuthenticationException
            or OperationCanceledException or ObjectDisposedException or SocketException or System.Text.Json.JsonException)
        {
            // the other side went away or spoke something else
            _options.Log?.Invoke($"PC link: connection from {from} ended: {ex.Message}");
        }
        finally
        {
            Interlocked.Decrement(ref _connections);
        }
    }

    /// <summary>The client's hello: a known computer goes on at once, an unknown one after this computer's user allowed it.</summary>
    private async Task<bool> HelloAsync(SslStream ssl, string clientFingerprint, IPEndPoint from)
    {
        JsonObject hello;
        using (var wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            wait.CancelAfter(TimeSpan.FromSeconds(20)); // a connection that says nothing is not kept
            hello = await LinkProtocol.ReadJsonAsync(ssl, wait.Token, MaxHello).ConfigureAwait(false);
        }
        var name = Text(hello, "name") is { } n && LinkProtocol.DisplayName(n) is { Length: > 0 } shown ? shown : from.Address.ToString();
        if (Text(hello, "op") != "hello")
        {
            return false;
        }
        if (!(hello["version"] is JsonValue v && v.TryGetValue<int>(out var version) && version == LinkProtocol.Version))
        {
            await LinkProtocol.WriteJsonAsync(ssl, LinkProtocol.Error(new NotSupportedException(
                $"PC link: {_options.Name} and this computer run different versions of NextCommander; update the older one.")), _stop.Token).ConfigureAwait(false);
            return false;
        }
        // a client that does not know this server's certificate yet asks to pair too: both users compare the code
        if ((hello["pair"] is JsonValue p && p.TryGetValue<bool>(out var pair) && pair) || !_options.IsTrusted(clientFingerprint))
        {
            if (!await PairAsync(ssl, hello, name, clientFingerprint, from).ConfigureAwait(false))
            {
                return false;
            }
        }
        _options.Log?.Invoke($"PC link: {name} ({from}) connected.");
        var ok = LinkProtocol.Ok();
        ok["name"] = _options.Name;
        ok["version"] = LinkProtocol.Version;
        await LinkProtocol.WriteJsonAsync(ssl, ok, _stop.Token).ConfigureAwait(false);
        return true;
    }

    private static string? Text(JsonObject json, string key) => json[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The refused pairings of the last minutes (the time of each): too many and no more are tried for a while.</summary>
    private readonly Queue<DateTime> _failedPairings = new();

    /// <summary>The failed pairings allowed within <see cref="PairingWindow"/> before new ones are refused at once.</summary>
    internal const int MaxFailedPairings = 5;

    internal static readonly TimeSpan PairingWindow = TimeSpan.FromMinutes(10);

    private bool PairingBlocked()
    {
        lock (_failedPairings)
        {
            while (_failedPairings.Count > 0 && DateTime.UtcNow - _failedPairings.Peek() > PairingWindow)
            {
                _failedPairings.Dequeue();
            }
            return _failedPairings.Count >= MaxFailedPairings;
        }
    }

    private void PairingFailed()
    {
        lock (_failedPairings)
        {
            _failedPairings.Enqueue(DateTime.UtcNow);
        }
    }

    /// <summary>
    /// A computer that is not known (or asks to be checked again): it commits to its random number, this side answers with
    /// its own, then the client shows its number; both users compare the code made from both. Allowed only when this
    /// user and the client's user accepted it; then the computer is remembered and the final answer goes out.
    /// </summary>
    private async Task<bool> PairAsync(SslStream ssl, JsonObject hello, string name, string clientFingerprint, IPEndPoint from)
    {
        var commitment = Text(hello, "commit");
        if (commitment is not { Length: 64 } || PairingBlocked())
        {
            _options.Log?.Invoke($"PC link: {name} ({from}) was refused: {(commitment is null ? "no commitment" : "too many failed pairings")}.");
            await RefuseAsync(ssl).ConfigureAwait(false);
            return false;
        }
        var address = from.Address.IsIPv4MappedToIPv6 ? from.Address.MapToIPv4() : from.Address;
        if (!TryTake(address, pairing: true))
        {
            _options.Log?.Invoke($"PC link: {name} ({from}) was refused: it is already being asked about.");
            await RefuseAsync(ssl).ConfigureAwait(false);
            return false;
        }
        try
        {
            return await PairCheckedAsync(ssl, name, clientFingerprint, from, commitment).ConfigureAwait(false);
        }
        finally
        {
            Release(address, pairing: true);
        }
    }

    private async Task<bool> PairCheckedAsync(SslStream ssl, string name, string clientFingerprint, IPEndPoint from, string commitment)
    {
        var serverNonce = LinkProtocol.NewNonce();
        await LinkProtocol.WriteJsonAsync(ssl, new JsonObject { ["pair"] = true, ["nonce"] = Convert.ToHexString(serverNonce) }, _stop.Token).ConfigureAwait(false);
        byte[]? clientNonce;
        using (var wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            wait.CancelAfter(TimeSpan.FromSeconds(20));
            var reveal = await LinkProtocol.ReadJsonAsync(ssl, wait.Token, MaxHello).ConfigureAwait(false);
            clientNonce = Text(reveal, "op") == "reveal" ? LinkProtocol.ParseNonce(Text(reveal, "nonce")) : null;
        }
        if (clientNonce is null || !LinkProtocol.MatchesCommitment(commitment, clientNonce))
        {
            PairingFailed();
            _options.Log?.Invoke($"PC link: {name} ({from}) did not keep to its commitment.");
            await RefuseAsync(ssl).ConfigureAwait(false);
            return false;
        }
        using var questionOver = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var request = new LinkApprovalRequest(name, clientFingerprint, LinkProtocol.PairingCode(clientFingerprint, _fingerprint, clientNonce, serverNonce), from, questionOver.Token);
        // this user and the client's user decide at the same time; the first no ends it
        var thisUser = AskThisUserAsync(request);
        var otherUser = ReadConfirmAsync(ssl);
        var first = await Task.WhenAny(thisUser, otherUser).ConfigureAwait(false);
        var allowed = await first.ConfigureAwait(false) && await (first == thisUser ? otherUser : thisUser).ConfigureAwait(false);
        if (!allowed)
        {
            await questionOver.CancelAsync().ConfigureAwait(false); // this user's dialog closes when the other computer said no or left
            PairingFailed();
            _options.Log?.Invoke($"PC link: {name} ({from}) was not allowed.");
            _ = thisUser.ContinueWith(static _ => { }, TaskScheduler.Default); // the question may still be open; its answer is not used
            await RefuseAsync(ssl).ConfigureAwait(false);
            // the client's word is still on its way: closing before it is read would reset the connection and the refusal
            // above could be lost on the way
            try
            {
                await otherUser.WaitAsync(TimeSpan.FromSeconds(3), _stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                // it did not come: the connection is closed anyway
            }
            return false;
        }
        _options.Remember?.Invoke(request);
        return true;
    }

    private Task RefuseAsync(SslStream ssl) =>
        LinkProtocol.WriteJsonAsync(ssl, LinkProtocol.Error(new UnauthorizedAccessException($"{_options.Name} did not allow this computer to connect.")), _stop.Token);

    /// <summary>The question to this computer's user, one at a time; false for a refusal, an error or no answer in time.</summary>
    private async Task<bool> AskThisUserAsync(LinkApprovalRequest request)
    {
        try
        {
            await _approvals.WaitAsync(_options.ApprovalTimeout, request.Cancelled).ConfigureAwait(false); // one question at a time
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return false;
        }
        try
        {
            return await _options.Approve(request).WaitAsync(_options.ApprovalTimeout, request.Cancelled).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _options.Log?.Invoke($"PC link: the question about {request.Name} ended: {ex.Message}");
            return false;
        }
        finally
        {
            _approvals.Release();
        }
    }

    /// <summary>The client's word on the code: true when its user accepted it; false for a refusal, a closed connection or silence.</summary>
    private async Task<bool> ReadConfirmAsync(SslStream ssl)
    {
        try
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            wait.CancelAfter(_options.ApprovalTimeout);
            var confirm = await LinkProtocol.ReadJsonAsync(ssl, wait.Token, MaxHello).ConfigureAwait(false);
            return Text(confirm, "op") == "confirm" && confirm["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var accepted) && accepted;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or System.Text.Json.JsonException or ObjectDisposedException)
        {
            return false;
        }
    }

    private async Task RequestLoopAsync(SslStream ssl)
    {
        var ct = _stop.Token;
        while (!ct.IsCancellationRequested)
        {
            JsonObject request;
            try
            {
                request = await LinkProtocol.ReadJsonAsync(ssl, ct).ConfigureAwait(false);
            }
            catch (EndOfStreamException)
            {
                return; // the other side closed the connection
            }
            var op = request["op"]?.GetValue<string>();
            var path = request["path"]?.GetValue<string>() ?? "/";
            switch (op)
            {
                case "read":
                    await ReadAsync(ssl, path, ct).ConfigureAwait(false);
                    continue;
                case "write":
                    await WriteAsync(ssl, path, request["overwrite"]?.GetValue<bool>() == true, request["m"]?.GetValue<long>(), ct).ConfigureAwait(false);
                    continue;
            }
            JsonObject answer;
            try
            {
                answer = op switch
                {
                    "list" => await ListAsync(path, ct).ConfigureAwait(false),
                    "stat" => await StatAsync(path, ct).ConfigureAwait(false),
                    "mkdir" => await MakeDirectoryAsync(path, ct).ConfigureAwait(false),
                    "delete" => await DeleteAsync(path, request["recursive"]?.GetValue<bool>() == true, ct).ConfigureAwait(false),
                    "move" => await MoveAsync(path, request["to"]?.GetValue<string>() ?? throw new IOException("No target."),
                        request["overwrite"]?.GetValue<bool>() == true, ct).ConfigureAwait(false),
                    "settimes" => await SetTimesAsync(path, request["c"]?.GetValue<long>(), request["m"]?.GetValue<long>(), ct).ConfigureAwait(false),
                    "space" => Space(path),
                    _ => throw new NotSupportedException($"PC link: unknown request '{op}'."),
                };
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                answer = LinkProtocol.Error(ex);
            }
            await LinkProtocol.WriteJsonAsync(ssl, answer, ct).ConfigureAwait(false);
        }
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException;

    // ---------------------------------------------------------------- paths

    /// <summary>A path of the other side: the share root ("/"), or a share and the local path inside it.</summary>
    private readonly record struct Target(LinkShare? Share, string? Local)
    {
        public bool IsRoot => Share is null;

        public bool IsShareRoot => Share is not null && Local is not null && string.Equals(Local, FullPath(Share.Path), PathComparison);
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string FullPath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Maps "/share/a/b" to the local path; anything that would leave the shared folder is refused as not found.</summary>
    private Target Resolve(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return new Target(null, null);
        }
        var share = _options.Shares().FirstOrDefault(s => string.Equals(s.Name, parts[0], StringComparison.OrdinalIgnoreCase) && s.Problem() is null)
            ?? throw new DirectoryNotFoundException($"No shared folder named {parts[0]}.");
        var root = FullPath(share.Path);
        foreach (var part in parts.Skip(1))
        {
            if (part is "." or ".." || part.IndexOfAny(['\\', ':', '\0']) >= 0)
            {
                throw new UnauthorizedAccessException($"Not allowed: {path}");
            }
        }
        var local = parts.Length == 1 ? root : FullPath(Path.Combine([root, .. parts.Skip(1)]));
        if (!IsInside(local, root) || LeadsOut(local, root))
        {
            throw new UnauthorizedAccessException($"Not allowed: {path}");
        }
        return new Target(share, local);
    }

    private static bool IsInside(string path, string root) =>
        string.Equals(path, root, PathComparison)
        || path.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, PathComparison);

    /// <summary>
    /// Whether a symbolic link or junction on the way from the shared folder to <paramref name="local"/> points outside
    /// the shared folder (a link inside it to elsewhere would open the rest of the disk).
    /// </summary>
    private static bool LeadsOut(string local, string root)
    {
        for (var path = local; path is not null && IsInside(path, root) && !string.Equals(path, root, PathComparison); path = Path.GetDirectoryName(path))
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (info.Exists && info.LinkTarget is not null)
            {
                var resolved = info.ResolveLinkTarget(returnFinalTarget: true)?.FullName;
                if (resolved is null || !IsInside(FullPath(resolved), root))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>A change in a share: refused for read-only shares and for the shared folder itself.</summary>
    private Target Writable(string path, bool allowShareRoot = false)
    {
        var target = Resolve(path);
        if (target.IsRoot || (target.IsShareRoot && !allowShareRoot))
        {
            throw new UnauthorizedAccessException("The shared folder itself cannot be changed.");
        }
        if (target.Share!.ReadOnly)
        {
            throw new UnauthorizedAccessException($"{target.Share.Name} is shared read-only.");
        }
        return target;
    }

    // ---------------------------------------------------------------- requests

    private async Task<JsonObject> ListAsync(string path, CancellationToken ct)
    {
        var target = Resolve(path);
        var entries = new JsonArray();
        if (target.IsRoot)
        {
            foreach (var share in _options.Shares().Where(s => s.Problem() is null && Directory.Exists(s.Path)))
            {
                entries.Add(LinkProtocol.ToJson(ShareEntry(share)));
            }
        }
        else
        {
            foreach (var entry in await _options.Local.ListAsync(VfsPath.Local(target.Local!), ct).ConfigureAwait(false))
            {
                entries.Add(LinkProtocol.ToJson(entry));
            }
        }
        var answer = LinkProtocol.Ok();
        answer["entries"] = entries;
        return answer;
    }

    private static VfsEntry ShareEntry(LinkShare share) => new()
    {
        Name = share.Name,
        Path = VfsPath.Local(share.Path),
        IsDirectory = true,
        LastWriteTime = Directory.GetLastWriteTime(share.Path),
        Attributes = share.ReadOnly ? EntryAttributes.ReadOnly : EntryAttributes.None,
    };

    private async Task<JsonObject> StatAsync(string path, CancellationToken ct)
    {
        var target = Resolve(path);
        var answer = LinkProtocol.Ok();
        if (target.IsRoot)
        {
            answer["entry"] = LinkProtocol.ToJson(new VfsEntry { Name = _options.Name, Path = VfsPath.Local("/"), IsDirectory = true });
        }
        else if (target.IsShareRoot)
        {
            answer["entry"] = Directory.Exists(target.Local) ? LinkProtocol.ToJson(ShareEntry(target.Share!)) : null;
        }
        else if (await _options.Local.GetEntryAsync(VfsPath.Local(target.Local!), ct).ConfigureAwait(false) is { } entry)
        {
            answer["entry"] = LinkProtocol.ToJson(entry);
        }
        return answer;
    }

    private async Task<JsonObject> MakeDirectoryAsync(string path, CancellationToken ct)
    {
        var target = Writable(path);
        await _options.Local.CreateDirectoryAsync(VfsPath.Local(target.Local!), ct).ConfigureAwait(false);
        return LinkProtocol.Ok();
    }

    private async Task<JsonObject> DeleteAsync(string path, bool recursive, CancellationToken ct)
    {
        var target = Writable(path);
        await _options.Local.DeleteAsync(VfsPath.Local(target.Local!), recursive, ct).ConfigureAwait(false);
        return LinkProtocol.Ok();
    }

    private async Task<JsonObject> MoveAsync(string path, string to, bool overwrite, CancellationToken ct)
    {
        var source = Writable(path);
        var target = Writable(to);
        await _options.Local.MoveAsync(VfsPath.Local(source.Local!), VfsPath.Local(target.Local!), overwrite, ct).ConfigureAwait(false);
        return LinkProtocol.Ok();
    }

    private async Task<JsonObject> SetTimesAsync(string path, long? created, long? modified, CancellationToken ct)
    {
        var target = Writable(path);
        await _options.Local.SetTimesAsync(VfsPath.Local(target.Local!), created is { } c ? LinkProtocol.FromTicks(c) : null,
            modified is { } m ? LinkProtocol.FromTicks(m) : null, ct).ConfigureAwait(false);
        return LinkProtocol.Ok();
    }

    private JsonObject Space(string path)
    {
        var target = Resolve(path);
        var answer = LinkProtocol.Ok();
        if (!target.IsRoot && Path.GetPathRoot(target.Local) is { Length: > 0 } root)
        {
            var drive = new DriveInfo(root);
            if (drive.IsReady)
            {
                answer["label"] = target.Share!.Name;
                answer["total"] = drive.TotalSize;
                answer["free"] = drive.AvailableFreeSpace;
            }
        }
        return answer;
    }

    /// <summary>A file to the other side: "ok" with its size, data frames, an empty frame (or an error frame half-way).</summary>
    private async Task ReadAsync(SslStream ssl, string path, CancellationToken ct)
    {
        Stream source;
        long size;
        try
        {
            var target = Resolve(path);
            if (target.IsRoot || target.IsShareRoot)
            {
                throw new UnauthorizedAccessException("A folder cannot be read as a file.");
            }
            var local = VfsPath.Local(target.Local!);
            size = (await _options.Local.GetEntryAsync(local, ct).ConfigureAwait(false))?.Size ?? -1;
            source = await _options.Local.OpenReadAsync(local, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            await LinkProtocol.WriteJsonAsync(ssl, LinkProtocol.Error(ex), ct).ConfigureAwait(false);
            return;
        }
        await using (source.ConfigureAwait(false))
        {
            var ok = LinkProtocol.Ok();
            ok["size"] = size;
            await LinkProtocol.WriteJsonAsync(ssl, ok, ct).ConfigureAwait(false);
            var buffer = new byte[LinkProtocol.ChunkSize];
            while (true)
            {
                int n;
                try
                {
                    n = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (IsFileError(ex))
                {
                    await LinkProtocol.WriteJsonAsync(ssl, LinkProtocol.Error(ex), ct).ConfigureAwait(false);
                    return;
                }
                await LinkProtocol.WriteDataAsync(ssl, buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                if (n == 0)
                {
                    return;
                }
            }
        }
    }

    /// <summary>A file from the other side: "ok" (or the error), its data frames, then the answer after it was written.</summary>
    private async Task WriteAsync(SslStream ssl, string path, bool overwrite, long? modified, CancellationToken ct)
    {
        Stream target;
        VfsPath local;
        try
        {
            local = VfsPath.Local(Writable(path).Local!);
            if (!overwrite && await _options.Local.GetEntryAsync(local, ct).ConfigureAwait(false) is not null)
            {
                throw new IOException($"Already exists: {local.Name}");
            }
            target = await _options.Local.OpenWriteAsync(local, overwrite, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            await LinkProtocol.WriteJsonAsync(ssl, LinkProtocol.Error(ex), ct).ConfigureAwait(false);
            return;
        }
        await LinkProtocol.WriteJsonAsync(ssl, LinkProtocol.Ok(), ct).ConfigureAwait(false);
        Exception? failure = null;
        var buffer = new byte[LinkProtocol.ChunkSize];
        await using (target.ConfigureAwait(false))
        {
            while (true)
            {
                var (kind, length) = await LinkProtocol.ReadHeaderAsync(ssl, ct).ConfigureAwait(false);
                if (kind != LinkProtocol.DataFrame)
                {
                    throw new InvalidDataException("PC link: data was expected.");
                }
                if (length == 0)
                {
                    break;
                }
                await ssl.ReadExactlyAsync(buffer.AsMemory(0, length), ct).ConfigureAwait(false);
                if (failure is null)
                {
                    try
                    {
                        await target.WriteAsync(buffer.AsMemory(0, length), ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (IsFileError(ex))
                    {
                        failure = ex; // the rest is read and dropped, so the connection stays in step
                    }
                }
            }
        }
        if (failure is null && modified is { } m)
        {
            try
            {
                await _options.Local.SetTimesAsync(local, null, LinkProtocol.FromTicks(m), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                // the contents arrived; a time that cannot be set is not worth an error
            }
        }
        await LinkProtocol.WriteJsonAsync(ssl, failure is null ? LinkProtocol.Ok() : LinkProtocol.Error(failure), ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
        _approvals.Dispose();
    }
}
