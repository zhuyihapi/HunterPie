using HunterPie.TestSupport;
using HunterPie.Core.Client.Configuration.Games;
using HunterPie.Core.Client.Configuration.Overlay.Monster;
using HunterPie.Core.Game.Data.Definitions;
using HunterPie.Core.Json;
using HunterPie.Core.Settings.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests.Converters;

[TestClass]
public class MonsterFilterReloadTests
{
    [TestMethod]
    public void RepeatedReloadReplacesDefaultsAndDeduplicatesSelectionsInPlace()
    {
        var settings = new MonsterDetailsConfiguration();
        var boundGroups = settings.AllowedPartGroups;
        const string json = """{"AllowedPartGroups":["Head","Tail","Head"]}""";

        JsonConvert.PopulateObject(json, settings);
        JsonConvert.PopulateObject(json, settings);

        Assert.AreSame(boundGroups, settings.AllowedPartGroups);
        Assert.IsTrue(boundGroups.SetEquals(new[] { PartGroupType.Head, PartGroupType.Tail }));
        Assert.AreEqual(2, boundGroups.Count);
    }

    [TestMethod]
    public void EmptySelectionClearsFiltersWhileNullPreservesThem()
    {
        var settings = new MonsterDetailsConfiguration();
        settings.AllowedAilments.Add(3);

        JsonConvert.PopulateObject("""{"AllowedAilments":null}""", settings);
        Assert.IsTrue(settings.AllowedAilments.Contains(3));

        JsonConvert.PopulateObject("""{"AllowedAilments":[]}""", settings);
        Assert.IsFalse(settings.AllowedAilments.Any());
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task ClientReloadKeepsAilmentsForNullAndClearsThemForEmptyArray()
    {
        await ProductionMappers.EnsureInitializedAsync();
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

    [TestMethod]
    public void SavedFiltersRoundTripWithoutRestoringUnselectedDefaults()
    {
        var settings = new MonsterDetailsConfiguration();
        settings.AllowedPartGroups.Clear();
        settings.AllowedPartGroups.Add(PartGroupType.Wings);
        settings.AllowedAilments.Add(7);

        string json = JsonConvert.SerializeObject(settings);
        var restored = JsonConvert.DeserializeObject<MonsterDetailsConfiguration>(json)!;

        Assert.AreEqual(PartGroupType.Wings, restored.AllowedPartGroups.Single());
        Assert.AreEqual(7, restored.AllowedAilments.Single());
    }

    [TestMethod]
    public void ResizingPartListUpdatesRetainedToggleWithoutBreakingItsBinding()
    {
        var monster = new MonsterConfiguration
        {
            Id = 1,
            Parts = [new MonsterPartConfiguration { Id = 2, StringId = "PART_HEAD" }],
            Ailments = []
        };
        var parts = monster.Parts;
        var toggle = parts[0].IsEnabled;
        var observed = new List<bool>();
        toggle.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(toggle.Value))
                observed.Add(toggle.Value);
        };

        JsonConvert.PopulateObject("""
            {"Parts":[{"Id":2,"IsEnabled":false},{"Id":3,"IsEnabled":true}]}
            """, monster);

        Assert.AreSame(parts, monster.Parts);
        Assert.AreEqual(2, parts.Count);
        Assert.AreEqual(3, parts[1].Id);
        Assert.AreSame(toggle, parts[0].IsEnabled);
        Assert.IsFalse(toggle.Value);

        JsonConvert.PopulateObject("""{"Parts":[{"Id":2,"IsEnabled":true}]}""", monster);

        Assert.AreSame(toggle, monster.Parts.Single().IsEnabled);
        Assert.IsTrue(toggle.Value);
        CollectionAssert.AreEqual(new[] { false, true }, observed);
    }
}
