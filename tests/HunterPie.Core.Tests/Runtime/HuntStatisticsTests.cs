using HunterPie.Core.Native.IPC.Handlers.Internal.Damage;
using HunterPie.Core.Native.IPC.Handlers.Internal.Damage.Models;
using HunterPie.Core.Native.IPC.Models.Common;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO;

namespace HunterPie.Core.Tests.Runtime;

[TestClass]
[DoNotParallelize]
public class HuntStatisticsTests
{
    private const long Target = 0x1_2345_6789;

    // Independent Windows x64 fixture from DamageMessageHandler.h, Messages.h and damage.h.
    // Use the last slot to detect truncation or a change in the native entity stride.
    private static byte[] Packet(float raw)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(2); // GET_HUNT_STATISTICS
        writer.Write(1); // version
        writer.Write(Target);
        writer.Write(new byte[9 * 24]);
        writer.Write(Target);
        writer.Write(9);
        writer.Write(2); // PET
        writer.Write(raw);
        writer.Write(12.5f);
        return buffer.ToArray();
    }

    [TestMethod]
    public void NativeDamageUpdatesKeepTargetAndSourceAndSuppressDuplicateSnapshots()
    {
        var handler = new DamageMessageHandler();
        var updates = new List<ResponseDamageMessage>();
        void Receive(object? sender, ResponseDamageMessage data)
        {
            if (ReferenceEquals(handler, sender))
                updates.Add(data);
        }

        DamageMessageHandler.OnReceived += Receive;
        try
        {
            handler.Handle(Packet(40));
            handler.Handle(Packet(40));
            handler.Handle(Packet(80));
        }
        finally
        {
            DamageMessageHandler.OnReceived -= Receive;
        }

        Assert.AreEqual(2, updates.Count);
        Assert.AreEqual(handler.Type, updates[0].Header.Type);
        Assert.AreEqual(handler.Version, updates[0].Header.Version);
        Assert.AreEqual(Target, updates[0].Target.ToInt64());
        Assert.AreEqual(40f, updates[0].Entities[9].RawDamage);
        var pet = updates[1].Entities[9];
        Assert.AreEqual(Target, pet.Target);
        Assert.AreEqual(9, pet.Entity.Index);
        Assert.AreEqual(EntityType.PET, pet.Entity.Type);
        Assert.AreEqual(80f, pet.RawDamage);
        Assert.AreEqual(12.5f, pet.ElementalDamage);
    }
}
