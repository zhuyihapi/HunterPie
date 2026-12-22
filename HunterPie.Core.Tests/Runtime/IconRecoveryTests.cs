using HunterPie.Core.Remote;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests.Runtime;

[TestClass]
public class IconRecoveryTests
{
    private static readonly byte[] Icon = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");

    private sealed class FakeCdn : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            var status = request.RequestUri!.Segments[^1] switch
            {
                "Wilds_1.png" => throw new HttpRequestException("Offline"),
                "Wilds_2.png" => HttpStatusCode.Redirect,
                _ => HttpStatusCode.OK
            };
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(Icon) });
        }
    }

    [DataTestMethod]
    [DataRow("Wilds_1")]
    [DataRow("Wilds_2")]
    public async Task FailureIsScopedToOneIconAndLocalRecoveryBypassesCooldown(string name)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var cdn = new FakeCdn();
            using var cache = new MonsterIconCache(directory.FullName, cdn);
            string path = Path.Combine(directory.FullName, name + ".png");

            Assert.IsNull(await cache.GetAsync(name));
            Assert.IsFalse(File.Exists(path));
            Assert.IsNull(await cache.GetAsync(name));
            Assert.AreEqual(1, cdn.Requests);

            string? other = await cache.GetAsync("Wilds_3");
            Assert.IsNotNull(other);
            CollectionAssert.AreEqual(Icon, await File.ReadAllBytesAsync(other!));

            await File.WriteAllBytesAsync(path, Icon);
            Assert.AreEqual(path, await cache.GetAsync(name));
            Assert.AreEqual(2, cdn.Requests);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
