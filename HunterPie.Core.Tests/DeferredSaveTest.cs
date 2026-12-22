using HunterPie.Core.Client;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Threading;

namespace HunterPie.Core.Tests;

[TestClass]
public class DeferredSaveTest
{
    [TestMethod]
    public void BurstCoalescesAndExplicitFlushInvalidatesTimer()
    {
        int count = 0, other = 0, current = 0, saved = 0;
        using var first = new DeferredSave(() =>
        {
            saved = current;
            Interlocked.Increment(ref count);
        }, new object());
        using var second = new DeferredSave(() => Interlocked.Increment(ref other), new object());
        second.Request();
        for (int i = 1; i <= 233; i++)
        {
            current = i;
            first.Request();
        }
        Assert.AreEqual(0, count);
        second.SaveNow();
        Assert.AreEqual(1, other);
        Assert.IsTrue(SpinWait.SpinUntil(() => Volatile.Read(ref count) == 1, 3000));
        Assert.AreEqual(233, saved);
        Assert.AreEqual(1, other);
        Assert.IsFalse(first.Pending);
    }

    [TestMethod]
    public void WritesOnlyChangedContentAndReportsFailures()
    {
        string file = Path.GetTempFileName();
        try
        {
            Assert.IsTrue(ConfigHelper.TryWriteObject(file, new { X = 1 }));
            Assert.IsFalse(ConfigHelper.TryWriteObject(file, new { X = 1 }));
            using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.IsFalse(ConfigHelper.TryWriteObject(file, new { X = 2 }));
            Assert.IsTrue(ConfigHelper.TryWriteObject(file, new { X = 2 }));
            StringAssert.Contains(File.ReadAllText(file), "2");
        }
        finally
        {
            File.Delete(file);
        }
    }
}
