using HunterPie.Core.Client;
using HunterPie.Domain.Interfaces;
using HunterPie.Features;
using System.Threading.Tasks;

namespace HunterPie.Internal.Initializers;

internal class FeatureFlagsInitializer(
    DefaultFeatureFlags flagsSource) : IInitializer
{
    private readonly DefaultFeatureFlags _flagsSource = flagsSource;

    public Task Init()
    {
        const string path = "internal/feature-flags.json";
        ConfigManager.Register(path, _flagsSource);
        ConfigManager.BindConfiguration(path, _flagsSource.Flags);
        return Task.CompletedTask;
    }
}