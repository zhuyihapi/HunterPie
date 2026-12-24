using HunterPie.TestSupport;
using HunterPie.Core.Game.Entity.Enemy;
using HunterPie.Core.Game.Services.Monster;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HunterPie.Core.Tests.Runtime;

[TestClass]
public class MonsterNameTests
{
    [DataTestMethod]
    [DataRow(VariantType.Normal, "Rathian")]
    [DataRow(VariantType.Frenzy | VariantType.Tempered, "Tempered Frenzied Rathian")]
    [DataRow(VariantType.Frenzy | VariantType.ArchTempered, "Frenzied Rathian Arch")]
    public void DisplayNameFollowsLanguageOrderAndAffixPlacement(VariantType variant, string expected)
    {
        var catalog = new Catalog();
        var service = new MonsterVariantNameService(catalog, catalog);
        Assert.AreEqual(expected, service.GetName(7, variant).Trim());
    }

    [TestMethod]
    public void MissingTranslationStillIdentifiesMonsterAndVariant()
    {
        var catalog = new Catalog();
        string label = new MonsterVariantNameService(catalog, catalog).GetName(1234, VariantType.Tempered);
        StringAssert.Contains(label, "1234");
        StringAssert.Contains(label, "Tempered");
    }
}
