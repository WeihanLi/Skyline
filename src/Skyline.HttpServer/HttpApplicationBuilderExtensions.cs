using System;

namespace Skyline.HttpServer;

/// <summary>
/// Convenience extensions for composing middleware with <see cref="IHttpApplicationBuilder"/>.
/// </summary>
public static class HttpApplicationBuilderExtensions
{
    /// <summary>
    /// Adds middleware with the classic ASP.NET Core signature <c>(context, next) => ...</c>.
    /// </summary>
    public static IHttpApplicationBuilder Use(this IHttpApplicationBuilder builder, Func<HttpContext, RequestDelegate, ValueTask> middleware)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(middleware);

        return builder.Use(next =>
        {
            return context => middleware(context, next);
        });
    }

    /// <summary>
    /// Creates a new <see cref="HttpApplicationBuilder"/>.
    /// </summary>
    public static IHttpApplicationBuilder CreateApplicationBuilder() => new HttpApplicationBuilder();
}
