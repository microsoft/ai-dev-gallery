// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Helpers;
using AIDevGallery.Telemetry;
using AIDevGallery.Telemetry.Events;
using AIDevGallery.Utils;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using System.Collections.ObjectModel;

namespace AIDevGallery.Pages;

internal sealed partial class HomePage : Page
{
    private ObservableCollection<MostRecentlyUsedItem> mostRecentlyUsedItems = new ObservableCollection<MostRecentlyUsedItem>();

    public HomePage()
    {
        this.InitializeComponent();
        this.Unloaded += HomePage_Unloaded;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        NavigatedToPageEvent.Log(nameof(HomePage));
    }

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (!App.AppData.IsDiagnosticsMessageDismissed && PrivacyConsentHelpers.IsPrivacySensitiveRegion())
        {
            DiagnosticsInfoBar.IsOpen = true;
        }

        WindowsAiLanguageModelInfo.ModelInfoChanged += OnLanguageModelInfoChanged;
        LoadRecentlyUsedItems();
    }

    private void HomePage_Unloaded(object sender, RoutedEventArgs e)
    {
        WindowsAiLanguageModelInfo.ModelInfoChanged -= OnLanguageModelInfoChanged;
    }

    private void OnLanguageModelInfoChanged(object? sender, ResolvedLanguageModelInfo info)
    {
        DispatcherQueue.TryEnqueue(LoadRecentlyUsedItems);
    }

    private void LoadRecentlyUsedItems()
    {
        mostRecentlyUsedItems.Clear();
        if (App.AppData.MostRecentlyUsedItems.Count > 0)
        {
            RecentPanel.Visibility = Visibility.Visible;

            foreach (var item in App.AppData.MostRecentlyUsedItems)
            {
                mostRecentlyUsedItems.Add(new MostRecentlyUsedItem
                {
                    DisplayName = WindowsAiLanguageModelInfo.GetMruDisplayName(item),
                    SubItemId = item.SubItemId,
                    Icon = item.Icon,
                    Description = WindowsAiLanguageModelInfo.GetMruDescription(item),
                    ItemId = item.ItemId,
                    Type = item.Type,
                });
            }
        }
    }

    private void DiagnosticsYesButton_Click(object sender, RoutedEventArgs e)
    {
        HandleDiagnosticsSetting(true);
    }

    private void DiagnosticsNoButton_Click(object sender, RoutedEventArgs e)
    {
        HandleDiagnosticsSetting(false);
    }

    private async void HandleDiagnosticsSetting(bool isEnabled)
    {
        DiagnosticsInfoBar.IsOpen = false;
        App.AppData.IsDiagnosticsMessageDismissed = true;
        App.AppData.IsDiagnosticDataEnabled = isEnabled;
        await App.AppData.SaveAsync();
    }

    private void MRUView_ItemInvoked(ItemsView sender, ItemsViewItemInvokedEventArgs args)
    {
        if (args.InvokedItem is MostRecentlyUsedItem mru)
        {
            App.MainWindow.Navigate(mru);
        }
    }
}