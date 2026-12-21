using HunterPie.Core.Architecture;
using HunterPie.Core.Client;
using HunterPie.Core.Client.Configuration.Games;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Extensions;
using HunterPie.Features.Settings.ViewModels;
using HunterPie.UI.Settings;
using HunterPie.UI.Settings.Models;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace HunterPie.Features.Settings.Factory;

internal class SettingsFactory(
    DefaultFeatureFlags defaultFeatureFlags,
    ConfigurationAdapter configurationAdapter,
    FeatureFlagAdapter featureFlagAdapter)
{
    private readonly DefaultFeatureFlags _defaultFeatureFlags = defaultFeatureFlags;
    private readonly ConfigurationAdapter _configurationAdapter = configurationAdapter;
    private readonly FeatureFlagAdapter _featureFlagAdapter = featureFlagAdapter;

    public SettingsViewModel CreateFull(Observable<GameProcessType> currentGame)
    {
        ConfigurationCategoryGroup[] commonConfigurations = BuildCommonConfiguration();

        var configurations = new Dictionary<GameProcessType, ObservableCollection<ConfigurationCategoryGroup>>
        {
            { GameProcessType.MonsterHunterRise, BuildGameConfiguration(commonConfigurations, ClientConfig.Config.Rise, GameProcessType.MonsterHunterRise) },
            { GameProcessType.MonsterHunterWorld, BuildGameConfiguration(commonConfigurations, ClientConfig.Config.World, GameProcessType.MonsterHunterWorld) },
            { GameProcessType.MonsterHunterWilds, BuildGameConfiguration(commonConfigurations, ClientConfig.Config.Wilds, GameProcessType.MonsterHunterWilds ) }
        };
        var supportedConfigurations =
            new ObservableCollection<GameProcessType>(new List<GameProcessType>
            {
                GameProcessType.MonsterHunterRise,
                GameProcessType.MonsterHunterWorld,
                GameProcessType.MonsterHunterWilds
            });

        return new SettingsViewModel(
            configurations: configurations,
            configurableGames: supportedConfigurations,
            currentConfiguredGame: currentGame
        );
    }

    public SettingsViewModel CreatePartial(GameProcessType game)
    {
        GameConfig config = ClientConfigHelper.GetGameConfigBy(game);
        ConfigurationCategoryGroup[] commonConfigurations = BuildCommonConfiguration();

        var configurations = new Dictionary<GameProcessType, ObservableCollection<ConfigurationCategoryGroup>>
        {
            { game, BuildGameConfiguration(commonConfigurations, config, game) }
        };
        ObservableCollection<GameProcessType> supportedConfigurations = new[] { game }.ToObservableCollection();

        return new SettingsViewModel(
            configurations: configurations,
            configurableGames: supportedConfigurations,
            currentConfiguredGame: game
        );
    }

    private ObservableCollection<ConfigurationCategoryGroup> BuildGameConfiguration(
        IEnumerable<ConfigurationCategoryGroup> commonConfiguration,
        GameConfig configuration,
        GameProcessType gameProcessType
    )
    {
        ObservableCollection<ConfigurationCategoryGroup> configCategory = _configurationAdapter.Adapt(configuration, gameProcessType);

        return commonConfiguration
            .Concat(configCategory)
            .GroupBy(it => it.Name)
            .Select(it =>
                new ConfigurationCategoryGroup(
                    Name: it.Key,
                    Categories: it.SelectMany(group => group.Categories)
                        .ToObservableCollection()
                )
            )
            .ToObservableCollection();
    }

    private ConfigurationCategoryGroup[] BuildCommonConfiguration()
    {
        ObservableCollection<ConfigurationCategoryGroup> generalConfig = _configurationAdapter.Adapt(ClientConfig.Config);
        ObservableCollection<ConfigurationCategoryGroup> featureFlags = ClientConfig.Config.Client.EnableFeatureFlags.Value switch
        {
            true => _featureFlagAdapter.Adapt(_defaultFeatureFlags.Flags),
            _ => new ObservableCollection<ConfigurationCategoryGroup>()
        };

        return generalConfig
            .Concat(featureFlags)
            .ToArray();
    }
}