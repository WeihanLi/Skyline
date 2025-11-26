using System.Buffers;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;

namespace Skyline.HttpServer;

/// <summary>
/// Immutable view of a parsed HTTP request, including headers and an optional body.
/// </summary>
public sealed class HttpRequest
{
    private readonly IReadOnlyDictionary<string, string> _headers;

    public HttpRequest(string method, string target, Version version, IReadOnlyDictionary<string, string> headers, ReadOnlyMemory<byte> body)
    {
        Method = method;
        Target = target;
        Version = version;
        Body = body;
        _headers = headers;
    }

    public string Method { get; }

    public string Target { get; }

    public Version Version { get; }

    public ReadOnlyMemory<byte> Body { get; }

    public IReadOnlyDictionary<string, string> Headers => _headers;

    public bool TryGetHeader(string name, out string value) => _headers.TryGetValue(name, out value!);

    public string? GetHeaderOrNull(string name) => _headers.TryGetValue(name, out var value) ? value : null;

    /// <summary>
    /// Convenience helper that decodes the body as text using <paramref name="encoding"/> (UTF-8 by default).
    /// </summary>
    public string ReadBodyAsString(Encoding? encoding = null)
    {
        encoding ??= Encoding.UTF8;
        return encoding.GetString(Body.Span);
    }
}

/// <summary>
/// Mutable HTTP response builder used by request handlers to shape outgoing data.
/// </summary>
public sealed class HttpResponse
{
    private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ArrayBufferWriter<byte> _bodyWriter = new(1024);

    public int StatusCode { get; private set; } = 200;

    public string ReasonPhrase { get; private set; } = "OK";

    public IReadOnlyDictionary<string, string> Headers => _headers;

    public void SetStatus(int statusCode, string? reasonPhrase = null)
    {
        StatusCode = statusCode;
        ReasonPhrase = reasonPhrase ?? ReasonPhrases.GetReasonPhrase(statusCode);
    }

    public void SetHeader(string name, string value) => _headers[name] = value;

    public void WriteBody(ReadOnlySpan<byte> data)
    {
        _bodyWriter.Write(data);
    }

    public void WriteBody(string text, Encoding? encoding = null)
    {
        encoding ??= Encoding.UTF8;
        var maxByteCount = encoding.GetMaxByteCount(text.Length);
        var span = _bodyWriter.GetSpan(maxByteCount);
        var written = encoding.GetBytes(text.AsSpan(), span);
        _bodyWriter.Advance(written);
    }

    internal async ValueTask SendAsync(Socket socket, bool keepAlive, CancellationToken cancellationToken)
    {
        if (!_headers.ContainsKey("Content-Length"))
        {
            _headers["Content-Length"] = _bodyWriter.WrittenCount.ToString(CultureInfo.InvariantCulture);
        }

        if (!_headers.ContainsKey("Date"))
        {
            Span<char> dateChars = stackalloc char[29];
            DateTimeOffset.UtcNow.TryFormat(dateChars, out var charsWritten, "R", CultureInfo.InvariantCulture);
            _headers["Date"] = new string(dateChars[..charsWritten]);
        }

        if (!_headers.ContainsKey("Server"))
        {
            _headers["Server"] = "Skyline/1.0";
        }

        _headers["Connection"] = keepAlive ? "keep-alive" : "close";

        var estimatedSize = 128 + (_headers.Count * 48) + _bodyWriter.WrittenCount;
        var writer = new ArrayBufferWriter<byte>(estimatedSize);

        writer.Write("HTTP/1.1 "u8);

        Span<char> statusChars = stackalloc char[4];
        if (!StatusCode.TryFormat(statusChars, out var statusDigits))
        {
            statusDigits = 3;
            statusChars[0] = '5';
            statusChars[1] = '0';
            statusChars[2] = '0';
        }

        var statusBytes = writer.GetSpan(statusDigits);
        for (var i = 0; i < statusDigits; i++)
        {
            statusBytes[i] = (byte)statusChars[i];
        }

        writer.Advance(statusDigits);
        writer.Write(" "u8);

        writer.WriteAscii(ReasonPhrase);
        writer.Write("\r\n"u8);

        foreach (var (name, value) in _headers)
        {
            writer.WriteAscii(name);
            writer.Write(": "u8);
            writer.WriteAscii(value);
            writer.Write("\r\n"u8);
        }

        writer.Write("\r\n"u8);
        writer.Write(_bodyWriter.WrittenSpan);

        await SocketExtensions.SendAllAsync(socket, writer.WrittenMemory, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// Container combining a request, response, and cancellation token for user code.
/// </summary>
public sealed class HttpContext
{
    internal HttpContext(HttpRequest request, HttpResponse response, CancellationToken cancellationToken)
    {
        Request = request;
        Response = response;
        RequestAborted = cancellationToken;
    }

    public HttpRequest Request { get; }

    public HttpResponse Response { get; }

    public CancellationToken RequestAborted { get; }
}

/// <summary>
/// BufferWriter helpers used when serialising responses to ASCII.
/// </summary>
internal static class BufferWriterExtensions
{
    private static readonly Encoding Ascii = Encoding.ASCII;

    public static void WriteAscii(this IBufferWriter<byte> writer, string text)
    {
        var maxBytes = Ascii.GetMaxByteCount(text.Length);
        var span = writer.GetSpan(maxBytes);
        var written = Ascii.GetBytes(text.AsSpan(), span);
        writer.Advance(written);
    }

    public static void Write(this IBufferWriter<byte> writer, ReadOnlySpan<byte> data)
    {
        var span = writer.GetSpan(data.Length);
        data.CopyTo(span);
        writer.Advance(data.Length);
    }
}

/// <summary>
/// Minimal lookup of common HTTP reason phrases.
/// </summary>
internal static class ReasonPhrases
{
    public static string GetReasonPhrase(int statusCode) => statusCode switch
    {
        200 => "OK",
        201 => "Created",
        202 => "Accepted",
        204 => "No Content",
        301 => "Moved Permanently",
        302 => "Found",
        304 => "Not Modified",
        307 => "Temporary Redirect",
        308 => "Permanent Redirect",
        400 => "Bad Request",
        401 => "Unauthorized",
        403 => "Forbidden",
        404 => "Not Found",
        405 => "Method Not Allowed",
        408 => "Request Timeout",
        411 => "Length Required",
        413 => "Payload Too Large",
        414 => "URI Too Long",
        415 => "Unsupported Media Type",
        417 => "Expectation Failed",
        426 => "Upgrade Required",
        431 => "Request Header Fields Too Large",
        500 => "Internal Server Error",
        501 => "Not Implemented",
        503 => "Service Unavailable",
        505 => "HTTP Version Not Supported",
        _ => "OK"
    };
}

/// <summary>
/// Socket helpers that ensure full payload delivery even when <see cref="Socket.SendAsync"/> writes partially.
/// </summary>
internal static class SocketExtensions
{
    public static async ValueTask SendAllAsync(Socket socket, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        var totalSent = 0;
        while (totalSent < payload.Length)
        {
            var memory = payload[totalSent..];
            var sent = await socket.SendAsync(memory, SocketFlags.None, cancellationToken).ConfigureAwait(false);
            if (sent == 0)
            {
                throw new IOException("Connection closed while sending response.");
            }

            totalSent += sent;
        }
    }
}
