using HunterPie.Core.Observability.Logging;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace HunterPie.Core.Networking.Http;

public class HttpClient : IDisposable
{
    public IReadOnlyList<string> Urls { get; init; } = new List<string>();
    public string? Path { get; init; }
    public HttpMethod? Method { get; init; }
    public HttpContent? Content { get; init; }
    public TimeSpan TimeOut { get; init; } = TimeSpan.MaxValue;
    public int Retry { get; init; } = 1;
    public IReadOnlyDictionary<string, string?> Headers { get; init; } = new Dictionary<string, string?>();
    public string Query { get; init; } = string.Empty;

    // Retain the response contract for legacy integrations, with no HTTP transport.
    public HttpClientResponse Request() => new(null);

    public Task<HttpClientResponse> RequestAsync() => Task.FromResult(Request());

    public void Dispose() => Content?.Dispose();
}
