using System;
using System.Threading;
using System.Threading.Tasks;

namespace Skyline.HttpServer;

/// <summary>
/// Extensions that streamline hosting an <see cref="HttpServer"/> with the application builder abstractions.
/// </summary>
public static class HttpServerApplicationBuilderExtensions
{
    public static Task StartAsync(this HttpServer server, IHttpApplicationBuilder builder, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(builder);

        var app = builder.Build();
        return server.StartAsync(app, cancellationToken);
    }
}
