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
using System.Xml.Linq;

namespace HunterPie.Tests;

[TestClass]
public class OfflineProfileTests
{
    [TestMethod]
    public void AllocationPreferenceSurvivesTheMoveToClientSettings()
    {
        var config = new V5Config();
        var preference = config.Client.ProfileAllocationsOnDebugStart;
        Assert.IsTrue(preference.Value);
        JsonProvider.Populate("""{"Development":{"ProfileAllocationsOnDebugStart":false}}""", config);
        Assert.IsFalse(preference.Value);

        string saved = Save(config);
        var json = JObject.Parse(saved);
        Assert.IsFalse(json["Client"]!["ProfileAllocationsOnDebugStart"]!.Value<bool>());
        Assert.IsNull(json["Development"]!["ProfileAllocationsOnDebugStart"]);
        preference.Value = true;
        JsonProvider.Populate(saved, config);
        Assert.AreSame(preference, config.Client.ProfileAllocationsOnDebugStart);
        Assert.IsFalse(preference.Value);
    }

    [TestMethod]
    public void HudTraceIsOptInAndSurvivesReload()
    {
        var config = new V5Config();
        var trace = config.Client.TraceHudGaps;
        Assert.IsFalse(trace.Value);
        trace.Value = true;
        string saved = Save(config);
        trace.Value = false;
        JsonProvider.Populate(saved, config);
        Assert.AreSame(trace, config.Client.TraceHudGaps);
        Assert.IsTrue(trace.Value);
        Assert.IsTrue(config.Client.ProfileAllocationsOnDebugStart.Value);
    }

    [TestMethod]
    public void ShippedSettingsCanBeMergedIntoEnglishCatalog()
    {
        static string[] Settings(string file) => XDocument.Load(file).Root!
            .Element("Client")!.Element("Settings")!.Elements("Setting")
            .Select(setting => setting.Attribute("Id")!.Value).ToArray();

        string folder = ClientInfo.LanguagesPath;
        string[] english = Settings(Path.Combine(folder, "en-us.xml"));
        string[] traditional = Settings(Path.Combine(folder, "zh-tw.xml"));
        CollectionAssert.Contains(traditional, "OVERLAY_ENABLED_STRING");
        CollectionAssert.Contains(traditional, "OVERLAY_HIDE_WHEN_GAME_UNFOCUS_STRING");
        CollectionAssert.Contains(traditional, "RENDERING_STRATEGY_STRING");

        foreach (string file in Directory.EnumerateFiles(folder, "*.xml"))
        {
            var settings = XDocument.Load(file).Root!.Element("Client")!.Element("Settings")!.Elements("Setting");
            foreach (string id in new[] { "DEV_PROFILE_ALLOCATIONS_ON_DEBUG_START", "DEV_TRACE_HUD_GAPS" })
            {
                var setting = settings.Single(s => s.Attribute("Id")!.Value == id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(setting.Attribute("String")?.Value));
                Assert.IsFalse(string.IsNullOrWhiteSpace(setting.Attribute("Description")?.Value));
            }
            foreach (string id in new[] { "DEV_HUD_TRACE_ON", "DEV_HUD_TRACE_OFF", "DEV_HUD_TRACE_OVERRIDE",
                         "DEV_ALLOCATIONS_ON", "DEV_ALLOCATIONS_OFF" })
                Assert.IsFalse(string.IsNullOrWhiteSpace(settings.Single(s => s.Attribute("Id")!.Value == id)
                    .Attribute("String")?.Value));
            string[] unmatched = Settings(file).Except(english).ToArray();
            Assert.AreEqual(0, unmatched.Length, $"{Path.GetFileName(file)}: {string.Join(", ", unmatched)}");
        }
    }

    [TestMethod]
    public void FeatureFlagsIgnoreRetiredEntriesOnLoadAndReload()
    {
        var flags = new DefaultFeatureFlags();
        string[] keys = ["feature_enable_native_logger", "feature_enable_metrics_widget", "feature_enable_advanced_dev"];
        CollectionAssert.AreEquivalent(keys, flags.Flags.Keys.ToArray());
        Assert.IsTrue(flags.Flags.Values.All(flag => !flag.IsEnabled.Value));

        const string metricsKey = "feature_enable_metrics_widget";
        var metrics = flags.Flags[metricsKey].IsEnabled;
        var legacy = JObject.Parse(Save(flags.Flags));
        foreach (string key in keys)
            legacy[key]!["IsEnabled"] = true;
        legacy["feature_enable_in_app_notifications"] = legacy[keys[0]]!.DeepClone();
        legacy["feature_enable_rise_dps"] = legacy[keys[1]]!.DeepClone();
        JsonProvider.Populate(legacy.ToString(), flags);
        Assert.IsTrue(metrics.Value);

        legacy[metricsKey]!["IsEnabled"] = false;
        JsonProvider.Populate(legacy.ToString(), flags);
        Assert.AreSame(metrics, flags.Flags[metricsKey].IsEnabled);
        Assert.IsFalse(metrics.Value);
        string saved = Save(flags);
        CollectionAssert.AreEquivalent(keys, JObject.Parse(saved).Properties().Select(p => p.Name).ToArray());
        var loaded = new DefaultFeatureFlags();
        JsonProvider.Populate(saved, loaded);
        foreach (string key in keys)
            Assert.AreEqual(key != metricsKey, loaded.Flags[key].IsEnabled.Value, key);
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
