using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Skyline.HttpServer;
using Skyline.HttpServer.Routing;

// Configure the listening endpoint and limits. Feel free to tweak the defaults for your environment.
await using var server = new HttpServer();

var app = new HttpApplicationBuilder();

app.Use((context, next) =>
{
    if (!IsMethodAllowed(context.Request.Method))
    {
        context.Response.SetStatus(405);
        context.Response.SetHeader("Allow", "GET, HEAD, POST");
        context.Response.WriteBody("Method Not Allowed");
        return ValueTask.CompletedTask;
    }

    return next(context);
});

app.UseRouting(endpoints =>
{
    endpoints.MapMethods("/", HandleLandingAsync, "GET", "HEAD");
    endpoints.MapGet("/ping", HandlePingAsync);
    endpoints.MapGet("/time", HandleTimeAsync);
    endpoints.MapPost("/echo", HandleEchoAsync);
});

app.Run(context =>
{
    context.Response.SetStatus(404);
    context.Response.SetHeader("Content-Type", "text/plain; charset=utf-8");
    context.Response.WriteBody("Not Found");
    return ValueTask.CompletedTask;
});

Console.WriteLine("Skyline HTTP server started");
Console.WriteLine("Press Ctrl+C to shut down.");

await server.StartAsync(app);

using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    // Keep the process alive long enough to shut the server down gracefully.
    e.Cancel = true;
    shutdown.Cancel();
};

try
{
    await Task.Delay(Timeout.Infinite, shutdown.Token);
}
catch (OperationCanceledException)
{
    // Expected when user hits Ctrl+C.
}

await server.StopAsync();

static bool IsMethodAllowed(string method) =>
    method.Equals("GET", StringComparison.OrdinalIgnoreCase) ||
    method.Equals("HEAD", StringComparison.OrdinalIgnoreCase) ||
    method.Equals("POST", StringComparison.OrdinalIgnoreCase);

static ValueTask HandleLandingAsync(HttpContext context)
{
    const string payload = """
        Skyline HTTP server online (HTTP/1.1 + HTTP/2.0).
        Try GET /ping for health, GET /time for timestamps, or POST /echo.
        """;

    context.Response.SetHeader("Content-Type", "text/plain; charset=utf-8");
    if (context.Request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.SetHeader("Content-Length", Encoding.UTF8.GetByteCount(payload).ToString());
        return ValueTask.CompletedTask;
    }

    context.Response.WriteBody(payload);
    return ValueTask.CompletedTask;
}

static ValueTask HandlePingAsync(HttpContext context)
{
    context.Response.SetHeader("Content-Type", "application/json; charset=utf-8");
    var json = JsonSerializer.Serialize(new StatusModel("ok"), AppJsonContext.Default.StatusModel);
    context.Response.WriteBody(json);
    return ValueTask.CompletedTask;
}

static ValueTask HandleTimeAsync(HttpContext context)
{
    context.Response.SetHeader("Content-Type", "application/json; charset=utf-8");
    var json = JsonSerializer.Serialize(new DateTimeModel(DateTimeOffset.Now),  AppJsonContext.Default.DateTimeModel);
    context.Response.WriteBody(json);
    return ValueTask.CompletedTask;
}

static ValueTask HandleEchoAsync(HttpContext context)
{
    context.Response.SetHeader("Content-Type", context.Request.GetHeaderOrNull("Content-Type") ?? "application/octet-stream");
    context.Response.WriteBody(context.Request.Body.Span);
    return ValueTask.CompletedTask;
}

public record StatusModel(string Status);

public record DateTimeModel(DateTimeOffset DateTime);

[JsonSerializable(typeof(StatusModel))]
[JsonSerializable(typeof(DateTimeModel))]
partial class AppJsonContext : JsonSerializerContext;