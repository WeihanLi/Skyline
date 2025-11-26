using System.Net;
using System.Text;
using System.Text.Json;
using Skyline.HttpServer;

// Configure the listening endpoint and limits. Feel free to tweak the defaults for your environment.
var options = new HttpServerOptions
{
    EndPoint = new(IPAddress.Any, 8080),
    Backlog = 1024,
    KeepAliveTimeout = TimeSpan.FromSeconds(60)
};

await using var server = new HttpServer(options);

Console.WriteLine($"Skyline HTTP server listening on http://{options.EndPoint.Address}:{options.EndPoint.Port}");
Console.WriteLine("Press Ctrl+C to shut down.");

await server.StartAsync(HandleRequestAsync);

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

static ValueTask HandleRequestAsync(HttpContext context)
{
    var request = context.Request;
    var response = context.Response;

    if (!request.Method.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
        !request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase) &&
        !request.Method.Equals("POST", StringComparison.OrdinalIgnoreCase))
    {
        response.SetStatus(405);
        response.SetHeader("Allow", "GET, HEAD, POST");
        response.WriteBody("Method Not Allowed");
        return ValueTask.CompletedTask;
    }

    switch (request.Method, request.Target)
    {
        case ("GET", "/"):
        case ("HEAD", "/"):
        {
            const string payload = """
                Skyline HTTP/1.1 server online.
                Try GET /ping for health, GET /time for timestamps, or POST /echo.
                """;
            response.SetHeader("Content-Type", "text/plain; charset=utf-8");
            if (!request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
            {
                response.WriteBody(payload);
            }
            else
            {
                response.SetHeader("Content-Length", Encoding.UTF8.GetByteCount(payload).ToString());
            }
            break;
        }

        case ("GET", "/ping"):
        {
            response.SetHeader("Content-Type", "application/json; charset=utf-8");
            var json = JsonSerializer.Serialize(new { status = "ok" });
            response.WriteBody(json);
            break;
        }

        case ("GET", "/time"):
        {
            response.SetHeader("Content-Type", "application/json; charset=utf-8");
            var json = JsonSerializer.Serialize(new
            {
                utc = DateTimeOffset.UtcNow,
                local = DateTimeOffset.Now
            });
            response.WriteBody(json);
            break;
        }

        case ("POST", "/echo"):
        {
            response.SetHeader("Content-Type", request.GetHeaderOrNull("Content-Type") ?? "application/octet-stream");
            response.WriteBody(request.Body.Span);
            break;
        }

        default:
        {
            response.SetStatus(404);
            response.SetHeader("Content-Type", "text/plain; charset=utf-8");
            response.WriteBody("Not Found");
            break;
        }
    }

    // The handler signature uses ValueTask so we can return synchronously when no async work is needed.
    return ValueTask.CompletedTask;
}
