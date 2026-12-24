using HunterPie.Integrations.Datasources.MonsterHunterWilds.Entity.Game;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HunterPie.Integrations.Tests;

[TestClass]
public class MonsterCandidateCacheTest
{
    [TestMethod]
    public void RechecksNewAndTransientCandidatesAndExpiresNegativeResults()
    {
        var cache = new MonsterCandidateCache();
        cache.BeginPass(1, 0);
        Assert.IsTrue(cache.ShouldCheck(10));
        cache.Reject(10);
        Assert.IsTrue(cache.ShouldCheck(11));
        cache.BeginPass(1, 50);
        Assert.IsFalse(cache.ShouldCheck(10));
        Assert.IsTrue(cache.ShouldCheck(11));
        Assert.IsTrue(cache.ShouldCheck(12));
        cache.BeginPass(1, 199);
        Assert.IsFalse(cache.ShouldCheck(10));
        cache.BeginPass(1, 200);
        Assert.IsTrue(cache.ShouldCheck(10));
    }

    [TestMethod]
    public void ForgetMissingAddressesAndChangedLists()
    {
        var cache = new MonsterCandidateCache();
        cache.BeginPass(1, 0);
        cache.Reject(10);
        cache.BeginPass(1, 50);
        cache.BeginPass(1, 100);
        Assert.IsTrue(cache.ShouldCheck(10));
        cache.Reject(10);
        cache.BeginPass(2, 150);
        Assert.IsTrue(cache.ShouldCheck(10));
    }

    [TestMethod]
    public void StableRejectsNeedOnlyOneCheckPerWindow()
    {
        var cache = new MonsterCandidateCache();
        int checks = 0;
        for (int ms = 0; ms < 1000; ms += 50)
        {
            cache.BeginPass(1, ms);
            for (int address = 1; address <= 700; address++)
                if (cache.ShouldCheck(address))
                {
                    cache.Reject(address);
                    checks++;
                }
        }
        Assert.AreEqual(3500, checks);
    }
}
