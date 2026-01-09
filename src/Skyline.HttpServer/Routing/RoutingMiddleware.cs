using System;
using System.Collections.Generic;

namespace Skyline.HttpServer.Routing;

internal sealed class RoutingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IReadOnlyList<RouteEndpoint> _endpoints;

    public RoutingMiddleware(RequestDelegate next, IReadOnlyList<RouteEndpoint> endpoints)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _endpoints = endpoints ?? throw new ArgumentNullException(nameof(endpoints));
    }

    public ValueTask InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var request = context.Request;
        for (var i = 0; i < _endpoints.Count; i++)
        {
            var endpoint = _endpoints[i];
            if (endpoint.Matches(request.Method, request.Target))
            {
                return endpoint.Handler(context);
            }
        }

        return _next(context);
    }
}
