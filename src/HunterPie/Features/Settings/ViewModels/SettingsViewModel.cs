using HunterPie.Core.Architecture;
using HunterPie.Core.Domain.Enums;
using HunterPie.Core.Search;
using HunterPie.UI.Architecture;
using HunterPie.UI.Diagnostics;
using HunterPie.UI.Settings.Models;
using HunterPie.UI.Settings.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;

namespace HunterPie.Features.Settings.ViewModels;

internal class SettingsViewModel : ViewModel
{
    private bool _modified;
    private string _query = string.Empty;
    private readonly Dictionary<GameProcessType, ObservableCollection<IConfigurationCategory>> _configurations = new();
    private readonly Func<GameProcessType, ObservableCollection<ConfigurationCategoryGroup>> _build;

    public ObservableCollection<GameProcessType> ConfigurableGames { get; }
    public Observable<GameProcessType> SelectedGameConfiguration { get; }
    public int CurrentTabIndex { get; set => SetValue(ref field, value); }

    private ObservableCollection<IConfigurationCategory> _categories;
    public ObservableCollection<IConfigurationCategory> Categories { get => _categories; set => SetValue(ref _categories, value); }

    public SettingsViewModel(
        Func<GameProcessType, ObservableCollection<ConfigurationCategoryGroup>> build,
        ObservableCollection<GameProcessType> configurableGames,
        Observable<GameProcessType> currentConfiguredGame)
    {
        _build = build;
        ConfigurableGames = configurableGames;
        SelectedGameConfiguration = currentConfiguredGame;
        _categories = GetCategories(currentConfiguredGame.Value);

        NavigateToFirstTab();
    }

    public void Search(string query, bool modified = false)
    {
        _query = query;
        _modified = modified;
        var properties = Categories.OfType<ConfigurationCategoryTab>()
            .SelectMany(tab => tab.Category.Groups)
            .SelectMany(group => group.Properties)
            .OfType<ConfigurationPropertyViewModel>();

        foreach (var property in properties)
            property.IsMatch = (!modified || property.Modified?.Invoke() == true) &&
                (query.Length == 0 || SearchEngine.IsMatch($"{property.Name} {property.Description}", query));
    }

    public void ChangeSettingsGroup()
    {
        ObservableCollection<IConfigurationCategory> newCategories = GetCategories(SelectedGameConfiguration.Value);

        if (Categories == newCategories)
            return;

        Categories = newCategories;
        Search(_query, _modified);
        NavigateToFirstTab();
    }

    private ObservableCollection<IConfigurationCategory> GetCategories(GameProcessType game)
    {
        long start = Stopwatch.GetTimestamp();
        bool cached = _configurations.TryGetValue(game, out var categories);
        if (categories == null)
        {
            categories = new();
            foreach (var group in _build(game))
            {
                categories.Add(new ConfigurationCategoryTitle { Title = group.Name });
                foreach (var category in group.Categories)
                    categories.Add(new ConfigurationCategoryTab { Category = category });
            }
            _configurations.Add(game, categories);
        }
        PerformanceLog.Current.RecordSettings(Stopwatch.GetElapsedTime(start), cached);
        return categories;
    }

    public void ClearSearch()
    {
        if (_query.Length != 0 || _modified)
            Search(string.Empty);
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
