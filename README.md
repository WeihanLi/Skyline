# Skyline High-Performance HTTP Server

This repository ships a custom HTTP/1.1 server written in modern C#. The `src/Skyline.HttpServer` project is a reusable class library that exposes the core server, while `samples/Skyline.HttpServer.Sample` demonstrates how to host it. A `tests` folder contains unit tests and BenchmarkDotNet performance harnesses.

## How to run

```bash
dotnet run --project samples/Skyline.HttpServer.Sample
```

The sample program listens on `http://0.0.0.0:8080` and exposes a few demonstration routes:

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
await server.StartAsync(async context =>
{
    // Read context.Request here and write to context.Response.
});
```

The server accepts a delegate of type `Func<HttpContext, ValueTask>` so your handler can run synchronously or asynchronously. Inside the delegate you can inspect `context.Request` (method, path, headers, raw body) and shape `context.Response` (status, headers, body). The server is compatible with HTTP/1.0 and HTTP/1.1 clients and understands keep-alive semantics, enforced size limits, and common error cases.
