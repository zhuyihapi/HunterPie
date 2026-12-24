using HunterPie.Core.Client.Configuration.Games;
using HunterPie.Core.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;

namespace HunterPie.Tests;

[TestClass]
public class ClientReloadTests
{
    [TestMethod]
    [DoNotParallelize]
    public void ClientReloadKeepsAilmentsForNullAndClearsThemForEmptyArray()
    {
        var settings = new MHWildsConfig();
        var bound = settings.Overlay.BossesWidget.Details.AllowedAilments;
        bound.Clear();
        bound.Add(3);

        JsonProvider.Populate("""
            {"Overlay":{"BossesWidget":{"Details":{"AllowedAilments":null}}}}
            """, settings);

        Assert.AreSame(bound, settings.Overlay.BossesWidget.Details.AllowedAilments);
        Assert.IsTrue(bound.SetEquals(new[] { 3 }));

        JsonProvider.Populate("""
            {"Overlay":{"BossesWidget":{"Details":{"AllowedAilments":[]}}}}
            """, settings);

        Assert.AreSame(bound, settings.Overlay.BossesWidget.Details.AllowedAilments);
        Assert.IsFalse(bound.Any());
    }
}
