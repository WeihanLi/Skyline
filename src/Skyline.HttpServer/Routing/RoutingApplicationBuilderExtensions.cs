using System;

namespace Skyline.HttpServer.Routing;

/// <summary>
/// Helpers for wiring endpoint routing into the Skyline pipeline.
/// </summary>
public static class RoutingApplicationBuilderExtensions
{
    /// <summary>
    /// Adds endpoint routing to the pipeline. Routes are evaluated in registration order.
    /// </summary>
    public static IHttpApplicationBuilder UseRouting(this IHttpApplicationBuilder builder, Action<EndpointRouteBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var routes = new EndpointRouteBuilder();
        configure(routes);
        var table = routes.Build();

        return builder.Use(next =>
        {
            var middleware = new RoutingMiddleware(next, table);
            return middleware.InvokeAsync;
        });
    }
}
