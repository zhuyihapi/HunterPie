using HunterPie.Core.Domain.Mapper.Internal;
using HunterPie.Core.Game.Data.Definitions;
using HunterPie.Core.Game.Data.Repository;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Entity.Enums;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Xml;

namespace HunterPie.Core.Tests.Domain.Mapper;

[TestClass]
public class GameDefinitionTests
{
    private static XmlElement Parse(string xml)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        return document.DocumentElement!;
    }

    [DataTestMethod]
    [DataRow("PART_JAW", PartGroupType.Head)]
    [DataRow("PART_ANTLERS", PartGroupType.Horn)]
    [DataRow("PART_THROAT", PartGroupType.Neck)]
    [DataRow("PART_BACK", PartGroupType.Body)]
    [DataRow("PART_R_WING", PartGroupType.Wings)]
    [DataRow("PART_L_FORELEG", PartGroupType.Arms)]
    [DataRow("PART_L_H_LEG", PartGroupType.Legs)]
    [DataRow("PART_TAIL_TIP", PartGroupType.Tail)]
    [DataRow("PART_KNOCKDOWN", PartGroupType.Special)]
    [DataRow("PART_UNKNOWN", PartGroupType.Misc)]
    public void PartAliasesUseTheExpectedOverlayFilter(string key, PartGroupType expected)
    {
        Assert.AreEqual<PartGroupType?>(expected, MonsterPartRepository.FindBy(key));
    }

    [TestMethod]
    public void PartPreservesTenderizeTargetsAndValidBreaksInSourceOrder()
    {
        var node = Parse("""
            <Part Id="2" String="PART_TAIL" TenderizeIds="0,4" IsSeverable="True">
                <Break Threshold="5"/>
                <Other Threshold="7"/>
                <Break Threshold="invalid"/>
                <Break/>
                <Break Threshold="2"/>
            </Part>
            """);

        var part = new XmlNodeToMonsterPartDefinitionMapper().Map(node);

        Assert.AreEqual(2, part.Id);
        Assert.AreEqual(PartGroupType.Tail, part.Group);
        Assert.IsTrue(part.IsSeverable);
        CollectionAssert.AreEqual(new uint[] { 0, 4 }, part.TenderizeIds);
        CollectionAssert.AreEqual(new[] { 5, 2 }, part.BreakThresholds.ToArray());
    }

    [TestMethod]
    public void MinimalPartHasNoOptionalDamageMechanics()
    {
        var part = new XmlNodeToMonsterPartDefinitionMapper().Map(Parse("<Part String='PART_BODY'/>"));
        Assert.IsFalse(part.IsSeverable);
        Assert.AreEqual(0, part.TenderizeIds.Length);
        Assert.AreEqual(0, part.BreakThresholds.Count);
    }

    [TestMethod]
    public void InvalidTenderizeTargetRejectsTheWholeList()
    {
        var node = Parse("<Part String='PART_HEAD' TenderizeIds='0,bad,4'/>");
        Assert.ThrowsException<FormatException>(() => new XmlNodeToMonsterPartDefinitionMapper().Map(node));
    }

    [DataTestMethod]
    [DataRow(0, "AILMENT_POISON", false)]
    [DataRow(-1, "AILMENT_POISON", true)]
    [DataRow(1, "UNKNOWN", true)]
    public void AilmentRequiresNonNegativeIdAndLocalizationKey(int id, string key, bool unknown)
    {
        var node = Parse($"<Ailment Id='{id}' String='{key}'/>");
        var ailment = new XmlNodeToAilmentDefinitionMapper().Map(node);
        Assert.AreEqual(unknown, ailment.IsUnknown);
    }

    [TestMethod]
    public void LegacyAbnormalityUsesParentGroupAndHexIdAsOffset()
    {
        var node = Parse("<Buffs><Abnormality Id='1A'/></Buffs>").FirstChild!;
        var effect = new XmlNodeToAbnormalityDefinitionMapper().Map(node);

        Assert.AreEqual("Buffs_1A", effect.Id);
        Assert.AreEqual("Buffs", effect.Category);
        Assert.AreEqual(26, effect.Offset);
        Assert.IsTrue(effect.HasMaxTimer);
        Assert.IsNull(effect.Flag);
    }

    [TestMethod]
    public void RiseDebuffKeepsStableIdAndDecodesHexAddressesButDecimalValues()
    {
        var node = Parse("""
            <Debuffs>
                <Abnormality Id="ABN_FIRE" Category="Blight" Offset="20" DependsOn="1F"
                    WithValue="10" FlagType="RiseDebuff" Flag="FireBlight" HasMaxTimer="False"/>
            </Debuffs>
            """).FirstChild!;
        var effect = new XmlNodeToAbnormalityDefinitionMapper(new MHRAbnormalityFlagTypeParser()).Map(node);

        Assert.AreEqual("ABN_FIRE", effect.Id);
        Assert.AreEqual("Debuffs", effect.Group);
        Assert.AreEqual("Blight", effect.Category);
        Assert.AreEqual(32, effect.Offset);
        Assert.AreEqual(31, effect.DependsOn);
        Assert.AreEqual(10, effect.WithValue);
        Assert.IsFalse(effect.HasMaxTimer);
        Assert.AreEqual(DebuffConditions.FireBlight, effect.GetFlagAs<DebuffConditions>());
    }
}
