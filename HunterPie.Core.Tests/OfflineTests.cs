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
    public async Task MissingIconDoesNotTriggerDownload()
    {
        Assert.IsNull(await CDN.GetMonsterIconUrl("missing-offline-test-icon"));
    }
}
