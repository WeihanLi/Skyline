using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Skyline.HttpServer;

namespace Skyline.HttpServer.Tests;

public class HttpResponseTests
{
    [Fact]
    public async Task SendAsync_WritesExpectedWireFormat()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        using var client = new TcpClient();
        var acceptTask = listener.AcceptSocketAsync();
        await client.ConnectAsync(IPAddress.Loopback, port);
        using var stream = client.GetStream();
        var socket = await acceptTask;
        listener.Stop();

        var response = new HttpResponse();
        response.SetStatus(12345);
        response.SetHeader("X-Test", "yes");
        response.WriteBody("Hello");
        response.WriteBody("!"u8);

        var sendAsync = typeof(HttpResponse).GetMethod("SendAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var sendTask = (ValueTask)sendAsync.Invoke(response, new object?[] { socket, false, CancellationToken.None })!;
        await sendTask;
        socket.Shutdown(SocketShutdown.Both);
        socket.Dispose();

        client.Client.Shutdown(SocketShutdown.Send);
        using var ms = new MemoryStream();
        var buffer = new byte[512];
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            ms.Write(buffer, 0, read);
        }

        var text = Encoding.ASCII.GetString(ms.ToArray());

        Assert.Contains("HTTP/1.1 500 OK", text);
        Assert.Contains("Content-Length: 6", text);
        Assert.Contains("Connection: close", text);
        Assert.Contains("Server: Skyline/1.0", text);
        Assert.Contains("X-Test: yes", text);
        Assert.EndsWith("\r\n\r\nHello!", text);
    }

    [Fact]
    public void SetStatus_UsesReasonPhraseLookup()
    {
        var response = new HttpResponse();

        response.SetStatus(404);

        Assert.Equal(404, response.StatusCode);
        Assert.Equal("Not Found", response.ReasonPhrase);
    }

    [Fact]
    public void SetHeader_OverwritesExistingValues()
    {
        var response = new HttpResponse();

        response.SetHeader("Content-Type", "text/plain");
        response.SetHeader("Content-Type", "text/html");

        Assert.Equal("text/html", response.Headers["Content-Type"]);
    }

    [Fact]
    public void WriteBody_SupportsCustomEncodingAndSpanWrites()
    {
        var response = new HttpResponse();

        response.WriteBody("hi", Encoding.Unicode);

        response.WriteBody("abc"u8);

        var bodyWriterField = typeof(HttpResponse).GetField("_bodyWriter", BindingFlags.NonPublic | BindingFlags.Instance);
        var writer = (ArrayBufferWriter<byte>)bodyWriterField!.GetValue(response)!;
        var bytes = writer.WrittenSpan.ToArray();

        Assert.Equal(4 + 3, bytes.Length);
        Assert.Equal(Encoding.Unicode.GetBytes("hi"), bytes[..4]);
        Assert.Equal("abc"u8.ToArray(), bytes[4..]);
    }
}
