// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Models;
using AIDevGallery.Samples;
using AIDevGallery.Utils;
using Microsoft.Windows.AI;
using Microsoft.Windows.AI.Text;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace AIDevGallery.Helpers;

internal enum WindowsAiLanguageModelKind
{
    Unknown,
    PhiSilica,
    AionInstruct,
    Other
}

internal readonly record struct ResolvedLanguageModelInfo(
    WindowsAiLanguageModelKind Kind,
    string RawModelName,
    string DisplayName);

internal static class WindowsAiLanguageModelInfo
{
    public const string GenericDisplayName = "Language Model";
    public const string PhiSilicaDisplayName = "Phi Silica";
    public const string AionInstructDisplayName = "Aion Instruct";
    public const string LoRaScenarioId = "generate-with-lora";

    // Update Aion-specific documentation URLs here once dedicated Aion Instruct docs are published.
    private const string PhiSilicaReadmeUrl = "https://github.com/MicrosoftDocs/windows-ai-docs/blob/docs/docs/apis/phi-silica.md";
    private const string PhiSilicaLoraReadmeUrl = "https://github.com/MicrosoftDocs/windows-ai-docs/blob/docs/docs/apis/phi-silica-lora.md";
    private const string PhiSilicaSupportedHardwareUrl = "https://learn.microsoft.com/windows/ai/apis/phi-silica#supported-hardware";

    private const string AionInstructReadmeUrl = PhiSilicaReadmeUrl;
    private const string AionInstructLoraReadmeUrl = PhiSilicaLoraReadmeUrl;
    private const string AionInstructSupportedHardwareUrl = PhiSilicaSupportedHardwareUrl;

    private static readonly ResolvedLanguageModelInfo UnknownInfo = new(
        WindowsAiLanguageModelKind.Unknown,
        string.Empty,
        GenericDisplayName);

    private static readonly object SyncRoot = new();
    private static ResolvedLanguageModelInfo _current = UnknownInfo;
    private static Task<ResolvedLanguageModelInfo>? _probeTask;

    public static event EventHandler<ResolvedLanguageModelInfo>? ModelInfoChanged;

    public static ResolvedLanguageModelInfo Current
    {
        get
        {
            lock (SyncRoot)
            {
                return _current;
            }
        }
    }

    public static string CurrentDisplayName => Current.DisplayName;

    public static bool IsResolved => Current.Kind != WindowsAiLanguageModelKind.Unknown;

    public static ResolvedLanguageModelInfo ResolveFromApiModelName(string? rawModelName)
    {
        var trimmed = rawModelName?.Trim() ?? string.Empty;

        if (trimmed.Length == 0 ||
            trimmed.Equals("Phi", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("PhiSilica", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(PhiSilicaDisplayName, StringComparison.OrdinalIgnoreCase))
        {
            return new ResolvedLanguageModelInfo(WindowsAiLanguageModelKind.PhiSilica, trimmed, PhiSilicaDisplayName);
        }

        if (trimmed.Equals("AionInstruct", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(AionInstructDisplayName, StringComparison.OrdinalIgnoreCase))
        {
            return new ResolvedLanguageModelInfo(WindowsAiLanguageModelKind.AionInstruct, trimmed, AionInstructDisplayName);
        }

        return new ResolvedLanguageModelInfo(WindowsAiLanguageModelKind.Other, trimmed, trimmed);
    }

    public static ResolvedLanguageModelInfo UpdateFromRawModelName(string? rawModelName)
    {
        var resolved = ResolveFromApiModelName(rawModelName);
        return SetResolvedInfo(resolved);
    }

    public static void UpdateFromLanguageModel(LanguageModel? languageModel)
    {
        if (languageModel == null)
        {
            return;
        }

        try
        {
            UpdateFromRawModelName(languageModel.ModelName);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to read LanguageModel.ModelName: {ex.Message}");
        }
    }

    /// <summary>
    /// Probes <see cref="LanguageModel.ModelName"/> in the background once the feature is ready.
    /// Does not trigger model downloads or prompt when the feature is unavailable or not yet ready.
    /// </summary>
    /// <returns>The resolved language model info, or the current cached value if unavailable.</returns>
    public static Task<ResolvedLanguageModelInfo> EnsureInitializedAsync()
    {
        lock (SyncRoot)
        {
            if (_current.Kind != WindowsAiLanguageModelKind.Unknown)
            {
                return Task.FromResult(_current);
            }

            if (_probeTask != null)
            {
                return _probeTask;
            }
        }

        if (WcrApiHelpers.GetApiAvailability(ModelType.WindowsAiLanguageModel) != AIFeatureReadyState.Ready &&
            !WcrApiHelpers.IsModelReadyWorkaround.ContainsKey(ModelType.WindowsAiLanguageModel))
        {
            return Task.FromResult(Current);
        }

        Task<ResolvedLanguageModelInfo> task;
        lock (SyncRoot)
        {
            if (_current.Kind != WindowsAiLanguageModelKind.Unknown)
            {
                return Task.FromResult(_current);
            }

            _probeTask ??= Task.Run(ProbeAsync);
            task = _probeTask;
        }

        return task;
    }

    public static string? GetApiCategory(ModelType apiType, ApiDefinition apiDefinition, ResolvedLanguageModelInfo? info = null)
    {
        if (WcrApiHelpers.IsLanguageModelBacked(apiType))
        {
            return (info ?? Current).DisplayName;
        }

        return apiDefinition.Category;
    }

    public static string GetApiDisplayName(ModelType apiType, ApiDefinition apiDefinition, ResolvedLanguageModelInfo? info = null)
    {
        if (apiType == ModelType.WindowsAiLanguageModelLora)
        {
            return $"{(info ?? Current).DisplayName} LoRA";
        }

        return apiDefinition.Name;
    }

    public static string GetApiReadmeUrl(ModelType apiType, ApiDefinition apiDefinition, ResolvedLanguageModelInfo? info = null)
    {
        if (!WcrApiHelpers.IsLanguageModelBacked(apiType))
        {
            return apiDefinition.ReadmeUrl;
        }

        var resolved = info ?? Current;
        if (apiType == ModelType.WindowsAiLanguageModelLora)
        {
            return resolved.Kind switch
            {
                WindowsAiLanguageModelKind.PhiSilica => PhiSilicaLoraReadmeUrl,
                WindowsAiLanguageModelKind.AionInstruct => AionInstructLoraReadmeUrl,
                _ => apiDefinition.ReadmeUrl,
            };
        }

        return resolved.Kind switch
        {
            WindowsAiLanguageModelKind.PhiSilica => PhiSilicaReadmeUrl,
            WindowsAiLanguageModelKind.AionInstruct => AionInstructReadmeUrl,
            _ => apiDefinition.ReadmeUrl,
        };
    }

    public static string? GetApiSupportedHardwareUrl(ModelType apiType, ApiDefinition apiDefinition, ResolvedLanguageModelInfo? info = null)
    {
        if (!WcrApiHelpers.IsLanguageModelBacked(apiType))
        {
            return apiDefinition.SupportedHardwareUrl;
        }

        var resolved = info ?? Current;
        return resolved.Kind switch
        {
            WindowsAiLanguageModelKind.PhiSilica => PhiSilicaSupportedHardwareUrl,
            WindowsAiLanguageModelKind.AionInstruct => AionInstructSupportedHardwareUrl,
            _ => apiDefinition.SupportedHardwareUrl,
        };
    }

    public static string GetScenarioDisplayName(Scenario scenario, ResolvedLanguageModelInfo? info = null)
    {
        if (scenario.ScenarioType == ScenarioType.TextLoRAAdapters)
        {
            return $"LoRA fine-tuning for {(info ?? Current).DisplayName}";
        }

        return scenario.Name;
    }

    public static string GetScenarioDescription(Scenario scenario, ResolvedLanguageModelInfo? info = null)
    {
        if (scenario.ScenarioType == ScenarioType.TextLoRAAdapters)
        {
            var resolved = info ?? Current;
            return resolved.Kind == WindowsAiLanguageModelKind.Unknown
                ? scenario.Description
                : $"Generate text by fine-tuning {resolved.DisplayName} with a Low Rank Adaptation (LoRA) adapter.";
        }

        return scenario.Description;
    }

    public static string GetMruDisplayName(MostRecentlyUsedItem item, ResolvedLanguageModelInfo? info = null)
    {
        if (item.Type == MostRecentlyUsedItemType.Scenario &&
            string.Equals(item.ItemId, LoRaScenarioId, StringComparison.OrdinalIgnoreCase))
        {
            return $"LoRA fine-tuning for {(info ?? Current).DisplayName}";
        }

        return item.DisplayName;
    }

    public static string? GetMruDescription(MostRecentlyUsedItem item, ResolvedLanguageModelInfo? info = null)
    {
        if (item.Type == MostRecentlyUsedItemType.Scenario &&
            string.Equals(item.ItemId, LoRaScenarioId, StringComparison.OrdinalIgnoreCase))
        {
            var resolved = info ?? Current;
            return resolved.Kind == WindowsAiLanguageModelKind.Unknown
                ? "Generate text by fine-tuning a Windows AI language model with a Low Rank Adaptation (LoRA) adapter."
                : $"Generate text by fine-tuning {resolved.DisplayName} with a Low Rank Adaptation (LoRA) adapter.";
        }

        return item.Description;
    }

    internal static void ResetForTesting()
    {
        lock (SyncRoot)
        {
            _current = UnknownInfo;
            _probeTask = null;
        }
    }

    private static async Task<ResolvedLanguageModelInfo> ProbeAsync()
    {
        try
        {
            using var languageModel = await LanguageModel.CreateAsync();
            return UpdateFromRawModelName(languageModel?.ModelName);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to probe Windows AI LanguageModel identity: {ex.Message}");
            lock (SyncRoot)
            {
                _probeTask = null;
                return _current;
            }
        }
    }

    private static ResolvedLanguageModelInfo SetResolvedInfo(ResolvedLanguageModelInfo resolved)
    {
        bool changed;
        lock (SyncRoot)
        {
            changed = _current != resolved;
            _current = resolved;
        }

        if (changed)
        {
            ModelInfoChanged?.Invoke(null, resolved);
        }

        return resolved;
    }
}