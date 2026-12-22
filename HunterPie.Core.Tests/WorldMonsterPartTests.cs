using HunterPie.Core.Game.Data.Definitions;
using HunterPie.Integrations.Datasources.MonsterHunterWorld.Definitions;
using HunterPie.Integrations.Datasources.MonsterHunterWorld.Entity.Enemy;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HunterPie.Core.Tests;

[TestClass]
public class WorldMonsterPartTests
{
    [TestMethod]
    public void FlinchResetPreservesBreakProgressAndBreakAdvancesThreshold()
    {
        using MHWMonsterPart part = new(new MonsterPartDefinition
        {
            String = "Horn",
            TenderizeIds = [],
            BreakThresholds = [2, 5]
        });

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
    }
}
