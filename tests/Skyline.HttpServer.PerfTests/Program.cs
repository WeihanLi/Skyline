using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Skyline.HttpServer;
using System.Text;

BenchmarkRunner.Run<HttpResponseBenchmarks>();

public class HttpResponseBenchmarks
{
    private const string SampleText = "The quick brown fox jumps over the lazy dog.";
    private readonly byte[] _sampleBytes = Encoding.UTF8.GetBytes(SampleText);

    [Benchmark(Description = "Write string payload")]
    public void WriteStringBody()
    {
        var response = new HttpResponse();
        response.WriteBody(SampleText);
    }

    [Benchmark(Description = "Write binary payload")]
    public void WriteBinaryBody()
    {
        var response = new HttpResponse();
        response.WriteBody(_sampleBytes);
    }
}
