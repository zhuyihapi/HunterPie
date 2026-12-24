using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration;
using HunterPie.Core.Client.Configuration.Overlay;
using HunterPie.Core.Client.Observer;
using HunterPie.Core.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;

namespace HunterPie.Core.Tests.Client;

[TestClass]
public class OverlaySettingsTests
{
    [TestMethod]
    public void SavedLayoutRestoresIndependentWidgetsAndCustomTray()
    {
        var settings = new OverlayConfig();
        settings.BossesWidget.Position.X = -480;
        settings.DamageMeterWidget.Scale.Current = 1.5;
        var tray = new AbnormalityWidgetConfig();
        tray.Name.Value = "狩猎效果";
        tray.AllowedAbnormalities.Add("ABN_FIRE");
        settings.AbnormalityTray.Trays.Trays.Add(tray);

        var restored = new OverlayConfig();
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(folder.FullName, "overlay.json");
            // A shorter save must replace the entire previous document, with no stale tail.
            var removed = new AbnormalityWidgetConfig();
            settings.AbnormalityTray.Trays.Trays.Add(removed);
            Assert.IsTrue(ConfigHelper.TryWriteObject(path, settings));
            settings.AbnormalityTray.Trays.Trays.Remove(removed);
            Assert.IsTrue(ConfigHelper.TryWriteObject(path, settings));
            JsonProvider.Populate(ConfigHelper.ReadObject(path), restored);
        }
        finally
        {
            folder.Delete(recursive: true);
        }

        Assert.AreEqual(-480d, restored.BossesWidget.Position.X);
        Assert.AreEqual(1.5, restored.DamageMeterWidget.Scale.Current);
        var savedTray = restored.AbnormalityTray.Trays.Trays.Single();
        Assert.AreEqual("狩猎效果", savedTray.Name.Value);
        Assert.AreEqual("ABN_FIRE", savedTray.AllowedAbnormalities.Single());
    }

    [TestMethod]
    public void PartialReloadKeepsUnspecifiedValuesAndClampsScaleToCurrentLimits()
    {
        var settings = new OverlayConfig();
        var widget = settings.BossesWidget;
        widget.Position.Y = 315;
        widget.Enabled.Value = false;
        var scale = widget.Scale;
        double max = scale.Max;

        JsonProvider.Populate("""
            {"BossesWidget":{"Position":{"X":145},"Enabled":null,"Scale":999,"OldOption":true}}
            """, settings);

        Assert.AreEqual(145d, settings.BossesWidget.Position.X);
        Assert.AreEqual(315d, settings.BossesWidget.Position.Y);
        Assert.IsFalse(settings.BossesWidget.Enabled.Value);
        Assert.AreSame(scale, settings.BossesWidget.Scale);
        Assert.AreEqual(max, scale.Current);
    }

    [TestMethod]
    public void AutosaveFollowsTrayReplacementAndStopsTrackingRemovedTrays()
    {
        var settings = new OverlayConfig();
        var trays = settings.AbnormalityTray.Trays.Trays;
        var original = new AbnormalityWidgetConfig();
        trays.Add(original);
        bool dirty = false;
        ConfigurationBinder.Bind(settings, () => dirty = true);

        original.Position.X += 5;
        Assert.IsTrue(dirty, "Moving an existing tray should mark the layout dirty.");

        var replacement = new AbnormalityWidgetConfig();
        trays[0] = replacement;
        dirty = false;
        original.Name.Value = "Detached";
        Assert.IsFalse(dirty, "The old tray is no longer in the layout.");

        replacement.AllowedAbnormalities.Add("ABN_FIRE");
        Assert.IsTrue(dirty, "The new tray's filter should participate in autosave.");

        trays.Remove(replacement);
        dirty = false;
        replacement.Position.X += 5;
        Assert.IsFalse(dirty, "Moving a removed tray should not trigger a save.");
    }
}
