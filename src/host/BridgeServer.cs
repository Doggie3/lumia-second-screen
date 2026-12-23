using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace LumiaSecondScreen;

internal sealed class BridgeServer : IAsyncDisposable
{
    public const int DefaultPort = 47890;
    public const int InternalPort = 47892;
    private const string Boundary = "LumiaFrame";

    private sealed record HttpRequest(
        string Method, string Path, Dictionary<string, string> Query,
        Dictionary<string, string> Headers, byte[] Body, string RemoteAddress);

    private readonly string _token;
    private readonly FrameHub _hub;
    private readonly Func<CaptureSettings> _settingsProvider;
    private readonly Func<BridgeStatus> _statusProvider;
    private readonly Func<TouchEvent, bool> _touchHandler;
    private readonly Action<string>? _log;
    private readonly Action? _clientStateChanged;
    private readonly bool _useRelay;
    private readonly H264StreamService _h264Stream;
    private readonly ConcurrentDictionary<Task, byte> _clientTasks = new();
    private readonly ConcurrentQueue<long> _snapshotRequestTicks = new();
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);
    private TcpListener? _listener;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private Task? _discoveryTask;
    private int _activeClients;
    private long _lastFrameRequestTick;
    private long _snapshotRequests;
    private long _startedAtTicks;

    public BridgeServer(
        string token, FrameHub hub, Func<CaptureSettings> settingsProvider,
        Func<BridgeStatus> statusProvider, Func<TouchEvent, bool> touchHandler,
        Action<string>? log = null, Action? clientStateChanged = null, bool useRelay = false)
    {
        _token = token;
        _hub = hub;
        _settingsProvider = settingsProvider;
        _statusProvider = statusProvider;
        _touchHandler = touchHandler;
        _log = log;
        _clientStateChanged = clientStateChanged;
        _useRelay = useRelay;
        _h264Stream = new H264StreamService(settingsProvider, log);
    }

    public bool IsRunning => _cts is { IsCancellationRequested: false };
    public int Port => DefaultPort;
    public int ActiveClients => Math.Max(0, Volatile.Read(ref _activeClients));
    public double SnapshotRequestFps => SnapshotRequestRate();
    public int ViewerCount
    {
        get
        {
            int active = ActiveClients;
            if (active > 0) return active;
            return Environment.TickCount64 - Interlocked.Read(ref _lastFrameRequestTick) < 3000 ? 1 : 0;
        }
    }
    public bool? ClientLandscape { get; private set; }
    public DateTime? LastClientSeenUtc { get; private set; }
    public string? LastClientRemote { get; private set; }
    public TimeSpan Uptime => _startedAtTicks == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((Environment.TickCount64 - _startedAtTicks) / 1000.0);

    public void Start()
    {
        if (IsRunning) return;
        _startedAtTicks = Environment.TickCount64;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        int listenPort = _useRelay ? InternalPort : DefaultPort;
        IPAddress listenAddress = _useRelay ? IPAddress.Loopback : IPAddress.Any;
        var listener = new TcpListener(listenAddress, listenPort);
        try
        {
            listener.Server.ExclusiveAddressUse = true;
            listener.Start(64);
        }
        catch (Exception ex)
        {
            listener.Dispose();
            _cts.Dispose();
            _cts = null;
            throw new InvalidOperationException($"无法监听 TCP 端口 {listenPort}：{ex.Message}", ex);
        }
        _listener = listener;
        _acceptTask = AcceptLoopAsync(listener, token);
        if (!_useRelay) StartDiscovery(token);
    }

    private void StartDiscovery(CancellationToken cancellationToken)
    {
        try
        {
            var udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, DefaultPort + 1));
            udp.EnableBroadcast = true;
            _udp = udp;
            _discoveryTask = DiscoveryLoopAsync(udp, cancellationToken);
        }
        catch (Exception ex)
        {
            _log?.Invoke("自动发现端口不可用：" + ex.Message);
        }
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        if (cts is null) return;
        cts.Cancel();
        _listener?.Stop();
        _udp?.Dispose();
        _hub.CancelWaiters();
        try { if (_acceptTask is not null) await _acceptTask.ConfigureAwait(false); } catch { }
        try { if (_discoveryTask is not null) await _discoveryTask.ConfigureAwait(false); } catch { }
        var pending = _clientTasks.Keys.ToArray();
        if (pending.Length > 0)
        {
            try { await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        }
        cts.Dispose();
        _cts = null;
        _acceptTask = null;
        _discoveryTask = null;
        _startedAtTicks = 0;
        Volatile.Write(ref _activeClients, 0);
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _log?.Invoke("网络监听错误：" + ex.Message);
                await Task.Delay(200, CancellationToken.None).ConfigureAwait(false);
                continue;
            }

            var task = HandleClientSafelyAsync(client, cancellationToken);
            _clientTasks[task] = 0;
            _ = task.ContinueWith(t => _clientTasks.TryRemove(t, out _), TaskScheduler.Default);
        }
    }

    private async Task HandleClientSafelyAsync(TcpClient client, CancellationToken cancellationToken)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                HttpRequest? request;
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(10));
                    request = await ReadRequestAsync(stream, client.Client.RemoteEndPoint?.ToString() ?? "", timeout.Token)
                        .ConfigureAwait(false);
                }
                if (request is null) return;

                await DispatchAsync(request, stream, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                _log?.Invoke("请求处理失败：" + ex.Message);
            }
        }
    }

    private async Task DispatchAsync(HttpRequest request, NetworkStream stream, CancellationToken cancellationToken)
    {
        if (request.Method == "GET" && request.Path == "/health")
        {
            await WriteTextAsync(stream, 200, "text/plain; charset=utf-8", "ok", cancellationToken).ConfigureAwait(false);
            return;
        }
        if (request.Method == "GET" && request.Path == "/favicon.ico")
        {
            await WriteBytesAsync(stream, 204, "image/x-icon", [], cancellationToken).ConfigureAwait(false);
            return;
        }

        bool paired = request.Query.TryGetValue("k", out string? key)
            && string.Equals(key, _token, StringComparison.OrdinalIgnoreCase);
        if (!paired)
        {
            if (request.Path is "/" or "/index.html" && request.Method == "GET")
            {
                await WriteBytesAsync(stream, 403, "text/html; charset=utf-8", EmbeddedAssets.Get("denied.html"), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await WriteJsonAsync(stream, 403, new { ok = false, error = "pairingRequired" }, cancellationToken).ConfigureAwait(false);
            }
            return;
        }

        switch (request.Path)
        {
            case "/":
            case "/index.html":
                await WriteBytesAsync(stream, 200, "text/html; charset=utf-8", EmbeddedAssets.Get("index.html"), cancellationToken).ConfigureAwait(false);
                break;
            case "/stream":
                await ServeMjpegAsync(stream, cancellationToken).ConfigureAwait(false);
                break;
            case "/snapshot.jpg":
                await ServeSnapshotAsync(stream, cancellationToken).ConfigureAwait(false);
                break;
            case "/live.h264":
                await ServeH264Async(stream, cancellationToken).ConfigureAwait(false);
                break;
            case "/api/status":
                await WriteJsonAsync(stream, 200, BuildStatus(), cancellationToken).ConfigureAwait(false);
                break;
            case "/api/client":
                await HandleClientInfoAsync(request, stream, cancellationToken).ConfigureAwait(false);
                break;
            case "/touch":
                await HandleTouchAsync(request, stream, cancellationToken).ConfigureAwait(false);
                break;
            default:
                await WriteJsonAsync(stream, 404, new { ok = false, error = "notFound" }, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private BridgeStatus BuildStatus()
    {
        var status = _statusProvider();
        status.Port = DefaultPort;
        int viewers = ViewerCount;
        status.Clients = viewers;
        status.State = !IsRunning ? "stopped" : viewers > 0 ? "connected" : "waiting";
        status.UptimeSeconds = (long)Uptime.TotalSeconds;
        status.SnapshotRequests = Interlocked.Read(ref _snapshotRequests);
        status.SnapshotFps = SnapshotRequestRate();
        return status;
    }

    private double SnapshotRequestRate()
    {
        long now = Environment.TickCount64;
        var ticks = _snapshotRequestTicks.ToArray();
        int first = 0;
        while (first < ticks.Length && now - ticks[first] > 5000) first++;
        int count = ticks.Length - first;
        if (count < 2) return 0;
        long span = ticks[^1] - ticks[first];
        return span > 0 ? (count - 1) * 1000.0 / span : 0;
    }

    private async Task HandleClientInfoAsync(HttpRequest request, NetworkStream stream, CancellationToken cancellationToken)
    {
        string orientation = GetValue(request, "o");
        bool? parsed = orientation.ToLowerInvariant() switch
        {
            "landscape" or "l" or "1" => true,
            "portrait" or "p" or "0" => false,
            _ => null,
        };
        if (parsed is null)
        {
            await WriteJsonAsync(stream, 400, new { ok = false, error = "orientation" }, cancellationToken).ConfigureAwait(false);
            return;
        }
        bool changed = ClientLandscape != parsed;
        ClientLandscape = parsed;
        LastClientSeenUtc = DateTime.UtcNow;
        LastClientRemote = request.RemoteAddress;
        Interlocked.Exchange(ref _lastFrameRequestTick, Environment.TickCount64);
        if (changed) _clientStateChanged?.Invoke();
        await WriteJsonAsync(stream, 200, new { ok = true, landscape = parsed.Value, port = DefaultPort }, cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleTouchAsync(HttpRequest request, NetworkStream stream, CancellationToken cancellationToken)
    {
        if (request.Method != "POST")
        {
            await WriteJsonAsync(stream, 405, new { ok = false, error = "method" }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!_settingsProvider().InputEnabled)
        {
            await WriteJsonAsync(stream, 403, new { ok = false, error = "inputDisabled" }, cancellationToken).ConfigureAwait(false);
            return;
        }

        var form = ParseForm(Encoding.UTF8.GetString(request.Body));
        if (!double.TryParse(GetValue(request, "x", form), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            || !double.TryParse(GetValue(request, "y", form), NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
        {
            await WriteJsonAsync(stream, 400, new { ok = false, error = "coordinates" }, cancellationToken).ConfigureAwait(false);
            return;
        }
        string action = GetValue(request, "action", form).ToLowerInvariant();
        bool handled = _touchHandler(new TouchEvent(x, y, action));
        await WriteJsonAsync(stream, handled ? 200 : 400, new { ok = handled }, cancellationToken).ConfigureAwait(false);
    }

    private async Task ServeSnapshotAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _lastFrameRequestTick, Environment.TickCount64);
        Interlocked.Increment(ref _snapshotRequests);
        _snapshotRequestTicks.Enqueue(Environment.TickCount64);
        while (_snapshotRequestTicks.Count > 256) _snapshotRequestTicks.TryDequeue(out _);
        var frame = _hub.Latest;
        if (frame is null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                frame = await _hub.WaitForNextAsync(-1, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await WriteJsonAsync(stream, 503, new { ok = false, error = "noFrameYet" }, cancellationToken).ConfigureAwait(false);
                return;
            }
        }
        await WriteBytesAsync(stream, 200, "image/jpeg", frame.Jpeg, cancellationToken, "no-store").ConfigureAwait(false);
    }

    private async Task ServeMjpegAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _activeClients);
        Interlocked.Exchange(ref _lastFrameRequestTick, Environment.TickCount64);
        try
        {
            string responseHeaders =
                "HTTP/1.1 200 OK\r\n" +
                "Content-Type: multipart/x-mixed-replace; boundary=" + Boundary + "\r\n" +
                "Cache-Control: no-store, no-cache, must-revalidate, max-age=0\r\n" +
                "Pragma: no-cache\r\nExpires: 0\r\nConnection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(responseHeaders);
            await stream.WriteAsync(headerBytes, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            long seen = -1;
            while (!cancellationToken.IsCancellationRequested)
            {
                var frame = await _hub.WaitForNextAsync(seen, cancellationToken).ConfigureAwait(false);
                seen = frame.Sequence;
                string partHeader =
                    $"--{Boundary}\r\nContent-Type: image/jpeg\r\nContent-Length: {frame.Jpeg.Length}\r\n" +
                    $"X-Frame-Seq: {frame.Sequence}\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(partHeader), cancellationToken).ConfigureAwait(false);
                await stream.WriteAsync(frame.Jpeg, cancellationToken).ConfigureAwait(false);
                await stream.WriteAsync("\r\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                Interlocked.Increment(ref _snapshotRequests);
                _snapshotRequestTicks.Enqueue(Environment.TickCount64);
                while (_snapshotRequestTicks.Count > 256) _snapshotRequestTicks.TryDequeue(out _);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _activeClients);
        }
    }

    private async Task ServeH264Async(NetworkStream stream, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _activeClients);
        Interlocked.Exchange(ref _lastFrameRequestTick, Environment.TickCount64);
        try
        {
            await _h264Stream.ServeAsync(stream, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _activeClients);
        }
    }

    private async Task DiscoveryLoopAsync(UdpClient udp, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (cancellationToken.IsCancellationRequested) { break; }
            catch { continue; }

            string message = Encoding.UTF8.GetString(result.Buffer);
            if (!message.StartsWith("LUMIA_SCREEN_DISCOVER_V1", StringComparison.Ordinal)) continue;
            string reply = "LUMIA_SCREEN_HOST_V1\n" + JsonSerializer.Serialize(new
            {
                port = DefaultPort,
                name = Environment.MachineName,
                app = "LumiaSecondScreen",
            });
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(reply);
                await udp.SendAsync(data, data.Length, result.RemoteEndPoint).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private static async Task<HttpRequest?> ReadRequestAsync(NetworkStream stream, string remoteAddress, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        using var received = new MemoryStream();
        int headerEnd = -1;
        while (headerEnd < 0 && received.Length < 32 * 1024)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) return null;
            received.Write(buffer, 0, read);
            var span = received.GetBuffer().AsSpan(0, (int)received.Length);
            headerEnd = span.IndexOf("\r\n\r\n"u8);
        }
        if (headerEnd < 0) return null;

        string headerText = Encoding.Latin1.GetString(received.GetBuffer(), 0, headerEnd);
        string[] lines = headerText.Split("\r\n");
        string[] requestParts = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestParts.Length < 2) return null;
        string method = requestParts[0].ToUpperInvariant();
        string rawTarget = requestParts[1];

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        if (!Uri.TryCreate("http://localhost" + rawTarget, UriKind.Absolute, out var uri))
        {
            return null;
        }
        var query = ParseForm(uri.Query.TrimStart('?'));
        int contentLength = 0;
        if (headers.TryGetValue("Content-Length", out string? lengthText))
        {
            int.TryParse(lengthText, out contentLength);
        }
        if (contentLength < 0 || contentLength > 1_000_000) return null;

        byte[] body = [];
        if (contentLength > 0)
        {
            body = new byte[contentLength];
            int already = (int)received.Length - (headerEnd + 4);
            int copied = Math.Min(already, contentLength);
            if (copied > 0) Buffer.BlockCopy(received.GetBuffer(), headerEnd + 4, body, 0, copied);
            int got = copied;
            while (got < contentLength)
            {
                int read = await stream.ReadAsync(body.AsMemory(got, contentLength - got), cancellationToken).ConfigureAwait(false);
                if (read == 0) break;
                got += read;
            }
        }
        return new HttpRequest(method, uri.AbsolutePath, query, headers, body, remoteAddress);
    }

    private static Dictionary<string, string> ParseForm(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(text)) return result;
        foreach (string pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=');
            string key = equals >= 0 ? pair[..equals] : pair;
            string value = equals >= 0 ? pair[(equals + 1)..] : "";
            try
            {
                result[Uri.UnescapeDataString(key.Replace('+', ' '))] = Uri.UnescapeDataString(value.Replace('+', ' '));
            }
            catch
            {
                // Ignore malformed URL encoding.
            }
        }
        return result;
    }

    private static string GetValue(HttpRequest request, string key, Dictionary<string, string>? form = null)
    {
        if (request.Query.TryGetValue(key, out string? value)) return value;
        if (form is not null && form.TryGetValue(key, out value)) return value;
        return "";
    }

    private async Task WriteJsonAsync<T>(NetworkStream stream, int status, T payload, CancellationToken cancellationToken)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload, _jsonOptions);
        await WriteBytesAsync(stream, status, "application/json; charset=utf-8", json, cancellationToken).ConfigureAwait(false);
    }

    private async Task WriteTextAsync(NetworkStream stream, int status, string contentType, string text, CancellationToken cancellationToken)
    {
        await WriteBytesAsync(stream, status, contentType, Encoding.UTF8.GetBytes(text), cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteBytesAsync(NetworkStream stream, int status, string contentType, byte[] body, CancellationToken cancellationToken, string cacheControl = "no-store")
    {
        string reason = status switch { 200 => "OK", 204 => "No Content", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", 503 => "Service Unavailable", _ => "Error" };
        string headers = $"HTTP/1.1 {status} {reason}\r\nContent-Type: {contentType}\r\nContent-Length: {body.Length}\r\n" +
                         $"Cache-Control: {cacheControl}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), cancellationToken).ConfigureAwait(false);
        if (body.Length > 0) await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
