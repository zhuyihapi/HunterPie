using HunterPie.DI.Exceptions;
using HunterPie.DI.Registry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace HunterPie.Core.Tests.Runtime;

[TestClass]
public class DependencyRegistryTests
{
    private interface IFeed { }
    private sealed class HealthFeed : IFeed { }
    private sealed class TimerFeed : IFeed { }
    private sealed record Widget(IFeed[] Feeds);

    [TestMethod]
    public void NewWidgetsHaveIndependentLifetimesButShareRegisteredFeeds()
    {
        var registry = new DependencyRegistry()
            .WithSingle<HealthFeed>()
            .WithSingle<TimerFeed>()
            .WithFactory<Widget>();

        var first = registry.Get<Widget>();
        var second = registry.Get<Widget>();

        Assert.AreNotSame(first, second);
        CollectionAssert.AreEquivalent(new IFeed[] { registry.Get<HealthFeed>(), registry.Get<TimerFeed>() }, first.Feeds);
        CollectionAssert.AreEquivalent(first.Feeds, second.Feeds);
    }

    [TestMethod]
    public void MissingDependencyCanBeRegisteredAfterFailedActivation()
    {
        var registry = new DependencyRegistry().WithSingle<Widget>();
        Assert.ThrowsException<BeanActivationException>(() => registry.Get<Widget>());

        var feed = new HealthFeed();
        registry.WithSingle<IFeed>(_ => feed);

        Assert.AreSame(feed, registry.Get<Widget>().Feeds.Single());
    }

    [TestMethod]
    public void FailedSingletonCreationDoesNotPoisonSubsequentRequests()
    {
        bool ready = false;
        var registry = new DependencyRegistry()
            .WithSingle<HealthFeed>(_ => ready ? new HealthFeed() : throw new InvalidOperationException());

        Assert.ThrowsException<InvalidOperationException>(() => registry.Get<IFeed>());
        ready = true;

        Assert.AreSame(registry.Get<IFeed>(), registry.Get<HealthFeed>());
    }
}
