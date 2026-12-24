using HunterPie.Core.Game.Entity.Party;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Native.IPC.Models.Common;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Definitions;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Entity.Party;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class RisePartyTests
{
    // Native pet indices for owners 0 and 1 (src/HunterPie.Native/Games/Rise/Damage/hooks.cpp, lines 45–47).
    private const int MioPetIndex = 5;
    private const int AkiPetIndex = 6;

    private static MHRPartyMemberData Hunter(string name, int slot) => new()
    {
        Index = slot,
        Slot = slot,
        Name = name,
        WeaponId = default,
        HighRank = 10,
        MasterRank = 0,
        IsMyself = false,
        MemberType = MemberType.Player,
        Status = null
    };

    private static EntityDamageData Hit(EntityType type, int index, int raw, int elemental = 0) => new()
    {
        Entity = new() { Index = index, Type = type },
        RawDamage = raw,
        ElementalDamage = elemental
    };

    private static IPartyMember Find(MHRParty party, string name, MemberType type) =>
        party.Members.Single(member => member.Name == name && member.Type == type);

    [TestMethod]
    public void CumulativeDamageSkipsReplayAndRefreshesOnNextHit()
    {
        using MHRParty party = new();
        party.Update(Hunter("Aki", 1));
        var player = Find(party, "Aki", MemberType.Player);
        var pet = Find(party, "Aki", MemberType.Pet);
        List<int> refreshes = new();
        void RecordDamage(object? sender, IPartyMember member) => refreshes.Add(member.Damage);

        player.OnDamageDealt += RecordDamage;
        try
        {
            var snapshot = Hit(EntityType.PLAYER, 1, 40, 12);
            party.Update(snapshot);
            party.Update(Hit(EntityType.PET, AkiPetIndex, 9));
            Assert.AreEqual(52, player.Damage);
            Assert.AreEqual(9, pet.Damage);
            CollectionAssert.AreEqual(new[] { 52 }, refreshes);

            party.Update(snapshot);
            Assert.AreEqual(52, player.Damage);
            CollectionAssert.AreEqual(new[] { 52 }, refreshes);

            party.Update(Hit(EntityType.PLAYER, 1, 58, 12));
            Assert.AreEqual(70, player.Damage);
            Assert.AreEqual(9, pet.Damage);
            CollectionAssert.AreEqual(new[] { 52, 70 }, refreshes);
        }
        finally
        {
            player.OnDamageDealt -= RecordDamage;
            party.Clear();
        }
    }

    [TestMethod]
    public void LeavingPairIsReportedAndOtherPairKeepsDamageAcrossSlotReuse()
    {
        using MHRParty party = new();
        List<(string, MemberType)> departures = new();
        void RecordLeave(object? sender, IPartyMember member) => departures.Add((member.Name, member.Type));

        party.OnMemberLeave += RecordLeave;
        try
        {
            party.Update(Hunter("Mio", 0));
            party.Update(Hunter("Aki", 1));
            party.Update(Hit(EntityType.PLAYER, 0, 31));
            party.Update(Hit(EntityType.PET, MioPetIndex, 4));
            party.Update(Hit(EntityType.PLAYER, 1, 52));
            party.Update(Hit(EntityType.PET, AkiPetIndex, 9));
            Assert.AreEqual(31, Find(party, "Mio", MemberType.Player).Damage);
            Assert.AreEqual(4, Find(party, "Mio", MemberType.Pet).Damage);
            Assert.AreEqual(52, Find(party, "Aki", MemberType.Player).Damage);
            Assert.AreEqual(9, Find(party, "Aki", MemberType.Pet).Damage);

            party.Remove(0);
            CollectionAssert.AreEquivalent(new[] { ("Mio", MemberType.Player), ("Mio", MemberType.Pet) }, departures);
            Assert.AreEqual(2, party.Members.Count);
            Assert.IsFalse(party.Members.Any(member => member.Name == "Mio"));

            party.Update(Hunter("Ren", 0));
            Assert.AreEqual(4, party.Members.Count);
            Assert.AreEqual(0, Find(party, "Ren", MemberType.Player).Damage);
            Assert.AreEqual(0, Find(party, "Ren", MemberType.Pet).Damage);
            Assert.AreEqual(52, Find(party, "Aki", MemberType.Player).Damage);
            Assert.AreEqual(9, Find(party, "Aki", MemberType.Pet).Damage);
        }
        finally
        {
            party.OnMemberLeave -= RecordLeave;
            party.Clear();
        }
    }

    [TestMethod]
    public void OccupiedSlotReplacementStartsCleanAndAcceptsFreshDamage()
    {
        using MHRParty party = new();
        try
        {
            party.Update(Hunter("Aki", 1));
            party.Update(Hit(EntityType.PLAYER, 1, 52));
            party.Update(Hit(EntityType.PET, AkiPetIndex, 9));

            party.Update(Hunter("Ren", 1));
            Assert.AreEqual(2, party.Members.Count);
            Assert.AreEqual(0, Find(party, "Ren", MemberType.Player).Damage);
            Assert.AreEqual(0, Find(party, "Ren", MemberType.Pet).Damage);

            party.Update(Hit(EntityType.PLAYER, 1, 16));
            Assert.AreEqual(16, Find(party, "Ren", MemberType.Player).Damage);
            Assert.AreEqual(0, Find(party, "Ren", MemberType.Pet).Damage);
        }
        finally
        {
            party.Clear();
        }
    }
}
