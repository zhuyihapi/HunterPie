using HunterPie.Core.Game.Entity.Party;
using HunterPie.Core.Game.Enums;
using HunterPie.Core.Native.IPC.Models.Common;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Definitions;
using HunterPie.Integrations.Datasources.MonsterHunterRise.Entity.Party;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace HunterPie.Core.Tests;

[TestClass]
public class RisePartyTests
{
    [TestMethod]
    public void CumulativeDamageStaysWithHunterAndPetUntilTheyLeave()
    {
        using MHRParty party = new();
        MHRPartyMemberData hunter = new()
        {
            Index = 1,
            Slot = 1,
            Name = "Aki",
            WeaponId = default,
            HighRank = 10,
            MasterRank = 0,
            IsMyself = false,
            MemberType = MemberType.Player,
            Status = null
        };

        try
        {
            party.Update(hunter);
            EntityDamageData snapshot = new()
            {
                Entity = new() { Index = hunter.Index, Type = EntityType.PLAYER },
                RawDamage = 40,
                ElementalDamage = 12
            };
            var player = party.Members.Single(member => member.Type == MemberType.Player);
            var pet = party.Members.Single(member => member.Type == MemberType.Pet);
            List<int> refreshes = new();
            void RecordDamage(object? sender, IPartyMember member) => refreshes.Add(member.Damage);

            player.OnDamageDealt += RecordDamage;
            try
            {
                party.Update(snapshot);
                party.Update(new EntityDamageData
                {
                    Entity = new() { Index = hunter.ToPetData().Index, Type = EntityType.PET },
                    RawDamage = 9
                });

                CollectionAssert.AreEqual(new[] { 52 }, refreshes);
                Assert.AreEqual(52, player.Damage);
                Assert.AreEqual(9, pet.Damage);

                party.Update(snapshot);
                CollectionAssert.AreEqual(new[] { 52 }, refreshes);
                Assert.AreEqual(52, player.Damage);
                Assert.AreEqual(9, pet.Damage);
            }
            finally
            {
                player.OnDamageDealt -= RecordDamage;
            }

            party.Remove(hunter.Index);
            Assert.AreEqual(0, party.Members.Count);

            party.Update(hunter with { Name = "Ren" });
            var replacements = party.Members;
            Assert.AreEqual(2, replacements.Count);
            Assert.AreEqual("Ren", replacements.Single(member => member.Type == MemberType.Player).Name);
            Assert.AreEqual("Ren", replacements.Single(member => member.Type == MemberType.Pet).Name);
            foreach (var member in replacements)
                Assert.AreEqual(0, member.Damage);
        }
        finally
        {
            party.Clear();
        }
    }
}
