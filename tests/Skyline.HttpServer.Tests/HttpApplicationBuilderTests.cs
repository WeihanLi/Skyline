using System.Buffers;
using System.Reflection;
using System.Text;
using Skyline.HttpServer;
using Skyline.HttpServer.Routing;

namespace Skyline.HttpServer.Tests;

public class HttpApplicationBuilderTests
{
    [Fact]
    public async Task Build_ComposesMiddlewareInOrder()
    {
        var builder = new HttpApplicationBuilder();
        var log = new List<string>();

        builder.Use(async (context, next) =>
        {
            log.Add("one:before");
            await next(context);
            log.Add("one:after");
        });

        builder.Use((context, next) =>
        {
            log.Add("two");
            return next(context);
        });

        builder.Run(context =>
        {
            log.Add("terminal");
            return ValueTask.CompletedTask;
        });

        var app = builder.Build();
        var context = CreateContext("GET", "/");
        await app(context);

        Assert.Equal(new[] { "one:before", "two", "terminal", "one:after" }, log);
    }

    [Fact]
    public async Task RoutingMiddleware_ExecutesMatchingEndpoint()
    {
        var builder = new HttpApplicationBuilder();

        builder.UseRouting(endpoints =>
        {
            endpoints.MapGet("/ping", ctx =>
            {
                ctx.Response.SetHeader("Content-Type", "text/plain");
                ctx.Response.WriteBody("pong");
                return ValueTask.CompletedTask;
            });
        });

        builder.Run(context =>
        {
            context.Response.SetStatus(404);
            return ValueTask.CompletedTask;
        });

        var app = builder.Build();
        var context = CreateContext("GET", "/ping");
        await app(context);

        var body = ReadBodyAsString(context.Response);
        Assert.Equal("pong", body);
        Assert.Equal(200, context.Response.StatusCode);
    }

    private static HttpContext CreateContext(string method, string path)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Host"] = "localhost"
        };

        var request = new HttpRequest(method, path, new Version(1, 1), headers, ReadOnlyMemory<byte>.Empty);
        var response = new HttpResponse();

        var ctor = typeof(HttpContext).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(HttpRequest), typeof(HttpResponse), typeof(CancellationToken) }, null)!;
        return (HttpContext)ctor.Invoke(new object[] { request, response, CancellationToken.None });
    }

    private static string ReadBodyAsString(HttpResponse response)
    {
        var field = typeof(HttpResponse).GetField("_bodyWriter", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var writer = (ArrayBufferWriter<byte>)field.GetValue(response)!;
        return Encoding.UTF8.GetString(writer.WrittenMemory.Span);
    }
}
