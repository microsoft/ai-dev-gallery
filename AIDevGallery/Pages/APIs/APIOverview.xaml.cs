// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Helpers;
using AIDevGallery.Models;
using AIDevGallery.Samples;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AIDevGallery.Pages;

internal sealed partial class APIOverview : Page
{
    private ObservableCollection<ApiDefinition> wcrAPIs = new();

    public APIOverview()
    {
        this.InitializeComponent();
        this.Loaded += APIOverview_Loaded;
        this.Unloaded += APIOverview_Unloaded;
        SetupAPIs();
    }

    private void APIOverview_Loaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged += OnLanguageModelInfoChanged;
        SetupAPIs();
    }

    private void APIOverview_Unloaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged -= OnLanguageModelInfoChanged;
    }

    private void OnLanguageModelInfoChanged(object? sender, ResolvedLanguageModelInfo info)
    {
        DispatcherQueue.TryEnqueue(SetupAPIs);
    }

    private void SetupAPIs()
    {
        wcrAPIs.Clear();
        if (ModelTypeHelpers.ParentMapping.TryGetValue(ModelType.WCRAPIs, out List<ModelType>? innerItems))
        {
            foreach (var item in innerItems)
            {
                if (ModelTypeHelpers.ApiDefinitionDetails.TryGetValue(item, out var apiDefinition))
                {
                    var displayName = WindowsAiLanguageModelInfo.GetApiDisplayName(item, apiDefinition);
                    var displayCategory = WindowsAiLanguageModelInfo.GetApiCategory(item, apiDefinition);
                    var displayReadmeUrl = WindowsAiLanguageModelInfo.GetApiReadmeUrl(item, apiDefinition);

                    if (displayName == apiDefinition.Name &&
                        displayCategory == apiDefinition.Category &&
                        displayReadmeUrl == apiDefinition.ReadmeUrl)
                    {
                        wcrAPIs.Add(apiDefinition);
                    }
                    else
                    {
                        wcrAPIs.Add(new ApiDefinition
                        {
                            Id = apiDefinition.Id,
                            Name = displayName,
                            Icon = apiDefinition.Icon,
                            IconGlyph = apiDefinition.IconGlyph,
                            Description = apiDefinition.Description,
                            ReadmeUrl = displayReadmeUrl,
                            License = apiDefinition.License,
                            SampleIdToShowInDocs = apiDefinition.SampleIdToShowInDocs,
                            Category = displayCategory,
                            SupportedHardwareAccelerators = apiDefinition.SupportedHardwareAccelerators,
                            SupportedHardwareUrl = apiDefinition.SupportedHardwareUrl,
                        });
                    }
                }
            }
        }
    }

    private void APIViewer_ItemInvoked(ItemsView sender, ItemsViewItemInvokedEventArgs args)
    {
        // TO DO: there must be a better way to do this?
        if (args.InvokedItem is ApiDefinition api && ModelTypeHelpers.ParentMapping.TryGetValue(ModelType.WCRAPIs, out List<ModelType>? innerItems))
        {
            foreach (var item in innerItems)
            {
                if (ModelTypeHelpers.ApiDefinitionDetails.TryGetValue(item, out var apiDefinition))
                {
                    if (apiDefinition.Id == api.Id)
                    {
                        App.MainWindow.NavigateToPage(item);
                    }
                }
            }
        }
    }
}