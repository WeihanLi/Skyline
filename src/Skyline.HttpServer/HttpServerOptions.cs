using System.Net;

namespace Skyline.HttpServer;

/// <summary>
/// Tunables that influence how the HTTP server behaves and performs.
/// </summary>
public sealed record HttpServerOptions
{
    /// <summary>Socket endpoint to bind to.</summary>
    public IPEndPoint EndPoint { get; init; } = new(IPAddress.Loopback, 8080);

    /// <summary>Backlog passed to <see cref="Socket.Listen(int)"/>.</summary>
    public int Backlog { get; init; } = 512;

    /// <summary>Maximum number of request headers accepted per message.</summary>
    public int MaxRequestHeaders { get; init; } = 96;

    /// <summary>Maximum number of bytes allowed for the request line.</summary>
    public int MaxRequestLineSize { get; init; } = 8 * 1024;

    /// <summary>Maximum number of bytes permitted for a single header field.</summary>
    public int MaxHeaderFieldSize { get; init; } = 16 * 1024;

    /// <summary>Initial buffer size used for request parsing.</summary>
    public int InitialBufferSize { get; init; } = 8 * 1024;

    /// <summary>Upper bound for the receive buffer before the connection is rejected.</summary>
    public int MaxBufferSize { get; init; } = 128 * 1024;

    /// <summary>How long to keep an idle HTTP/1.1 connection alive.</summary>
    public TimeSpan KeepAliveTimeout { get; init; } = TimeSpan.FromSeconds(30);
}
