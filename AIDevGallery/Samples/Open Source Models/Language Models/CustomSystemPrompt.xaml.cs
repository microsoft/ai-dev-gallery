// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Models;
using AIDevGallery.Samples.Attributes;
using AIDevGallery.Samples.SharedCode;
using AIDevGallery.Utils;
using Microsoft.Extensions.AI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Windows.AI.ContentSafety;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace AIDevGallery.Samples.OpenSourceModels.LanguageModels;

[GallerySample(
    Name = "Custom Parameters",
    Model1Types = [ModelType.LanguageModels, ModelType.WindowsAiLanguageModel],
    Id = "0d884b79-26ab-47a3-a752-1b8a7fa5737d",
    Icon = "\uE8D4",
    Scenario = ScenarioType.TextCustomParameters,
    NugetPackageReferences = [
        "Microsoft.Extensions.AI"
    ])]
internal sealed partial class CustomSystemPrompt : BaseSamplePage, INotifyPropertyChanged
{
    private readonly int defaultTopK = 50;
    private readonly double defaultTopP = 0.9;
    private readonly double defaultTemperature = 1.0;
    private readonly int defaultMaxLength = 1024;
    private readonly bool defaultDoSample = true;
    private readonly SeverityLevel defaultSeverityLevel = SeverityLevel.Minimum;
    private readonly string defaultSystemPrompt = "You are a helpful assistant.";
    private ChatOptions? chatOptions;
    private IChatClient? chatClient;
    private CancellationTokenSource? cts;

    public event PropertyChangedEventHandler? PropertyChanged;

    public SeverityLevel InputModerationLevel { get; set; } = SeverityLevel.Minimum;

    public SeverityLevel OutputModerationLevel { get; set; } = SeverityLevel.Minimum;

    public List<SeverityLevel> SeverityLevels { get; } = [SeverityLevel.Minimum, SeverityLevel.Low, SeverityLevel.Medium, SeverityLevel.High];

    public bool IsWindowsAiLanguageModel
    {
        get;
        private set
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsWindowsAiLanguageModel)));
        }
    }

    public CustomSystemPrompt()
    {
        Unloaded += (s, e) => CleanUp();
        Unloaded += (s, e) => Page_Unloaded(); // <exclude-line>
        Loaded += (s, e) => Page_Loaded(); // <exclude-line>
        InitializeComponent();
        DoSampleToggle.Toggled += DoSampleToggle_Toggled;
    }

    protected override async Task LoadModelAsync(SampleNavigationParameters sampleParams)
    {
        try
        {
            chatClient = await sampleParams.GetIChatClientAsync();
            chatOptions = GetDefaultChatOptions(chatClient);
            IsWindowsAiLanguageModel = chatClient?.GetService<ChatClientMetadata>()?.ProviderName == WindowsAiLanguageModelClient.ProviderName;
            InputTextBox.MaxLength = chatOptions.MaxOutputTokens ?? 0;
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }

        if (IsWindowsAiLanguageModel)
        {
            SetupForWindowsAiLanguageModel();
        }

        UpdateGenerateButtonState();
        sampleParams.NotifyCompletion();
    }

    // <exclude>
    private void Page_Loaded()
    {
        InputTextBox.Focus(FocusState.Programmatic);
        CustomParametersState? lastState = App.AppData.LastCustomParametersState;
        if (lastState != null)
        {
            DoSampleToggle.IsOn = lastState.DoSample ?? defaultDoSample;
            MinLengthSlider.Value = lastState.MinLength ?? 0;
            MaxLengthSlider.Value = lastState.MaxLength ?? defaultMaxLength;
            TopKSlider.Value = lastState.TopK ?? defaultTopK;
            TemperatureSlider.Value = lastState.Temperature ?? defaultTemperature;
            TopPSlider.Value = lastState.TopP ?? defaultTopP;
            SystemPromptInputTextBox.Text = lastState.SystemPrompt ?? defaultSystemPrompt;
            InputTextBox.Text = lastState.UserPrompt ?? string.Empty;
            InputModerationCombo.SelectedItem = lastState.InputContentModeration ?? SeverityLevel.Minimum;
            OutputModerationCombo.SelectedItem = lastState.OutputContentModeration ?? SeverityLevel.Minimum;
        }
    }

    private async void Page_Unloaded()
    {
        CustomParametersState lastState = new()
        {
            DoSample = DoSampleToggle.IsOn,
            MinLength = (int)MinLengthSlider.Value,
            MaxLength = (int)MaxLengthSlider.Value,
            TopK = (int)TopKSlider.Value,
            TopP = (float)TopPSlider.Value,
            Temperature = (float)TemperatureSlider.Value,
            SystemPrompt = SystemPromptInputTextBox.Text,
            UserPrompt = InputTextBox.Text,
            InputContentModeration = InputModerationLevel,
            OutputContentModeration = OutputModerationLevel
        };

        App.AppData.LastCustomParametersState = lastState;
        await App.AppData.SaveAsync();
    }

    // </exclude>
    private void CleanUp()
    {
        CancelGeneration();
        chatClient?.Dispose();
    }

    private void Slider_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is Slider slider)
        {
            var tooltip = ToolTipService.GetToolTip(slider)?.ToString();
            if (!string.IsNullOrEmpty(tooltip))
            {
                NarratorHelper.Announce(slider, tooltip, $"{slider.Name}FocusAnnouncementId"); // <exclude-line>
            }
        }
    }

    private void Slider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (sender is Slider slider)
        {
            string formattedValue = slider.StepFrequency < 1
                ? e.NewValue.ToString("F2", CultureInfo.InvariantCulture)
                : ((int)e.NewValue).ToString(CultureInfo.InvariantCulture);
            NarratorHelper.Announce(slider, $"{slider.Header} {formattedValue}", $"{slider.Name}ValueChangedAnnouncementId"); // <exclude-line>
        }
    }

    public ChatOptions GetDefaultChatOptions(IChatClient? chatClient)
    {
        var chatOptions = chatClient?.GetService<ChatOptions>();
        return chatOptions ?? new ChatOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                { "min_length", 0 },
                { "do_sample", defaultDoSample },
            },
            MaxOutputTokens = defaultMaxLength,
            Temperature = (float)defaultTemperature,
            TopP = (float)defaultTopP,
            TopK = defaultTopK,
        };
    }

    public bool IsProgressVisible
    {
        get;
        set
        {
            field = value;
            DispatcherQueue.TryEnqueue(() =>
            {
                OutputProgressBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
                StopIcon.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            });
        }
    }

    public void GenerateText(string query, string systemPrompt)
    {
        if (chatClient == null)
        {
            return;
        }

        OutputTextBlock.Text = string.Empty;
        GenerateButton.Visibility = Visibility.Collapsed;
        StopBtn.Visibility = Visibility.Visible;
        StopBtn.Focus(FocusState.Programmatic);
        IsProgressVisible = true;
        InputTextBox.IsEnabled = false;
        var contentStartedBeingGenerated = false; // <exclude-line>
        NarratorHelper.Announce(InputTextBox, "Generating content, please wait.", "CustomPromptWaitAnnouncementActivityId"); // <exclude-line>
        SendSampleInteractedEvent("GenerateText"); // <exclude-line>

        Task.Run(
            async () =>
            {
                cts = new CancellationTokenSource();

                IsProgressVisible = true;

                // <exclude>
                ShowDebugInfo(null);
                var swEnd = Stopwatch.StartNew();
                var swTtft = Stopwatch.StartNew();
                int outputTokens = 0;

                void OnModelUpdate()
                {
                    if (outputTokens == 0)
                    {
                        swTtft.Stop();
                    }

                    outputTokens++;
                    double currentTps = outputTokens / Math.Max(swEnd.Elapsed.TotalSeconds - swTtft.Elapsed.TotalSeconds, 1e-6);
                    ShowDebugInfo($"{Math.Round(currentTps)} tokens per second\n{outputTokens} tokens used\n{swTtft.Elapsed.TotalSeconds:0.00}s to first token\n{swEnd.Elapsed.TotalSeconds:0.00}s total");
                }

                // </exclude>
                await chatClient.StreamDisplayTextAsync(
                    [
                        new ChatMessage(ChatRole.System, systemPrompt),
                        new ChatMessage(ChatRole.User, query)
                    ],
                    chatOptions,
                    text => DispatcherQueue.TryEnqueue(() =>
                    {
                        if (IsProgressVisible)
                        {
                            StopBtn.Visibility = Visibility.Visible;
                            IsProgressVisible = false;
                        }

                        OutputTextBlock.Text += text;

                        // <exclude>
                        if (!contentStartedBeingGenerated)
                        {
                            NarratorHelper.Announce(InputTextBox, "Content has started generating.", "CustomPromptAnnouncementActivityId");
                            contentStartedBeingGenerated = true;
                        }

                        // </exclude>
                    }),
                    OnModelUpdate, // <exclude-line>
                    cancellationToken: cts.Token);

                // <exclude>
                swEnd.Stop();
                double tps = outputTokens / Math.Max(swEnd.Elapsed.TotalSeconds - swTtft.Elapsed.TotalSeconds, 1e-6);
                ShowDebugInfo($"{Math.Round(tps)} tokens per second\n{outputTokens} tokens used\n{swTtft.Elapsed.TotalSeconds:0.00}s to first token\n{swEnd.Elapsed.TotalSeconds:0.00}s total");

                // </exclude>
                DispatcherQueue.TryEnqueue(() =>
                {
                    NarratorHelper.Announce(InputTextBox, "Content has finished generating.", "CustomPromptDoneAnnouncementActivityId"); // <exclude-line>
                    var stopBtnHadFocus = StopBtn.FocusState != FocusState.Unfocused;
                    StopBtn.Visibility = Visibility.Collapsed;
                    GenerateButton.Visibility = Visibility.Visible;
                    InputTextBox.IsEnabled = true;
                    if (stopBtnHadFocus)
                    {
                        GenerateButton.Focus(FocusState.Programmatic);
                    }
                });

                cts?.Dispose();
                cts = null;
            });
    }

    private void GenerateButton_Click(object sender, RoutedEventArgs e)
    {
        if (InputTextBox.Text.Length > 0 && SystemPromptInputTextBox.Text.Length > 0)
        {
            SetSearchOptions();
            GenerateText(InputTextBox.Text, SystemPromptInputTextBox.Text);
        }
    }

    private void CancelGeneration()
    {
        var stopBtnHadFocus = StopBtn.FocusState != FocusState.Unfocused;
        StopBtn.Visibility = Visibility.Collapsed;
        IsProgressVisible = false;
        GenerateButton.Visibility = Visibility.Visible;
        InputTextBox.IsEnabled = true;
        if (stopBtnHadFocus)
        {
            GenerateButton.Focus(FocusState.Programmatic);
        }

        cts?.Cancel();
        cts?.Dispose();
        cts = null;
    }

    private void SetSearchOptions()
    {
        if (MinLengthSlider.Value > MaxLengthSlider.Value)
        {
            MaxLengthSlider.Value = MinLengthSlider.Value;
        }

        if (chatOptions == null)
        {
            return;
        }

        chatOptions.AdditionalProperties!["min_length"] = (int)MinLengthSlider.Value;
        if (!IsWindowsAiLanguageModel)
        {
            chatOptions.MaxOutputTokens = (int)MaxLengthSlider.Value;
        }

        chatOptions.Temperature = (float)TemperatureSlider.Value;
        chatOptions.TopK = (int)TopKSlider.Value;
        chatOptions.TopP = (float)TopPSlider.Value;
        chatOptions.AdditionalProperties!["do_sample"] = DoSampleToggle.IsOn;
        chatOptions.AdditionalProperties!["input_moderation"] = InputModerationLevel;
        chatOptions.AdditionalProperties!["output_moderation"] = OutputModerationLevel;
    }

    private void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        CancelGeneration();
    }

    private void InputBox_Changed(object sender, TextChangedEventArgs e)
    {
        UpdateGenerateButtonState();
    }

    private void UpdateGenerateButtonState()
    {
        var inputLength = InputTextBox.Text.Length;
        if (inputLength > 0 && chatOptions != null)
        {
            if (chatOptions.MaxOutputTokens is int maxOutputTokens)
            {
                if (inputLength >= maxOutputTokens)
                {
                    InputTextBox.Description = $"{inputLength} of {maxOutputTokens}. Max characters reached.";
                }
                else
                {
                    InputTextBox.Description = $"{inputLength} of {maxOutputTokens}";
                }

                GenerateButton.IsEnabled = inputLength <= maxOutputTokens;
            }
            else
            {
                InputTextBox.Description = string.Empty;
                GenerateButton.IsEnabled = true;
            }
        }
        else
        {
            InputTextBox.Description = string.Empty;
            GenerateButton.IsEnabled = false;
        }
    }

    private void DoSampleToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch doSampleToggle)
        {
            if (doSampleToggle.IsOn)
            {
                TopPSlider.IsEnabled = true;
                TopKSlider.IsEnabled = true;
                TemperatureSlider.IsEnabled = true;
                doSampleToggle.Header = "Sampling Enabled";
            }
            else
            {
                TopPSlider.IsEnabled = false;
                TopKSlider.IsEnabled = false;
                TemperatureSlider.IsEnabled = false;
                doSampleToggle.Header = "Sampling Disabled";
            }
        }
    }

    private void ResetButton_Click(object sender, RoutedEventArgs e)
    {
        MinLengthSlider.Value = 0;
        MaxLengthSlider.Value = defaultMaxLength;
        TopPSlider.Value = defaultTopP;
        TopKSlider.Value = defaultTopK;
        TemperatureSlider.Value = defaultTemperature;
        DoSampleToggle.IsOn = defaultDoSample;
        InputModerationLevel = defaultSeverityLevel;
        OutputModerationLevel = defaultSeverityLevel;
    }

    private void SetupForWindowsAiLanguageModel()
    {
        MaxLengthSlider.Visibility = Visibility.Collapsed;
        MinLengthSlider.Visibility = Visibility.Collapsed;
        DoSampleToggle.Visibility = Visibility.Collapsed;
        WindowsAiLanguageModelParams.Visibility = Visibility.Visible;
    }
}