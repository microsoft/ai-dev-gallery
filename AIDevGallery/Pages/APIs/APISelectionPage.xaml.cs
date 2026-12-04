// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Helpers;
using AIDevGallery.Models;
using AIDevGallery.Samples;
using AIDevGallery.Telemetry.Events;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System.Collections.Generic;
using System.Linq;

namespace AIDevGallery.Pages;

internal sealed partial class APISelectionPage : Page
{
    private NavigationViewItem? languageModelCategoryItem;
    private TextBlock? languageModelCategoryTextBlock;
    private TextBlock? languageModelLoraTextBlock;

    public APISelectionPage()
    {
        this.InitializeComponent();
        this.Loaded += APISelectionPage_Loaded;
        this.Unloaded += APISelectionPage_Unloaded;
    }

    private void APISelectionPage_Loaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged += OnLanguageModelInfoChanged;
        UpdateLanguageModelLabels();
    }

    private void APISelectionPage_Unloaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged -= OnLanguageModelInfoChanged;
    }

    private void OnLanguageModelInfoChanged(object? sender, ResolvedLanguageModelInfo info)
    {
        DispatcherQueue.TryEnqueue(UpdateLanguageModelLabels);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        NavigatedToPageEvent.Log(nameof(APISelectionPage));
        SetupAPIs();
        _ = WindowsAiLanguageModelInfo.EnsureInitializedAsync();
        NavView.Loaded += (sender, args) =>
        {
            if (e.Parameter is ModelType type)
            {
                SetSelectedApiInMenu(type);
            }
            else if (e.Parameter is ModelDetails details &&
                    ModelTypeHelpers.ApiDefinitionDetails.Any(md => md.Value.Id == details.Id))
            {
                var apiType = ModelTypeHelpers.ApiDefinitionDetails.FirstOrDefault(md => md.Value.Id == details.Id).Key;
                SetSelectedApiInMenu(apiType);
            }
            else
            {
                NavView.SelectedItem = NavView.MenuItems[0];
            }
        };
    }

    private static string GetContentText(object? content)
    {
        return content switch
        {
            string s => s,
            TextBlock tb => tb.Text,
            _ => string.Empty
        };
    }

    private static TextBlock CreateWrappedText(string text)
    {
        return new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 3,
            TextTrimming = TextTrimming.None,
            Margin = new Thickness(0, 0, 8, 0)
        };
    }

    private void SetupAPIs()
    {
        languageModelCategoryItem = null;
        languageModelCategoryTextBlock = null;
        languageModelLoraTextBlock = null;

        if (ModelTypeHelpers.ParentMapping.TryGetValue(ModelType.WCRAPIs, out List<ModelType>? innerItems))
        {
            foreach (var item in innerItems)
            {
                if (ModelTypeHelpers.ApiDefinitionDetails.TryGetValue(item, out var apiDefinition))
                {
                    var category = WindowsAiLanguageModelInfo.GetApiCategory(item, apiDefinition);
                    var displayName = WindowsAiLanguageModelInfo.GetApiDisplayName(item, apiDefinition);
                    var isLanguageModelBacked = WcrApiHelpers.IsLanguageModelBacked(item);

                    if (!string.IsNullOrWhiteSpace(category))
                    {
                        NavigationViewItem? existingItem = isLanguageModelBacked
                            ? languageModelCategoryItem
                            : NavView.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => GetContentText(i.Content) == category);

                        if (existingItem == null)
                        {
                            var categoryText = CreateWrappedText(category);
                            existingItem = new NavigationViewItem() { Content = categoryText, Icon = new FontIcon() { Glyph = "\uF0E2" }, SelectsOnInvoked = false, IsExpanded = true };
                            existingItem.AppendControlTypeToName(category);
                            NavView.MenuItems.Add(existingItem);
                            if (isLanguageModelBacked)
                            {
                                languageModelCategoryItem = existingItem;
                                languageModelCategoryTextBlock = categoryText;
                            }
                        }

                        var childText = CreateWrappedText(displayName);
                        var childItem = new NavigationViewItem() { Content = childText, Icon = new FontIcon() { Glyph = apiDefinition.IconGlyph }, Tag = item };
                        existingItem.MenuItems.Add(childItem);
                        if (item == ModelType.WindowsAiLanguageModelLora)
                        {
                            languageModelLoraTextBlock = childText;
                        }
                    }
                    else
                    {
                        NavView.MenuItems.Add(new NavigationViewItem() { Content = CreateWrappedText(displayName), Icon = new FontIcon() { Glyph = apiDefinition.IconGlyph }, Tag = item });
                    }
                }
            }
        }
    }

    private void UpdateLanguageModelLabels()
    {
        if (languageModelCategoryTextBlock != null)
        {
            var category = WindowsAiLanguageModelInfo.CurrentDisplayName;
            if (languageModelCategoryTextBlock.Text != category)
            {
                languageModelCategoryTextBlock.Text = category;
            }

            if (languageModelCategoryItem != null)
            {
                languageModelCategoryItem.AppendControlTypeToName(category);
            }
        }

        if (languageModelLoraTextBlock != null &&
            ModelTypeHelpers.ApiDefinitionDetails.TryGetValue(ModelType.WindowsAiLanguageModelLora, out var loraDefinition))
        {
            var loraName = WindowsAiLanguageModelInfo.GetApiDisplayName(ModelType.WindowsAiLanguageModelLora, loraDefinition);
            if (languageModelLoraTextBlock.Text != loraName)
            {
                languageModelLoraTextBlock.Text = loraName;
            }
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item)
        {
            if (item.Tag is ModelType type)
            {
                NavFrame.Navigate(typeof(APIPage), type);
            }
            else
            {
                NavFrame.Navigate(typeof(APIOverview));
            }
        }
    }

    public void SetSelectedApiInMenu(ModelType selectedType)
    {
        foreach (var item in NavView.MenuItems)
        {
            if (item is NavigationViewItem navItem)
            {
                if (navItem.Tag is ModelType mt && mt == selectedType)
                {
                    NavView.SelectedItem = navItem;
                    return;
                }
                else if (navItem.MenuItems != null && navItem.MenuItems.Count > 0)
                {
                    foreach (var subItem in navItem.MenuItems.OfType<NavigationViewItem>())
                    {
                        if (subItem.Tag is ModelType subType && subType == selectedType)
                        {
                            NavView.SelectedItem = subItem;
                            return;
                        }
                    }
                }
            }
        }
    }

    public void ShowHideNavPane()
    {
        NavView.OpenPaneLength = NavView.OpenPaneLength == 0 ? 276 : 0;
    }
}