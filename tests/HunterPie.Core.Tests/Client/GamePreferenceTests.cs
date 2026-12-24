using HunterPie.Core.Client.Configuration;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HunterPie.Core.Tests.Client;

[TestClass]
public class GamePreferenceTests
{
    [TestMethod]
    public void AllocationPreferenceSurvivesTheMoveToClientSettings()
    {
        var config = new HunterPie.Core.Client.Configuration.Versions.V5Config();
        var preference = config.Client.ProfileAllocationsOnDebugStart;
        Assert.IsTrue(preference.Value);
        JsonProvider.Populate("""{"Development":{"ProfileAllocationsOnDebugStart":false}}""", config);
        Assert.IsFalse(preference.Value);

        var saved = JsonProvider.Serializer(config);
        Assert.AreEqual(2, saved.Split("ProfileAllocationsOnDebugStart").Length);
        preference.Value = true;
        JsonProvider.Populate(saved, config);
        Assert.AreSame(preference, config.Client.ProfileAllocationsOnDebugStart);
        Assert.IsFalse(preference.Value);
    }

    [TestMethod]
    public void NewProfileStartsWithWilds()
    {
        var client = new ClientConfig();
        Assert.AreEqual(GameType.Wilds, client.DefaultGameType.Value);
        Assert.AreEqual(GameProcessType.MonsterHunterWilds, client.LastConfiguredGame.Value);
    }

    [TestMethod]
    public void SettingsAndLauncherFollowEachOtherAcrossReload()
    {
        var client = new ClientConfig();
        client.LastConfiguredGame.Value = GameProcessType.MonsterHunterWorld;
        Assert.AreEqual(GameType.World, client.DefaultGameType.Value);
        client.DefaultGameType.Value = GameType.Rise;
        Assert.AreEqual(GameProcessType.MonsterHunterRise, client.LastConfiguredGame.Value);

        var saved = JsonProvider.Serializer(new { client.DefaultGameType, client.LastConfiguredGame });
        var restored = new ClientConfig();
        JsonProvider.Populate(saved, restored);
        Assert.AreEqual(GameType.Rise, restored.DefaultGameType.Value);
        Assert.AreEqual(GameProcessType.MonsterHunterRise, restored.LastConfiguredGame.Value);
    }

    [DataTestMethod]
    [DataRow("""{"DefaultGameType":"World"}""")]
    [DataRow("""{"LastConfiguredGame":"MonsterHunterWorld"}""")]
    [DataRow("""{"DefaultGameType":"Rise","LastConfiguredGame":"MonsterHunterWorld"}""")]
    public void LegacySelectionsRestoreBothControls(string json)
    {
        var client = new ClientConfig();
        JsonProvider.Populate(json, client);
        Assert.AreEqual(GameType.World, client.DefaultGameType.Value);
        Assert.AreEqual(GameProcessType.MonsterHunterWorld, client.LastConfiguredGame.Value);
    }
}
