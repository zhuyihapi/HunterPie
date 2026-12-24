using HunterPie.Core.Game.Data.Definitions;
using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Integrations.Datasources.MonsterHunterWorld.Definitions;
using HunterPie.Integrations.Datasources.MonsterHunterWorld.Entity.Enemy;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class WorldMonsterPartTests
{
    private static MHWMonsterPart CreateHorn() => new(new MonsterPartDefinition
    {
        String = "Horn",
        TenderizeIds = [],
        BreakThresholds = [2, 5]
    });

    [TestMethod]
    public void FirstBreakNotifiesObserversOfNextStageAndCount()
    {
        using var part = CreateHorn();
        part.Update(new MHWMonsterPartStructure { Counter = 1, MaxHealth = 100, Health = 25 });

        (float, float) progress = default;
        int count = 0;
        void RecordHealth(object? sender, IMonsterPart value) => progress = (value.Health, value.MaxHealth);
        void RecordCount(object? sender, IMonsterPart value) => count = value.Count;

        part.OnHealthUpdate += RecordHealth;
        part.OnBreakCountUpdate += RecordCount;
        try
        {
            part.Update(new MHWMonsterPartStructure { Counter = 2, MaxHealth = 100, Health = 100 });
            Assert.AreEqual((300f, 500f), progress);
            Assert.AreEqual(2, count);
        }
        finally
        {
            part.OnHealthUpdate -= RecordHealth;
            part.OnBreakCountUpdate -= RecordCount;
        }
    }

    [TestMethod]
    public void FlinchResetPreservesBreakProgressAndBreakAdvancesThreshold()
    {
        using var part = CreateHorn();

        part.Update(new MHWMonsterPartStructure { Counter = 0, MaxHealth = 100, Health = 25 });
        Assert.AreEqual(25f, part.Flinch);
        Assert.AreEqual(100f, part.MaxFlinch);
        Assert.AreEqual(125f, part.Health);
        Assert.AreEqual(200f, part.MaxHealth);

        part.Update(new MHWMonsterPartStructure { Counter = 1, MaxHealth = 100, Health = 100 });
        Assert.AreEqual(100f, part.Flinch);
        Assert.AreEqual(100f, part.MaxFlinch);
        Assert.AreEqual(100f, part.Health);
        Assert.AreEqual(200f, part.MaxHealth);

        // The first break leaves three full cycles until the next break.
        part.Update(new MHWMonsterPartStructure { Counter = 2, MaxHealth = 100, Health = 100 });
        Assert.AreEqual(100f, part.Flinch);
        Assert.AreEqual(100f, part.MaxFlinch);
        Assert.AreEqual(300f, part.Health);
        Assert.AreEqual(500f, part.MaxHealth);

        part.Update(new MHWMonsterPartStructure { Counter = 2, MaxHealth = 100, Health = 60 });
        Assert.AreEqual(60f, part.Flinch);
        Assert.AreEqual(100f, part.MaxFlinch);
        Assert.AreEqual(260f, part.Health);
        Assert.AreEqual(500f, part.MaxHealth);
    }
}
