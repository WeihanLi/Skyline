using Skyline.HttpServer;
using System.Text;

namespace Skyline.HttpServer.Tests;

public class HttpRequestTests
{
    [Fact]
    public void ReadBodyAsString_DefaultsToUtf8()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var body = Encoding.UTF8.GetBytes("hello");
        var request = new HttpRequest("GET", "/", new Version(1, 1), headers, body);

        var text = request.ReadBodyAsString();

        Assert.Equal("hello", text);
    }

    [Fact]
    public void ReadBodyAsString_HonorsSpecifiedEncoding()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var body = Encoding.Unicode.GetBytes("world");
        var request = new HttpRequest("POST", "/unicode", new Version(1, 1), headers, body);

        var text = request.ReadBodyAsString(Encoding.Unicode);

        Assert.Equal("world", text);
    }

    [Fact]
    public void TryGetHeader_IsCaseInsensitive()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Type"] = "text/plain"
        };
        var request = new HttpRequest("GET", "/", new Version(1, 1), headers, ReadOnlyMemory<byte>.Empty);

        var found = request.TryGetHeader("content-type", out var value);

        Assert.True(found);
        Assert.Equal("text/plain", value);
    }

    [Fact]
    public void GetHeaderOrNull_ReturnsNullWhenMissing()
    {
        var request = new HttpRequest("GET", "/", new Version(1, 1), new Dictionary<string, string>(), ReadOnlyMemory<byte>.Empty);

        var header = request.GetHeaderOrNull("X-Test");

        Assert.Null(header);
    }

    [Fact]
    public void HttpServerOptions_DefaultsAreReasonable()
    {
        var options = new HttpServerOptions();

        Assert.Equal(8080, options.EndPoint.Port);
        Assert.True(options.Backlog >= 128);
        Assert.True(options.MaxBufferSize >= options.InitialBufferSize);
    }
}
