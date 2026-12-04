// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Helpers;
using AIDevGallery.Models;
using AIDevGallery.Samples;
using AIDevGallery.Utils;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System.Collections.ObjectModel;
using System.Linq;

namespace AIDevGallery.Pages;

internal sealed partial class ScenarioOverviewPage : Page
{
    private ObservableCollection<ScenarioCategory> allScenarioCategories;
    private ObservableCollection<MostRecentlyUsedItem> mostRecentlyUsedCategories;

    public ScenarioOverviewPage()
    {
        this.InitializeComponent();
        allScenarioCategories = new ObservableCollection<ScenarioCategory>();
        mostRecentlyUsedCategories = new ObservableCollection<MostRecentlyUsedItem>();
        this.Loaded += ScenarioOverviewPage_Loaded;
        this.Unloaded += ScenarioOverviewPage_Unloaded;
    }

    private void ScenarioOverviewPage_Loaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged += OnLanguageModelInfoChanged;
        PopulateScenarioCategories();
    }

    private void ScenarioOverviewPage_Unloaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged -= OnLanguageModelInfoChanged;
    }

    private void OnLanguageModelInfoChanged(object? sender, ResolvedLanguageModelInfo info)
    {
        DispatcherQueue.TryEnqueue(PopulateScenarioCategories);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        PopulateScenarioCategories();
    }

    private void PopulateScenarioCategories()
    {
        allScenarioCategories.Clear();
        foreach (var category in ScenarioCategoryHelpers.AllScenarioCategories)
        {
            var scenarios = category.Scenarios.Select(scenario =>
            {
                var displayName = WindowsAiLanguageModelInfo.GetScenarioDisplayName(scenario);
                var description = WindowsAiLanguageModelInfo.GetScenarioDescription(scenario);

                if (displayName == scenario.Name && description == scenario.Description)
                {
                    return scenario;
                }

                return new Scenario
                {
                    Name = displayName,
                    Description = description,
                    Instructions = scenario.Instructions,
                    Id = scenario.Id,
                    Icon = scenario.Icon,
                    ScenarioType = scenario.ScenarioType,
                };
            }).ToList();

            allScenarioCategories.Add(new ScenarioCategory
            {
                Name = category.Name,
                Icon = category.Icon,
                Description = category.Description,
                Scenarios = scenarios,
            });
        }
    }

    private void ScenarioItemsView_ItemInvoked(ItemsView sender, ItemsViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is Scenario scenario)
        {
            App.MainWindow.NavigateToPage(scenario);
        }
    }
}