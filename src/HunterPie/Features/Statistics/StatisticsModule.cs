using HunterPie.DI;
using HunterPie.DI.Module;
using HunterPie.Features.Statistics.Services;

namespace HunterPie.Features.Statistics;

internal class StatisticsModule : IDependencyModule
{
    public void Register(IDependencyRegistry registry)
    {
        registry.WithSingle<QuestTrackerService>();
    }
}