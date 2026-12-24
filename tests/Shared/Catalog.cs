using HunterPie.Core.Client.Localization;
using HunterPie.Core.Client.Localization.Entity;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Xml;

namespace HunterPie.TestSupport;

internal sealed class Catalog : ILocalizationRepository, IScopedLocalizationRepository
{
    private readonly XmlDocument _document = new();

    public Catalog()
    {
        _document.LoadXml("""
            <Strings><Monsters>
            <World><Monster Id="7" String="Test"/></World>
            <Rise><Monster Id="7" String="Test"/></Rise>
            <Variants>
                <Variant Id="FRENZIED" String="Frenzied" Order="2"/>
                <Variant Id="TEMPERED" String="Tempered" Order="1"/>
                <Variant Id="ARCH_TEMPERED" String="Arch" Affixation="Suffix"/>
            </Variants></Monsters></Strings>
            """);
    }

    public LocalizationData FindBy(string path)
    {
        var entry = (XmlElement?)_document.SelectSingleNode(path)
            ?? throw new AssertFailedException($"Unknown localization key: {path}");
        Enum.TryParse(entry.GetAttribute("Affixation"), out Affixation affix);
        short.TryParse(entry.GetAttribute("Order"), out short order);
        return new(entry.GetAttribute("String"), "", affix, order);
    }

    public LocalizationData? TryFindBy(string id) =>
        id == "7" ? new("Rathian", "", Affixation.Prefix, 0) : null;

    public bool ExistsBy(string path) => _document.SelectSingleNode(path) != null;
    public string FindStringBy(string path) => FindBy(path).String;
    public IScopedLocalizationRepository WithScope(string scope) => this;
    public LocalizationData FindByEnum<T>(T value) where T : notnull => throw new NotSupportedException();
}
