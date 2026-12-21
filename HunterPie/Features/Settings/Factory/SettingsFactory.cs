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
using System.Threading;

namespace HunterPie.Features.Settings.Factory;

internal class SettingsFactory(
    DefaultFeatureFlags defaultFeatureFlags,
    ConfigurationAdapter configurationAdapter,
    FeatureFlagAdapter featureFlagAdapter)
{
    private readonly DefaultFeatureFlags _defaultFeatureFlags = defaultFeatureFlags;
    private readonly ConfigurationAdapter _configurationAdapter = configurationAdapter;
    private readonly FeatureFlagAdapter _featureFlagAdapter = featureFlagAdapter;

    private static int _revision;
    private (int Revision, string Language, bool ShowFlags, string Flags) _key;
    private SettingsViewModel? _full;

    static SettingsFactory()
    {
        // Reload can run on the file watcher thread. Only rebuild on the next UI navigation.
        ConfigManager.OnSync += (_, _) => Interlocked.Increment(ref _revision);
    }

    public SettingsViewModel CreateFull(Observable<GameProcessType> currentGame)
    {
        var client = ClientConfig.Config.Client;
        var key = (Volatile.Read(ref _revision), client.Language.Current, client.EnableFeatureFlags.Value,
            string.Join(",", _defaultFeatureFlags.Flags.Where(pair => pair.Value.IsEnabled.Value).Select(pair => pair.Key)));

        if (_full == null || _key != key || !ReferenceEquals(_full.SelectedGameConfiguration, currentGame))
        {
            _full = Create(currentGame, [GameProcessType.MonsterHunterRise,
                GameProcessType.MonsterHunterWorld, GameProcessType.MonsterHunterWilds]);
            _key = key;
        }
        else
        {
            _full.ChangeSettingsGroup();
        }

        return _full;
    }

    public SettingsViewModel CreatePartial(GameProcessType game) => Create(game, [game]);

    private SettingsViewModel Create(Observable<GameProcessType> current, ObservableCollection<GameProcessType> games)
    {
        ConfigurationCategoryGroup[]? common = null;
        return new SettingsViewModel(
            game => BuildGameConfiguration(common ??= BuildCommonConfiguration(), ClientConfigHelper.GetGameConfigBy(game), game),
            games, current);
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