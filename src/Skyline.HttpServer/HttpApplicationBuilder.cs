using System;
using System.Collections.Generic;

namespace Skyline.HttpServer;

/// <summary>
/// Default implementation of <see cref="IHttpApplicationBuilder"/> that composes middleware in reverse order.
/// </summary>
public sealed class HttpApplicationBuilder : IHttpApplicationBuilder
{
    private readonly IList<Func<RequestDelegate, RequestDelegate>> _components = new List<Func<RequestDelegate, RequestDelegate>>();

    public IDictionary<string, object?> Properties { get; } = new Dictionary<string, object?>();

    public IHttpApplicationBuilder Use(Func<RequestDelegate, RequestDelegate> middleware)
    {
        ArgumentNullException.ThrowIfNull(middleware);
        _components.Add(middleware);
        return this;
    }

    public IHttpApplicationBuilder Run(RequestDelegate handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        return Use(_ => handler);
    }

    public RequestDelegate Build()
    {
        static ValueTask Complete(HttpContext context) => ValueTask.CompletedTask;

        RequestDelegate app = Complete;
        for (var i = _components.Count - 1; i >= 0; i--)
        {
            app = _components[i](app);
        }

        return app;
    }
}
