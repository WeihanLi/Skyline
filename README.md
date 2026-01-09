# Skyline High-Performance HTTP Server

This repository ships a custom HTTP server written in modern C#. The `src/Skyline.HttpServer` project is a reusable class library that exposes the core listener, while `samples/Skyline.HttpServer.Sample` demonstrates how to host it. A `tests` folder contains unit tests and BenchmarkDotNet performance harnesses.

> **New**: Skyline now includes an ASP.NET Core-style application builder and routing layer so you can compose middleware pipelines declaratively.

```csharp
var app = new HttpApplicationBuilder();

app.Use(async (context, next) =>
{
    // Custom middleware
    await next(context);
});

app.UseRouting(endpoints =>
{
    endpoints.MapGet("/ping", ctx =>
    {
        ctx.Response.SetHeader("Content-Type", "application/json");
        ctx.Response.WriteBody("""{"status":"ok"}""");
        return ValueTask.CompletedTask;
    });
});

await server.StartAsync(app);
```

## How to run

```bash
dotnet run --project samples/Skyline.HttpServer.Sample
```

The sample program listens on `http://127.0.0.1:8080` and exposes a few demonstration routes:

- `GET /` — Plain-text landing page.
- `GET /ping` — JSON health probe (`{"status":"ok"}`).
- `GET /time` — JSON payload with UTC and local timestamps.
- `POST /echo` — Echoes the request body back with the original `Content-Type`.

Press `Ctrl+C` to stop the server.

### Tests

```bash
dotnet test tests/Skyline.HttpServer.Tests
```

### Performance harness

```bash
dotnet run --project tests/Skyline.HttpServer.PerfTests -c Release
```

## Integrating your own handlers

Reference the `Skyline.HttpServer` package from your project (or add a project reference) and instantiate the `HttpServer` with your own options and handler:

```csharp
var app = new HttpApplicationBuilder();
app.UseRouting(endpoints =>
{
    endpoints.MapGet("/", ctx =>
    {
        ctx.Response.WriteBody("Hello from Skyline!");
        return ValueTask.CompletedTask;
    });
});

await server.StartAsync(app);
```

The server accepts any handler matching the `RequestDelegate` signature (`ValueTask Invoke(HttpContext context)`), so your handler can run synchronously or asynchronously. The new abstractions (`RequestDelegate`, middleware, and routing) merely provide a friendlier way to structure large applications. Inside the delegate you can inspect `context.Request` (method, path, headers, raw body) and shape `context.Response` (status, headers, body). The server is compatible with HTTP/1.1 clients and understands keep-alive semantics, enforced size limits, and common error cases.
