using HunterPie.Core.Architecture;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Extensions;
using HunterPie.Core.Search;
using HunterPie.UI.Architecture;
using HunterPie.UI.Settings.Models;
using HunterPie.UI.Settings.ViewModels;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace HunterPie.Features.Settings.ViewModels;

internal class SettingsViewModel : ViewModel
{
    private string _query = string.Empty;
    private readonly Dictionary<GameProcessType, ObservableCollection<IConfigurationCategory>> _configurations;

    public ObservableCollection<GameProcessType> ConfigurableGames { get; }
    public Observable<GameProcessType> SelectedGameConfiguration { get; }
    public int CurrentTabIndex { get; set => SetValue(ref field, value); }

    private ObservableCollection<IConfigurationCategory> _categories;
    public ObservableCollection<IConfigurationCategory> Categories { get => _categories; set => SetValue(ref _categories, value); }

    public SettingsViewModel(
        Dictionary<GameProcessType, ObservableCollection<ConfigurationCategoryGroup>> configurations,
        ObservableCollection<GameProcessType> configurableGames,
        Observable<GameProcessType> currentConfiguredGame)
    {
        _configurations = BuildConfigurationViewModels(configurations);
        ConfigurableGames = configurableGames;
        SelectedGameConfiguration = currentConfiguredGame;
        _categories = _configurations[currentConfiguredGame.Value];

        NavigateToFirstTab();
    }

    public void Search(string query)
    {
        _query = query;
        var properties = Categories.OfType<ConfigurationCategoryTab>()
            .SelectMany(tab => tab.Category.Groups)
            .SelectMany(group => group.Properties)
            .OfType<ConfigurationPropertyViewModel>();

        foreach (var property in properties)
            property.IsMatch = query.Length == 0 || SearchEngine.IsMatch($"{property.Name} {property.Description}", query);
    }

    public void ChangeSettingsGroup()
    {
        ObservableCollection<IConfigurationCategory> newCategories = _configurations[SelectedGameConfiguration];

        if (Categories == newCategories)
            return;

        Categories = newCategories;
        Search(_query);
        NavigateToFirstTab();
    }

    private static Dictionary<GameProcessType, ObservableCollection<IConfigurationCategory>> BuildConfigurationViewModels(
        Dictionary<GameProcessType, ObservableCollection<ConfigurationCategoryGroup>> configurations
    )
    {
        return configurations.ToDictionary(
            keySelector: it => it.Key,
            elementSelector: it =>
                it.Value.SelectMany(group =>
                {
                    List<IConfigurationCategory> viewModels = new(group.Categories.Count + 1)
                    {
                        new ConfigurationCategoryTitle { Title = group.Name }
                    };

                    viewModels.AddRange(group.Categories.Select(category => new ConfigurationCategoryTab { Category = category }));

                    return viewModels;
                }).ToObservableCollection()
        );
    }

    private void NavigateToFirstTab()
    {
        IConfigurationCategory? firstTab = Categories.FirstOrDefault(it => it is ConfigurationCategoryTab);

        if (firstTab is null)
            return;

        int index = Categories.IndexOf(firstTab);

        CurrentTabIndex = index;
    }
}
