using System.Net;
using System.Net.Sockets;
using System.Text;
using Skyline.HttpServer;
using Skyline.HttpServer.Routing;

namespace Skyline.HttpServer.Tests;

public class HttpServerTests
{
    [Fact]
    public async Task StartAsync_ThrowsWhenHandlerIsNull()
    {
        await using var server = new HttpServer();

        await Assert.ThrowsAsync<ArgumentNullException>(() => server.StartAsync(null!));
    }

    [Fact]
    public async Task StartAsync_ThrowsWhenAlreadyRunning()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port)
        };

        await using var server = new HttpServer(options);

        await server.StartAsync(_ => ValueTask.CompletedTask);
        await Assert.ThrowsAsync<InvalidOperationException>(() => server.StartAsync(_ => ValueTask.CompletedTask));
        await server.StopAsync();
    }

    [Fact]
    public async Task StopAsync_NoOpWhenNotRunning()
    {
        await using var server = new HttpServer();

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerProcessesRequestAndPopulatesContext()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port),
            KeepAliveTimeout = TimeSpan.FromSeconds(1)
        };

        await using var server = new HttpServer(options);

        var received = new TaskCompletionSource<(string Method, string Target, Version Version, string Body, bool CanBeCanceled)>(TaskCreationOptions.RunContinuationsAsynchronously);

        await server.StartAsync(context =>
        {
            var body = context.Request.ReadBodyAsString();
            context.Response.SetHeader("Content-Type", "text/plain");
            context.Response.WriteBody($"Echo:{body}");
            received.TrySetResult((context.Request.Method, context.Request.Target, context.Request.Version, body, context.RequestAborted.CanBeCanceled));
            return ValueTask.CompletedTask;
        });

        var response = await SendRawHttpRequestAsync(port, "POST /demo HTTP/1.1\r\nHost: localhost\r\nContent-Length: 4\r\nConnection: close\r\n\r\nping");
        var request = await received.Task;

        Assert.Contains("HTTP/1.1 200 OK", response);
        Assert.Contains("Echo:ping", response);
        Assert.Equal("POST", request.Method);
        Assert.Equal("/demo", request.Target);
        Assert.Equal(new Version(1, 1), request.Version);
        Assert.Equal("ping", request.Body);
        Assert.True(request.CanBeCanceled);

        await server.StopAsync();
        Assert.False(server.IsRunning);
    }

    [Fact]
    public async Task ServerProcessesHttp2Request()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port)
        };

        await using var server = new HttpServer(options);
        var receivedVersion = new TaskCompletionSource<Version>(TaskCreationOptions.RunContinuationsAsynchronously);

        await server.StartAsync(context =>
        {
            receivedVersion.TrySetResult(context.Request.Version);
            context.Response.SetHeader("Content-Type", "text/plain");
            context.Response.WriteBody("hi");
            return ValueTask.CompletedTask;
        });

        var response = await SendRawHttpRequestAsync(port, "GET / HTTP/2\r\nHost: localhost\r\nConnection: close\r\n\r\n");
        var version = await receivedVersion.Task;

        Assert.Contains("HTTP/2 200 OK", response);
        Assert.DoesNotContain("Connection:", response);
        Assert.Equal(new Version(2, 0), version);

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerSupportsApplicationBuilderRouting()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port)
        };

        await using var server = new HttpServer(options);

        var app = new HttpApplicationBuilder();
        app.UseRouting(endpoints =>
        {
            endpoints.MapGet("/hello", ctx =>
            {
                ctx.Response.SetHeader("Content-Type", "text/plain");
                ctx.Response.WriteBody("hi");
                return ValueTask.CompletedTask;
            });
        });
        app.Run(context =>
        {
            context.Response.SetStatus(404);
            context.Response.WriteBody("Not Found");
            return ValueTask.CompletedTask;
        });

        await server.StartAsync(app);

        var response = await SendRawHttpRequestAsync(port, "GET /hello HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n");

        Assert.Contains("HTTP/1.1 200 OK", response);
        Assert.Contains("hi", response);

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerReturnsBadRequestWhenHostMissing()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port)
        };

        await using var server = new HttpServer(options);
        await server.StartAsync(context =>
        {
            _ = context.Request;
            return ValueTask.CompletedTask;
        });

        var response = await SendRawHttpRequestAsync(port, "GET / HTTP/1.1\r\nConnection: close\r\n\r\n");

        Assert.Contains("400 Bad Request", response);

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerRejectsUnsupportedTransferEncoding()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port)
        };

        await using var server = new HttpServer(options);

        await server.StartAsync(_ => ValueTask.CompletedTask);

        var response = await SendRawHttpRequestAsync(port, "GET / HTTP/1.1\r\nHost: localhost\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n");

        Assert.Contains("501 Not Implemented", response);

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerRejectsUnsupportedExpectHeader()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port)
        };

        await using var server = new HttpServer(options);

        await server.StartAsync(_ => ValueTask.CompletedTask);

        var response = await SendRawHttpRequestAsync(port, "GET / HTTP/1.1\r\nHost: localhost\r\nExpect: 100-continue\r\nConnection: close\r\n\r\n");

        Assert.Contains("417 Expectation Failed", response);

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerRejectsInvalidContentLength()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port)
        };

        await using var server = new HttpServer(options);

        await server.StartAsync(_ => ValueTask.CompletedTask);

        var response = await SendRawHttpRequestAsync(port, "POST / HTTP/1.1\r\nHost: localhost\r\nContent-Length: nope\r\nConnection: close\r\n\r\n");

        Assert.Contains("400 Bad Request", response);

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerTimesOutIdleConnection()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port),
            KeepAliveTimeout = TimeSpan.FromMilliseconds(100),
            InitialBufferSize = 16,
            MaxBufferSize = 32
        };

        await using var server = new HttpServer(options);

        await server.StartAsync(_ => ValueTask.CompletedTask);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        using var stream = client.GetStream();

        await Task.Delay(300);

        client.Client.Shutdown(SocketShutdown.Send);

        var response = await ReadResponseAsync(stream, TimeSpan.FromSeconds(1));

        Assert.Contains("408 Request Timeout", response);

        await server.StopAsync();
    }

    [Fact]
    public async Task ServerRejectsHeadersThatExhaustBuffer()
    {
        var port = GetFreeTcpPort();
        var options = new HttpServerOptions
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port),
            InitialBufferSize = 8,
            MaxBufferSize = 16
        };

        await using var server = new HttpServer(options);

        await server.StartAsync(_ => ValueTask.CompletedTask);

        var padding = new string('a', 64);
        var request = $"GET / HTTP/1.1\r\nHost: {padding}\r\nConnection: close\r\n\r\n";

        var response = await SendRawHttpRequestAsync(port, request);

        Assert.Contains("431 Request Header Fields Too Large", response);

        await server.StopAsync();
    }

    private static async Task<string> SendRawHttpRequestAsync(int port, string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port);
        using var stream = client.GetStream();

        var requestBytes = Encoding.ASCII.GetBytes(request);
        await stream.WriteAsync(requestBytes);
        await stream.FlushAsync();
        client.Client.Shutdown(SocketShutdown.Send);

        using var ms = new MemoryStream();
        var buffer = new byte[2048];
        while (true)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(buffer);
            }
            catch (IOException) when (ms.Length > 0)
            {
                break;
            }

            if (read <= 0)
            {
                break;
            }

            ms.Write(buffer, 0, read);
        }

        return Encoding.ASCII.GetString(ms.ToArray());
    }

    private static async Task<string> ReadResponseAsync(NetworkStream stream, TimeSpan timeout)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[2048];
        while (true)
        {
            var read = await ReadWithTimeoutAsync(stream, buffer, timeout);
            if (read <= 0)
            {
                break;
            }

            ms.Write(buffer, 0, read);
        }

        return Encoding.ASCII.GetString(ms.ToArray());
    }

    private static async Task<int> ReadWithTimeoutAsync(NetworkStream stream, byte[] buffer, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            return await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
