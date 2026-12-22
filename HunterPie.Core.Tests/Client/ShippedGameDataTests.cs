using HunterPie.Core.Client.Configuration.Enums;
using HunterPie.Core.Client.Configuration.Games;
using HunterPie.Core.Game.Data.Definitions;
using HunterPie.Core.Game.Data.Repository;
using HunterPie.Internal.Initializers;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace HunterPie.Core.Tests.Client;

[TestClass]
[DoNotParallelize]
public class ShippedGameDataTests
{
    // Use production registrations once, before the repositories cache their first lookup.
    [ClassInitialize]
    public static Task Initialize(TestContext _) => new MapperFactoryInitializer().Init();

    [TestMethod]
    public void SameMonsterIdUsesEachGamesPartsAndCaptureRules()
    {
        static MonsterDefinition Load(GameType game) =>
            MonsterRepository.FindBy(game, 1) ?? throw new AssertFailedException($"Missing monster 1 in {game}.");

        var world = Load(GameType.World);
        Assert.IsTrue(world.Capture > 0);
        Assert.IsTrue(world.Parts.Any(p => p.Group == PartGroupType.Tail && p.IsSeverable));
        Assert.IsTrue(Load(GameType.Rise).IsNotCapturable);
        Assert.IsTrue(Load(GameType.Wilds).Parts.Any(p => p.Group == PartGroupType.Neck));
    }

    [DataTestMethod]
    [DataRow(GameType.World, 1)]
    [DataRow(GameType.Rise, 4)]
    [DataRow(GameType.Wilds, 3)]
    public void NewOverlayAllowsTheGamesPoisonEffect(GameType game, int poisonId)
    {
        var poison = MonsterAilmentRepository.FindBy(game, poisonId);
        Assert.AreEqual("AILMENT_POISON", poison?.String);

        GameConfig settings = game switch
        {
            GameType.World => new MHWConfig(),
            GameType.Rise => new MHRConfig(),
            GameType.Wilds => new MHWildsConfig(),
            _ => throw new ArgumentOutOfRangeException(nameof(game))
        };

        var allowed = settings.Overlay.BossesWidget.Details.AllowedAilments;
        Assert.IsTrue(allowed.Contains(poisonId));
        Assert.IsTrue(allowed.IsSupersetOf(MonsterAilmentRepository.FindAllBy(game).Select(a => a.Id)),
            $"A new {game} overlay should not silently filter out supported ailments.");
    }

    [TestMethod]
    public void WildsPreservesDistinctEffectsWithTheSameLocalizationKey()
    {
        var settings = new MHWildsConfig();
        var allowed = settings.Overlay.BossesWidget.Details.AllowedAilments;
        var effects = MonsterAilmentRepository.FindAllBy(GameType.Wilds)
            .Where(effect => effect.String == "AILMENT_POISON")
            .Select(effect => effect.Id)
            .ToArray();

        Assert.IsTrue(effects.Distinct().Count() >= 2);
        Assert.IsTrue(allowed.IsSupersetOf(effects));
    }
}
