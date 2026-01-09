using System.Threading.Tasks;

namespace Skyline.HttpServer;

/// <summary>
/// Represents the asynchronous application handler signature used by Skyline abstractions.
/// </summary>
/// <param name="context">The HTTP context for the current request.</param>
public delegate ValueTask RequestDelegate(HttpContext context);
