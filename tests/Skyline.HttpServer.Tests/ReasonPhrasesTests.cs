using Skyline.HttpServer;

namespace Skyline.HttpServer.Tests;

public class ReasonPhrasesTests
{
    public static IEnumerable<object[]> StatusCodeData()
    {
        yield return new object[] { 200, "OK" };
        yield return new object[] { 201, "Created" };
        yield return new object[] { 202, "Accepted" };
        yield return new object[] { 204, "No Content" };
        yield return new object[] { 301, "Moved Permanently" };
        yield return new object[] { 302, "Found" };
        yield return new object[] { 304, "Not Modified" };
        yield return new object[] { 307, "Temporary Redirect" };
        yield return new object[] { 308, "Permanent Redirect" };
        yield return new object[] { 400, "Bad Request" };
        yield return new object[] { 401, "Unauthorized" };
        yield return new object[] { 403, "Forbidden" };
        yield return new object[] { 404, "Not Found" };
        yield return new object[] { 405, "Method Not Allowed" };
        yield return new object[] { 408, "Request Timeout" };
        yield return new object[] { 411, "Length Required" };
        yield return new object[] { 413, "Payload Too Large" };
        yield return new object[] { 414, "URI Too Long" };
        yield return new object[] { 415, "Unsupported Media Type" };
        yield return new object[] { 417, "Expectation Failed" };
        yield return new object[] { 426, "Upgrade Required" };
        yield return new object[] { 431, "Request Header Fields Too Large" };
        yield return new object[] { 500, "Internal Server Error" };
        yield return new object[] { 501, "Not Implemented" };
        yield return new object[] { 503, "Service Unavailable" };
        yield return new object[] { 505, "HTTP Version Not Supported" };
    }

    [Theory]
    [MemberData(nameof(StatusCodeData))]
    public void ReasonPhraseMatchesKnownStatusCodes(int statusCode, string expected)
    {
        var response = new HttpResponse();

        response.SetStatus(statusCode);

        Assert.Equal(expected, response.ReasonPhrase);
    }

    [Fact]
    public void UnknownStatusDefaultsToOk()
    {
        var response = new HttpResponse();

        response.SetStatus(299);

        Assert.Equal("OK", response.ReasonPhrase);
    }
}
