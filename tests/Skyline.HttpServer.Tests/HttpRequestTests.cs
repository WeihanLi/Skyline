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
    public void HttpServerOptions_DefaultsAreReasonable()
    {
        var options = new HttpServerOptions();

        Assert.Equal(8080, options.EndPoint.Port);
        Assert.True(options.Backlog >= 128);
        Assert.True(options.MaxBufferSize >= options.InitialBufferSize);
    }
}
