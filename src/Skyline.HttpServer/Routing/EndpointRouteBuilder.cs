using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Skyline.HttpServer.Routing;

/// <summary>
/// Collects endpoint definitions that can later be executed by the routing middleware.
/// </summary>
public sealed class EndpointRouteBuilder
{
    private readonly List<RouteEndpoint> _endpoints = [];

    internal IReadOnlyList<RouteEndpoint> Build() => new ReadOnlyCollection<RouteEndpoint>(_endpoints);

    public EndpointRouteBuilder Map(string pattern, RequestDelegate handler) => MapMethods(pattern, handler);

    public EndpointRouteBuilder MapGet(string pattern, RequestDelegate handler) => MapMethods(pattern, handler, "GET");

    public EndpointRouteBuilder MapPost(string pattern, RequestDelegate handler) => MapMethods(pattern, handler, "POST");

    public EndpointRouteBuilder MapPut(string pattern, RequestDelegate handler) => MapMethods(pattern, handler, "PUT");

    public EndpointRouteBuilder MapDelete(string pattern, RequestDelegate handler) => MapMethods(pattern, handler, "DELETE");

    public EndpointRouteBuilder MapMethods(string pattern, RequestDelegate handler, params string[] methods)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        ArgumentNullException.ThrowIfNull(handler);
        methods ??= Array.Empty<string>();

        _endpoints.Add(new RouteEndpoint(pattern, methods, handler));
        return this;
    }
}
