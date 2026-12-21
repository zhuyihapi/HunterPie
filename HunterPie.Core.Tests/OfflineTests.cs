using System;
using System.IO;
using System.Threading;
using Http = System.Net.Http;
using HunterPie.Core.Client;
using HunterPie.Core.Networking.Http;
using HunterPie.Core.Remote;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests;

[TestClass]
public class OfflineTests
{
    [TestMethod]
    public async Task RequestsReturnWithoutTransportOrRetries()
    {
        Assert.IsTrue(ClientInfo.IsOffline);
        using var client = new HttpClientBuilder("https://offline.invalid")
            .Get("/test")
            .WithRetry(5)
            .Build();
        using var sync = client.Request();
        Assert.IsFalse(sync.Success);
        Task<HttpClientResponse> pending = client.RequestAsync();
        Assert.IsTrue(pending.IsCompletedSuccessfully);
        using var response = await pending;
        Assert.IsFalse(response.Success);
        Assert.IsNull(response.StatusCode);
    }

    [TestMethod]
    public async Task IconRequestsShareOneDownloadAndReuseLocalFile()
    {
        var handler = new IconHandler();
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var cache = new MonsterIconCache(folder, handler);
            Task<string?> first = cache.GetAsync("Rise_109");
            Task<string?> second = cache.GetAsync("Rise_109");
            Assert.AreSame(first, second);
            handler.Response.SetResult(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="));
            string path = Path.Combine(folder, "Rise_109.png");
            Assert.AreEqual(path, await first);
            Assert.IsTrue(File.Exists(path));
            Assert.AreEqual(path, await cache.GetAsync("Rise_109"));
            Assert.AreEqual(1, handler.Count);
            Assert.AreEqual("https://cdn.hunterpie.com/Assets/Monsters/Icons/Rise_109.png", handler.Url);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [TestMethod]
    public async Task RejectInvalidNamesAndDoNotCacheErrorPages()
    {
        var handler = new IconHandler();
        handler.Response.SetResult("<html>error</html>"u8.ToArray());
        using var cache = new MonsterIconCache(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString()), handler);
        Assert.IsNull(await cache.GetAsync("../Rise_01"));
        Assert.IsNull(await cache.GetAsync("https://example.org"));
        Assert.AreEqual(0, handler.Count);
        Assert.IsNull(await cache.GetAsync("World_01"));
        Assert.IsNull(await cache.GetAsync("World_01"));
        Assert.AreEqual(1, handler.Count);
    }

    private sealed class IconHandler : Http.HttpMessageHandler
    {
        public int Count;
        public string? Url;
        public TaskCompletionSource<byte[]> Response { get; } = new();

        protected override async Task<Http.HttpResponseMessage> SendAsync(
            Http.HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            Url = request.RequestUri!.AbsoluteUri;
            return new() { Content = new Http.ByteArrayContent(await Response.Task) };
        }
    }
}
