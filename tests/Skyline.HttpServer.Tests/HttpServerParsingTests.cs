using System.Buffers;
using System.Linq;
using System.Reflection;
using System.Text;
using Skyline.HttpServer;

namespace Skyline.HttpServer.Tests;

public class HttpServerParsingTests
{
    private static readonly MethodInfo TryParseRequestMethod = typeof(HttpServer).GetMethod("TryParseRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly MethodInfo GrowBufferMethod = typeof(HttpServer).GetMethod("GrowBuffer", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly Type ParsedRequestType = typeof(HttpServer).GetNestedType("ParsedRequest", BindingFlags.NonPublic)!;

    [Fact]
    public async Task TryParseRequest_ReturnsNeedMoreDataWhenHeadersIncomplete()
    {
        var server = new HttpServer(new HttpServerOptions { MaxBufferSize = 128 });
        try
        {
            var buffer = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: localhost\r\n");

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("NeedMoreData", result.Outcome);
            Assert.Null(result.Request);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_ReturnsErrorWhenHeaderSectionTooLarge()
    {
        var server = new HttpServer(new HttpServerOptions { MaxBufferSize = 16 });
        try
        {
            var buffer = Enumerable.Repeat((byte)'A', 16).ToArray();

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(431, result.ErrorStatus);
            Assert.Contains("large", result.ErrorReason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsOverlongRequestLine()
    {
        var server = new HttpServer(new HttpServerOptions { MaxRequestLineSize = 8 });
        try
        {
            var request = "GET /reallylong HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(414, result.ErrorStatus);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsMalformedRequestLine()
    {
        var server = new HttpServer();
        try
        {
            var request = "GET-HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(400, result.ErrorStatus);
            Assert.Contains("Malformed", result.ErrorReason, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsUnsupportedHttpVersion()
    {
        var server = new HttpServer();
        try
        {
            var request = "GET / HTTP/2.0\r\nHost: localhost\r\nConnection: close\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(505, result.ErrorStatus);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsOversizedHeaderField()
    {
        var server = new HttpServer(new HttpServerOptions { MaxHeaderFieldSize = 8 });
        try
        {
            var request = "GET / HTTP/1.1\r\nHost: localhost\r\nX-Test: very-long-value\r\nConnection: close\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(431, result.ErrorStatus);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsHeaderWithoutColon()
    {
        var server = new HttpServer();
        try
        {
            var request = "GET / HTTP/1.1\r\nHost localhost\r\nConnection: close\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(400, result.ErrorStatus);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsExcessiveHeaderCount()
    {
        var server = new HttpServer(new HttpServerOptions { MaxRequestHeaders = 1 });
        try
        {
            var request = "GET / HTTP/1.1\r\nHost: localhost\r\nX-One: 1\r\nConnection: close\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(431, result.ErrorStatus);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsInvalidContentLength()
    {
        var server = new HttpServer();
        try
        {
            var request = "POST / HTTP/1.1\r\nHost: localhost\r\nContent-Length: nope\r\nConnection: close\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(400, result.ErrorStatus);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_RejectsBodyTooLarge()
    {
        var server = new HttpServer(new HttpServerOptions { MaxBufferSize = 32 });
        try
        {
            var body = new string('a', 64);
            var request = $"POST / HTTP/1.1\r\nHost: localhost\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Error", result.Outcome);
            Assert.Equal(413, result.ErrorStatus);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_ReturnsNeedMoreDataWhenBodyIncomplete()
    {
        var server = new HttpServer();
        try
        {
            var request = "POST / HTTP/1.1\r\nHost: localhost\r\nContent-Length: 5\r\nConnection: close\r\n\r\nabc";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("NeedMoreData", result.Outcome);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_SucceedsAndTrimsHeaderWhitespace()
    {
        var server = new HttpServer();
        try
        {
            var request = "POST /path HTTP/1.1\r\nHost: localhost\r\nX-Extra:   spaced value  \r\nContent-Length: 4\r\nConnection: close\r\n\r\npong";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Success", result.Outcome);
            Assert.NotNull(result.Request);
            Assert.Equal("/path", result.Request!.Target);
            Assert.Equal("spaced value", result.Request.Headers["X-Extra"]);
            Assert.Equal("pong", Encoding.ASCII.GetString(result.Body.Span));
            Assert.False(result.KeepAlive);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_AllowsHttp10WithoutHost()
    {
        var server = new HttpServer();
        try
        {
            var request = "GET /old HTTP/1.0\r\nConnection: keep-alive\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Success", result.Outcome);
            Assert.False(result.Request!.Headers.ContainsKey("Host"));
            Assert.True(result.KeepAlive);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task TryParseRequest_TogglesKeepAliveBasedOnConnectionHeader()
    {
        var server = new HttpServer();
        try
        {
            var request = "GET / HTTP/1.1\r\nHost: localhost\r\nConnection: close, keep-alive\r\n\r\n";
            var buffer = Encoding.ASCII.GetBytes(request);

            var result = TryParse(server, buffer, buffer.Length);

            Assert.Equal("Success", result.Outcome);
            Assert.True(result.KeepAlive);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public void GrowBuffer_DoublesCapacityAndRetainsData()
    {
        var buffer = ArrayPool<byte>.Shared.Rent(8);
        buffer.AsSpan(0, 8).Fill((byte)1);

        var larger = (byte[])GrowBufferMethod.Invoke(null, new object[] { buffer })!;
        try
        {
            Assert.True(larger.Length >= 16);
            Assert.True(larger.AsSpan(0, 8).ToArray().All(b => b == 1));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(larger);
        }
    }

    private static (string Outcome, HttpRequest? Request, int ErrorStatus, string? ErrorReason, bool KeepAlive, int BytesConsumed, ReadOnlyMemory<byte> Body) TryParse(HttpServer server, byte[] buffer, int available)
    {
        object?[] parameters = [buffer, available, null, 0, null];
        var outcome = TryParseRequestMethod.Invoke(server, parameters)!;
        var parsed = parameters[2];
        var errorStatus = (int)parameters[3]!;
        var errorReason = (string?)parameters[4];
        HttpRequest? request = null;
        bool keepAlive = false;
        int bytesConsumed = 0;
        ReadOnlyMemory<byte> body = ReadOnlyMemory<byte>.Empty;

        if (parsed is not null)
        {
            request = (HttpRequest)ParsedRequestType.GetProperty("Request")!.GetValue(parsed)!;
            keepAlive = (bool)ParsedRequestType.GetProperty("KeepAlive")!.GetValue(parsed)!;
            bytesConsumed = (int)ParsedRequestType.GetProperty("BytesConsumed")!.GetValue(parsed)!;
            body = request.Body;
            var owner = (IMemoryOwner<byte>?)ParsedRequestType.GetProperty("BodyOwner")!.GetValue(parsed);
            owner?.Dispose();
        }

        return (outcome.ToString()!, request, errorStatus, errorReason, keepAlive, bytesConsumed, body);
    }
}
