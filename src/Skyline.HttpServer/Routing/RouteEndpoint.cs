using System;
using System.Collections.Generic;

namespace Skyline.HttpServer.Routing;

internal sealed record RouteEndpoint(string Pattern, IReadOnlyList<string> Methods, RequestDelegate Handler)
{
    public bool Matches(string method, string path)
    {
        if (!string.Equals(Pattern, path, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Methods.Count == 0)
        {
            return true;
        }

        foreach (var candidate in Methods)
        {
            if (candidate.Equals(method, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
