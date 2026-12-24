using HunterPie.Core.Client.Configuration;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HunterPie.Core.Tests.Runtime;

[TestClass]
public class ClientSettingsCompatibilityTests
{
    [DataTestMethod]
    [DataRow("""{"DefaultGameType":2,"LastConfiguredGame":4}""")]
    [DataRow("""{"DefaultGameType":"Wilds","LastConfiguredGame":"MonsterHunterWilds"}""")]
    public void NumericAndNamedProfilesRestoreTheSameGame(string json)
    {
        var restored = new ClientConfig();
        JsonProvider.Populate(json, restored);
        Assert.AreEqual(GameType.Wilds, restored.DefaultGameType.Value);
        Assert.AreEqual(GameProcessType.MonsterHunterWilds, restored.LastConfiguredGame.Value);
    }

    [TestMethod]
    public void ProfilePreservesLanguageAndThemePrecedenceWithNativeModuleDisabled()
    {
        var restored = new ClientConfig();
        JsonProvider.Populate("""
            {"Language":"zh-cn.xml","Themes":["Base","HighContrast"],"PollingRate":75,"EnableNativeModule":false}
            """, restored);

        Assert.AreEqual("zh-cn.xml", restored.Language.Current);
        CollectionAssert.AreEqual(new[] { "Base", "HighContrast" }, restored.Themes);
        Assert.AreEqual(75d, restored.PollingRate.Current);
        Assert.IsFalse(restored.EnableNativeModule.Value);
    }

    [TestMethod]
    public void OutOfRangePollingAndFrameLimitsAreSafeAfterReload()
    {
        var settings = new ClientConfig();
        JsonProvider.Populate("""
            {"PollingRate":-10,"RenderFramePerSecond":999999,"IsFramePerSecondLimitEnabled":true}
            """, settings);

        Assert.IsTrue(settings.PollingRate.Current > 0);
        Assert.AreEqual(settings.PollingRate.Min, settings.PollingRate.Current);
        Assert.AreEqual(settings.RenderFramePerSecond.Max, settings.RenderFramePerSecond.Current);
        Assert.IsTrue(settings.IsFramePerSecondLimitEnabled.Value);
    }
}
