using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Skyline.HttpServer;

/// <summary>
/// Thin HTTP/1.1 loop that binds a TCP socket, parses requests directly from pooled buffers,
/// and hands them to a user-provided handler with minimal allocations.
/// </summary>
public sealed class HttpServer : IAsyncDisposable
{
    private static ReadOnlySpan<byte> HeaderDelimiter => "\r\n\r\n"u8;
    private static ReadOnlySpan<byte> LineDelimiter => "\r\n"u8;

    private readonly HttpServerOptions _options;
    private readonly HashSet<Task> _connectionTasks = [];
    private readonly object _connectionsGate = new();

    private Socket? _listenSocket;
    private Task? _acceptLoop;
    private CancellationTokenSource? _lifetimeCts;

    public HttpServer(HttpServerOptions? options = null)
    {
        _options = options ?? new HttpServerOptions();
    }

    /// <summary>
    /// True when the listener socket is active and accepting new connections.
    /// </summary>
    public bool IsRunning => _listenSocket is not null;

    /// <summary>
    /// Binds the server and starts accepting connections, invoking <paramref name="handler"/> for each request.
    /// </summary>
    public async Task StartAsync(Func<HttpContext, ValueTask> handler, CancellationToken cancellationToken = default)
    {
        if (handler is null)
        {
            throw new ArgumentNullException(nameof(handler));
        }

        if (_listenSocket is not null)
        {
            throw new InvalidOperationException("Server is already running.");
        }

        var listenSocket = new Socket(_options.EndPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);

        if (_options.EndPoint.AddressFamily == AddressFamily.InterNetworkV6)
        {
            listenSocket.DualMode = true;
        }

        listenSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listenSocket.Bind(_options.EndPoint);
        listenSocket.Listen(_options.Backlog);

        _listenSocket = listenSocket;
        _lifetimeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _acceptLoop = Task.Run(() => AcceptLoopAsync(listenSocket, handler, _lifetimeCts.Token), CancellationToken.None);

        await Task.CompletedTask;
    }

    /// <summary>
    /// Stops the listener and waits for in-flight connections to complete.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_listenSocket is null)
        {
            return;
        }

        _lifetimeCts?.Cancel();

        try
        {
            _listenSocket.Close();
        }
        catch
        {
            // Swallow exceptions thrown while shutting down the listener.
        }

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // caller cancelled the wait.
            }
        }

        Task[] inflight;
        lock (_connectionsGate)
        {
            inflight = _connectionTasks.ToArray();
        }

        if (inflight.Length > 0)
        {
            try
            {
                await Task.WhenAll(inflight).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // caller cancelled waiting for active connections.
            }
        }

        _listenSocket = null;
        _acceptLoop = null;
        _lifetimeCts?.Dispose();
        _lifetimeCts = null;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    // Central accept loop: each accepted socket is handed off to a worker task for HTTP processing.
    private async Task AcceptLoopAsync(Socket listenSocket, Func<HttpContext, ValueTask> handler, CancellationToken serverCancellation)
    {
        while (!serverCancellation.IsCancellationRequested)
        {
            Socket? client = null;
            try
            {
                client = await listenSocket.AcceptAsync(serverCancellation).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (serverCancellation.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.OperationAborted)
            {
                break;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Skyline] Accept failed: {ex}");
                if (client is not null)
                {
                    client.Dispose();
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50), CancellationToken.None).ConfigureAwait(false);
                continue;
            }

            ConfigureClientSocket(client);
            var connectionTask = HandleConnectionAsync(client, handler, serverCancellation);
            TrackConnection(connectionTask);
        }
    }

    private void TrackConnection(Task connectionTask)
    {
        lock (_connectionsGate)
        {
            _connectionTasks.Add(connectionTask);
        }

        // Ensure the tracking set is cleaned up as soon as the connection task completes.
        _ = connectionTask.ContinueWith(static (t, state) =>
        {
            var server = (HttpServer)state!;
            lock (server._connectionsGate)
            {
                server._connectionTasks.Remove(t);
            }
        }, this, TaskContinuationOptions.ExecuteSynchronously);
    }

    private static void ConfigureClientSocket(Socket client)
    {
        client.NoDelay = true;
        client.LingerState = new LingerOption(false, 0);
    }

    private async Task HandleConnectionAsync(Socket client, Func<HttpContext, ValueTask> handler, CancellationToken serverCancellation)
    {
        using var _ = client;
        // Rent a reusable buffer for parsing; it grows on demand and is returned at the end of the connection.
        var buffer = ArrayPool<byte>.Shared.Rent(_options.InitialBufferSize);
        var bytesBuffered = 0;
        var keepAlive = true;
        using var idleTimeoutCts = new CancellationTokenSource(_options.KeepAliveTimeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(serverCancellation, idleTimeoutCts.Token);

        try
        {
            while (keepAlive && !serverCancellation.IsCancellationRequested)
            {
                if (bytesBuffered == 0)
                {
                    idleTimeoutCts.CancelAfter(_options.KeepAliveTimeout);
                }

                if (bytesBuffered == buffer.Length)
                {
                    // The current buffer is full; double it so we can continue reading the request.
                    if (buffer.Length >= _options.MaxBufferSize)
                    {
                        await SendErrorResponseAsync(client, 431, "Request Header Fields Too Large", keepAlive: false, linkedCts.Token).ConfigureAwait(false);
                        break;
                    }

                    buffer = GrowBuffer(buffer);
                }

                var memory = buffer.AsMemory(bytesBuffered);
                int bytesReceived;
                try
                {
                    bytesReceived = await client.ReceiveAsync(memory, SocketFlags.None, linkedCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (idleTimeoutCts.IsCancellationRequested && !serverCancellation.IsCancellationRequested)
                {
                    await SendErrorResponseAsync(client, 408, "Request Timeout", keepAlive: false, serverCancellation).ConfigureAwait(false);
                    break;
                }

                if (bytesReceived == 0)
                {
                    break;
                }

                bytesBuffered += bytesReceived;

                while (true)
                {
                    // Attempt to parse the buffered bytes into a full HTTP request.
                    var parseOutcome = TryParseRequest(buffer, bytesBuffered, out var parsedRequest, out var errorStatus, out var errorReason);

                    if (parseOutcome == ParseOutcome.NeedMoreData)
                    {
                        break;
                    }

                    if (parseOutcome == ParseOutcome.Error)
                    {
                        await SendErrorResponseAsync(client, errorStatus, errorReason, keepAlive: false, serverCancellation).ConfigureAwait(false);
                        keepAlive = false;
                        return;
                    }

                    Debug.Assert(parsedRequest is not null);
                    keepAlive = parsedRequest!.KeepAlive;
                    var response = new HttpResponse();
                    var context = new HttpContext(parsedRequest.Request, response, linkedCts.Token);

                    try
                    {
                        try
                        {
                            await handler(context).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[Skyline] Handler threw: {ex}");
                            response.SetStatus(500);
                            response.WriteBody("Internal Server Error");
                            keepAlive = false;
                        }

                        await response.SendAsync(client, keepAlive, linkedCts.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        parsedRequest.BodyOwner?.Dispose();
                    }

                    var remaining = bytesBuffered - parsedRequest.BytesConsumed;
                    if (remaining > 0)
                    {
                        // Move the leftover bytes (the start of the next request) to the beginning of the buffer.
                        Buffer.BlockCopy(buffer, parsedRequest.BytesConsumed, buffer, 0, remaining);
                    }

                    bytesBuffered = remaining;

                    if (!keepAlive)
                    {
                        return;
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Returns a larger buffer containing the original data, returning the old array to the pool.
    /// </summary>
    private static byte[] GrowBuffer(byte[] buffer)
    {
        var newSize = buffer.Length * 2;
        var larger = ArrayPool<byte>.Shared.Rent(newSize);
        Buffer.BlockCopy(buffer, 0, larger, 0, buffer.Length);
        ArrayPool<byte>.Shared.Return(buffer);
        return larger;
    }

    /// <summary>
    /// Parses the buffered bytes into an HTTP request if the full message has arrived.
    /// </summary>
    private ParseOutcome TryParseRequest(byte[] buffer, int available, out ParsedRequest? parsedRequest, out int errorStatus, out string? errorReason)
    {
        parsedRequest = null;
        errorStatus = 400;
        errorReason = ReasonPhrases.GetReasonPhrase(errorStatus);

        var span = buffer.AsSpan(0, available);
        var headerEnd = span.IndexOf(HeaderDelimiter);

        if (headerEnd < 0)
        {
            if (available >= _options.MaxBufferSize)
            {
                errorStatus = 431;
                errorReason = "Request header section too large.";
                return ParseOutcome.Error;
            }

            return ParseOutcome.NeedMoreData;
        }

        var headerBytes = headerEnd + HeaderDelimiter.Length;
        var requestLineEnd = span[..headerEnd].IndexOf(LineDelimiter);
        if (requestLineEnd < 0)
        {
            return ParseOutcome.NeedMoreData;
        }

        if (requestLineEnd > _options.MaxRequestLineSize)
        {
            errorStatus = 414;
            errorReason = "Request line too long.";
            return ParseOutcome.Error;
        }

        var requestLine = span[..requestLineEnd];

        var firstSpace = requestLine.IndexOf((byte)' ');
        if (firstSpace <= 0)
        {
            errorStatus = 400;
            errorReason = "Malformed request line.";
            return ParseOutcome.Error;
        }

        var secondSpace = requestLine[(firstSpace + 1)..].IndexOf((byte)' ');
        if (secondSpace < 0)
        {
            errorStatus = 400;
            errorReason = "Malformed request line.";
            return ParseOutcome.Error;
        }

        var methodSpan = requestLine[..firstSpace];
        var targetStart = firstSpace + 1;
        var targetSpan = requestLine[targetStart..(targetStart + secondSpace)];
        var versionSpan = requestLine[(targetStart + secondSpace + 1)..];

        var method = Encoding.ASCII.GetString(methodSpan);
        var target = Encoding.ASCII.GetString(targetSpan);

        Version version;
        if (versionSpan.SequenceEqual("HTTP/1.1"u8))
        {
            version = new Version(1, 1);
        }
        else if (versionSpan.SequenceEqual("HTTP/1.0"u8))
        {
            version = new Version(1, 0);
        }
        else
        {
            errorStatus = 505;
            errorReason = "HTTP version not supported.";
            return ParseOutcome.Error;
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var headerLinesSpan = span.Slice(requestLineEnd + LineDelimiter.Length, headerEnd - (requestLineEnd + LineDelimiter.Length));

        while (!headerLinesSpan.IsEmpty)
        {
            var lineEnd = headerLinesSpan.IndexOf(LineDelimiter);
            ReadOnlySpan<byte> line;
            if (lineEnd >= 0)
            {
                line = headerLinesSpan[..lineEnd];
                headerLinesSpan = headerLinesSpan[(lineEnd + LineDelimiter.Length)..];
            }
            else
            {
                line = headerLinesSpan;
                headerLinesSpan = default;
            }

            if (line.Length == 0)
            {
                continue;
            }

            if (line.Length > _options.MaxHeaderFieldSize)
            {
                errorStatus = 431;
                errorReason = "Header field too large.";
                return ParseOutcome.Error;
            }

            var colonIndex = line.IndexOf((byte)':');
            if (colonIndex <= 0)
            {
                errorStatus = 400;
                errorReason = "Malformed header line.";
                return ParseOutcome.Error;
            }

            var nameSpan = line[..colonIndex];
            var valueSpan = Trim(line[(colonIndex + 1)..]);

            var name = Encoding.ASCII.GetString(nameSpan);
            var value = Encoding.ASCII.GetString(valueSpan);

            headers[name] = value;

            if (headers.Count > _options.MaxRequestHeaders)
            {
                errorStatus = 431;
                errorReason = "Too many headers.";
                return ParseOutcome.Error;
            }
        }

        if (headers.TryGetValue("Transfer-Encoding", out var transferEncoding) && !transferEncoding.Equals("identity", StringComparison.OrdinalIgnoreCase))
        {
            errorStatus = 501;
            errorReason = "Transfer-Encoding not supported.";
            return ParseOutcome.Error;
        }

        if (headers.TryGetValue("Expect", out var expectValue))
        {
            errorStatus = 417;
            errorReason = $"Expectation '{expectValue}' not supported.";
            return ParseOutcome.Error;
        }

        var contentLength = 0;
        if (headers.TryGetValue("Content-Length", out var contentLengthRaw))
        {
            if (!int.TryParse(contentLengthRaw, NumberStyles.None, CultureInfo.InvariantCulture, out contentLength) || contentLength < 0)
            {
                errorStatus = 400;
                errorReason = "Invalid Content-Length.";
                return ParseOutcome.Error;
            }
        }

        var totalMessageLength = headerBytes + contentLength;
        if (available < totalMessageLength)
        {
            return ParseOutcome.NeedMoreData;
        }

        IMemoryOwner<byte>? bodyOwner = null;
        ReadOnlyMemory<byte> bodyMemory = ReadOnlyMemory<byte>.Empty;

        if (contentLength > 0)
        {
            if (contentLength > _options.MaxBufferSize)
            {
                errorStatus = 413;
                errorReason = "Request body too large.";
                return ParseOutcome.Error;
            }

            bodyOwner = MemoryPool<byte>.Shared.Rent(contentLength);
            var bodySpan = bodyOwner.Memory[..contentLength];
            span.Slice(headerBytes, contentLength).CopyTo(bodySpan.Span);
            bodyMemory = bodySpan;
        }

        var connectionValue = headers.TryGetValue("Connection", out var connectionRaw) ? connectionRaw : string.Empty;
        var keepAlive = version >= new Version(1, 1);
        if (!string.IsNullOrEmpty(connectionValue))
        {
            var tokens = connectionValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var token in tokens)
            {
                if (token.Equals("close", StringComparison.OrdinalIgnoreCase))
                {
                    keepAlive = false;
                }
                else if (token.Equals("keep-alive", StringComparison.OrdinalIgnoreCase))
                {
                    keepAlive = true;
                }
            }
        }

        if (version == new Version(1, 1) && !headers.ContainsKey("Host"))
        {
            errorStatus = 400;
            errorReason = "Missing Host header.";
            bodyOwner?.Dispose();
            return ParseOutcome.Error;
        }

        var request = new HttpRequest(method, target, version, headers, bodyMemory);
        parsedRequest = new ParsedRequest(request, bodyOwner, totalMessageLength, keepAlive);
        return ParseOutcome.Success;
    }

    // Lightweight span-based trimming helper used while parsing header values.
    private static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> value)
    {
        var start = 0;
        while (start < value.Length && (value[start] == (byte)' ' || value[start] == (byte)'\t'))
        {
            start++;
        }

        var end = value.Length - 1;
        while (end >= start && (value[end] == (byte)' ' || value[end] == (byte)'\t'))
        {
            end--;
        }

        return value[start..(end + 1)];
    }

    // Convenience wrapper for raising protocol errors without constructing a full handler response.
    private async ValueTask SendErrorResponseAsync(Socket socket, int statusCode, string? message, bool keepAlive, CancellationToken cancellationToken)
    {
        var response = new HttpResponse();
        response.SetStatus(statusCode);
        response.SetHeader("Content-Type", "text/plain; charset=utf-8");
        if (!string.IsNullOrEmpty(message))
        {
            response.WriteBody(message!);
        }

        await response.SendAsync(socket, keepAlive, cancellationToken).ConfigureAwait(false);
    }

    private enum ParseOutcome
    {
        Success,
        NeedMoreData,
        Error
    }

    // Bundles the parsed request, pooled body owner, and housekeeping info for the caller.
    private sealed record ParsedRequest(HttpRequest Request, IMemoryOwner<byte>? BodyOwner, int BytesConsumed, bool KeepAlive);
}
