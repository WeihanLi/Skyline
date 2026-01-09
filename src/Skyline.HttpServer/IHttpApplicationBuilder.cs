using System;
using System.Collections.Generic;

namespace Skyline.HttpServer;

/// <summary>
/// Lightweight pipeline builder inspired by ASP.NET Core's application builder.
/// </summary>
public interface IHttpApplicationBuilder
{
    /// <summary>Arbitrary state bag that middleware can use to share configuration.</summary>
    IDictionary<string, object?> Properties { get; }

    /// <summary>Adds a middleware component to the execution pipeline.</summary>
    IHttpApplicationBuilder Use(Func<RequestDelegate, RequestDelegate> middleware);

    /// <summary>Adds a terminal middleware that does not invoke the rest of the pipeline.</summary>
    IHttpApplicationBuilder Run(RequestDelegate handler);

    /// <summary>Builds the configured middleware pipeline.</summary>
    RequestDelegate Build();
}
