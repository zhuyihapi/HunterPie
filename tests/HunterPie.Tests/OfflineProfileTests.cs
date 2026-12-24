using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Client.Configuration.Versions;
using HunterPie.Core.Json;
using HunterPie.Features;
using HunterPie.Internal.Initializers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System.IO;
using System.Linq;

namespace HunterPie.Tests;

[TestClass]
public class OfflineProfileTests
{
    [TestMethod]
    public void FeatureFlagsIgnoreRetiredEntriesOnLoadAndReload()
    {
        var flags = new DefaultFeatureFlags();
        string[] keys = ["feature_enable_native_logger", "feature_enable_metrics_widget", "feature_enable_advanced_dev"];
        CollectionAssert.AreEquivalent(keys, flags.Flags.Keys.ToArray());
        Assert.IsTrue(flags.Flags.Values.All(flag => !flag.IsEnabled.Value));

        var original = flags.Flags[keys[0]];
        var legacy = JObject.Parse(Save(flags));
        foreach (string key in keys)
            legacy[key]!["IsEnabled"] = true;
        legacy["feature_enable_in_app_notifications"] = legacy[keys[0]]!.DeepClone();
        legacy["feature_enable_rise_dps"] = legacy[keys[1]]!.DeepClone();
        JsonProvider.Populate(legacy.ToString(), flags);
        JsonProvider.Populate(legacy.ToString(), flags);

        Assert.AreSame(original, flags.Flags[keys[0]]);
        Assert.IsTrue(flags.Flags.Values.All(flag => flag.IsEnabled.Value));
        string saved = Save(flags);
        CollectionAssert.AreEquivalent(keys, JObject.Parse(saved).Properties().Select(p => p.Name).ToArray());
        var loaded = new DefaultFeatureFlags();
        JsonProvider.Populate(saved, loaded);
        Assert.IsTrue(loaded.Flags.Values.All(flag => flag.IsEnabled.Value));
    }

    private static string Save(object profile)
    {
        string file = Path.GetTempFileName();
        try
        {
            ConfigHelper.WriteObject(file, profile);
            return ConfigHelper.ReadObject(file);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public void FreshInstallOmitsLegacySettings()
    {
        var saved = JObject.Parse(Upgrade(null));
        Assert.IsFalse(saved.SelectTokens("$..IsPlotSlidingWindowEnabled").Any());
        Assert.AreEqual(1, saved.SelectTokens("$..ToggleDesignMode").Count());
        Assert.AreEqual(1, saved.SelectTokens("$..HideWhenUnfocus").Count());
        Assert.IsNull(saved["Client"]!["SupporterSecretToken"]);
        Assert.IsNull(saved["Client"]!["EnableAutoUpdate"]);
    }

    private static string Upgrade(string? input)
    {
        string file = Path.GetTempFileName();
        try
        {
            if (input is null)
                File.Delete(file);
            else
                File.WriteAllText(file, input);
            new ClientConfigMigrationInitializer().InitializeFile(file);
            return File.ReadAllText(file);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [TestMethod]
    public void OriginalOverlaySettingsMoveToGlobalOverlayOnly()
    {
        var saved = JObject.Parse(Upgrade("""
            {"Version":0,"Overlay":{"ToggleDesignMode":{"KeyCombo":"F8"},"HideWhenUnfocus":true}}
            """));
        Assert.AreEqual("F8", (string)saved.SelectToken("Overlay.ToggleDesignMode.KeyCombo")!);
        Assert.IsTrue((bool)saved.SelectToken("Overlay.HideWhenUnfocus")!);
        Assert.AreEqual(1, saved.SelectTokens("$..ToggleDesignMode").Count());
        Assert.AreEqual(1, saved.SelectTokens("$..HideWhenUnfocus").Count());
    }

    [TestMethod]
    [DataRow(3)]
    [DataRow(4)]
    public void OfflineProfileRoundTripsWithoutRetiredKeys(int version)
    {
        string input = """
            {"Version":VERSION,
             "Client":{"Language":"zh-cn.xml","Themes":["night"],"EnableAutoUpdate":true,"SupporterSecretToken":"obsolete"},
             "Overlay":{"HideWhenUnfocus":true},"Development":{"IsRenderTimeEnabled":true},
             "Rise":{"Overlay":{"DamageMeterWidget":{"Enabled":false,"IsPlotSlidingWindowEnabled":true}}},
             "World":{"Overlay":{"DamageMeterWidget":{"IsPlotSlidingWindowEnabled":false}}}}
            """.Replace("VERSION", version.ToString());
        var profile = new V5Config();
        JsonProvider.Populate(Upgrade(input), profile);
        string saved = Save(profile);
        Assert.IsFalse(saved.Contains("SupporterSecretToken"));
        Assert.IsFalse(saved.Contains("EnableAutoUpdate"));
        Assert.IsFalse(saved.Contains("IsPlotSlidingWindowEnabled"));
        var loaded = new V5Config();
        JsonProvider.Populate(saved, loaded);
        Assert.AreEqual("zh-cn.xml", loaded.Client.Language.Current);
        Assert.AreEqual("night", loaded.Client.Themes.Single());
        Assert.IsTrue(loaded.Overlay.HideWhenUnfocus.Value);
        Assert.IsTrue(loaded.Development.IsRenderTimeEnabled.Value);
        Assert.IsFalse(loaded.Rise.Overlay.DamageMeterWidget.Enabled.Value);
        Assert.AreEqual(version == 3 ? DamagePlotStrategy.MovingAverageDamagePerSecond : DamagePlotStrategy.DamagePerSecond,
            loaded.Rise.Overlay.DamageMeterWidget.DamagePlotStrategy.Value);
        Assert.AreEqual(DamagePlotStrategy.DamagePerSecond, loaded.World.Overlay.DamageMeterWidget.DamagePlotStrategy.Value);
    }
}
