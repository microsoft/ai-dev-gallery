// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AIDevGallery.Controls;

internal partial class SamplesCarousel : UserControl
{
    public SamplesCarousel()
    {
        this.InitializeComponent();
        this.Unloaded += SamplesCarousel_Unloaded;
        SetupSampleView();
    }

    private void SamplesCarousel_Unloaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged -= OnLanguageModelInfoChanged;
    }

    private void OnLanguageModelInfoChanged(object? sender, ResolvedLanguageModelInfo info)
    {
        DispatcherQueue.TryEnqueue(SetupSampleView);
    }

    private void SetupSampleView()
    {
        RecentItemsRow.SampleCards.Clear();
        if (App.AppData.MostRecentlyUsedItems.Count > 0)
        {
            RecentItem.Visibility = Visibility.Visible;

            foreach (var item in App.AppData.MostRecentlyUsedItems)
            {
                RowSample s = new()
                {
                    Title = WindowsAiLanguageModelInfo.GetMruDisplayName(item),
                    Icon = new FontIcon() { Glyph = item.Icon },
                    Description = GetFirstSentenceFromDescription(WindowsAiLanguageModelInfo.GetMruDescription(item)),
                    Id = item.ItemId
                };
                RecentItemsRow.SampleCards.Add(s);
            }
        }
    }

    private void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged += OnLanguageModelInfoChanged;
        SetupSampleView();
        if (App.AppData.MostRecentlyUsedItems.Count > 0)
        {
            FilterBar.SelectedItem = FilterBar.Items[0];
        }
        else
        {
            FilterBar.SelectedItem = FilterBar.Items[1];
        }
    }

    private string GetFirstSentenceFromDescription(string? description)
    {
        if (description == null)
        {
            return string.Empty;
        }

        int i;
        for (i = 0; i < description.Length; i++)
        {
            if (description[i] == '.')
            {
                break;
            }
        }

        return i == description.Length ? description : description.Substring(0, i + 1);
    }
}