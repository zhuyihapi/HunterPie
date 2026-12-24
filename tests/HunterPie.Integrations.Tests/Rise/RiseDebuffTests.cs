using HunterPie.Core.Domain.Mapper.Internal;
using HunterPie.Core.Game.Data.Definitions;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Entity.Enums;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Xml;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class RiseDebuffTests
{
    private static XmlElement Parse(string xml)
    {
        var document = new XmlDocument();
        document.LoadXml(xml);
        return document.DocumentElement!;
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
