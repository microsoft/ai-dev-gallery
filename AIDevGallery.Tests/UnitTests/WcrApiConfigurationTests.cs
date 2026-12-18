// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

// Unit tests for WCR API configuration completeness.
// These tests verify that WcrApiHelpers' internal registration tables
// (CompatibilityCheckers, EnsureReadyFuncs, ImageGeneratorBacked, LanguageModelBacked)
// are consistent with each other and with the source-generated ApiDefinitionDetails.
//
// Purpose: Catch configuration omissions when adding new WCR API model types.
// For example, registering a new ModelType in CompatibilityCheckers but forgetting
// to add it to EnsureReadyFuncs would cause a KeyNotFoundException at runtime.
using AIDevGallery.Helpers;
using AIDevGallery.Models;
using AIDevGallery.Samples;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Windows.AI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace AIDevGallery.Tests.UnitTests;

[TestClass]
public class WcrApiConfigurationTests
{
    private static Dictionary<ModelType, Func<AIFeatureReadyState>> GetCompatibilityCheckers()
    {
        var field = typeof(WcrApiHelpers).GetField(
            "CompatibilityCheckers",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(field, "CompatibilityCheckers field should exist");
        var value = field.GetValue(null) as Dictionary<ModelType, Func<AIFeatureReadyState>>;
        Assert.IsNotNull(value, "CompatibilityCheckers should not be null");
        return value;
    }

    private static HashSet<ModelType> GetImageGeneratorBacked()
    {
        var field = typeof(WcrApiHelpers).GetField(
            "ImageGeneratorBacked",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(field, "ImageGeneratorBacked field should exist");
        var value = field.GetValue(null) as HashSet<ModelType>;
        Assert.IsNotNull(value, "ImageGeneratorBacked should not be null");
        return value;
    }

    private static HashSet<ModelType> GetLanguageModelBacked()
    {
        var field = typeof(WcrApiHelpers).GetField(
            "LanguageModelBacked",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.IsNotNull(field, "LanguageModelBacked field should exist");
        var value = field.GetValue(null) as HashSet<ModelType>;
        Assert.IsNotNull(value, "LanguageModelBacked should not be null");
        return value;
    }

    [TestMethod]
    public void CompatibilityCheckersAndEnsureReadyFuncsHaveSameKeys()
    {
        var checkerKeys = GetCompatibilityCheckers().Keys.ToHashSet();
        var ensureReadyKeys = WcrApiHelpers.EnsureReadyFuncs.Keys.ToHashSet();

        var missingFromEnsureReady = checkerKeys.Except(ensureReadyKeys).ToList();
        var missingFromCheckers = ensureReadyKeys.Except(checkerKeys).ToList();

        Assert.AreEqual(
            0,
            missingFromEnsureReady.Count,
            $"ModelTypes in CompatibilityCheckers but missing from EnsureReadyFuncs: {string.Join(", ", missingFromEnsureReady)}");

        Assert.AreEqual(
            0,
            missingFromCheckers.Count,
            $"ModelTypes in EnsureReadyFuncs but missing from CompatibilityCheckers: {string.Join(", ", missingFromCheckers)}");
    }

    /// <summary>
    /// APIs that intentionally do NOT use the standard GetReadyState/EnsureReadyAsync
    /// availability flow. Each exclusion must have a documented reason.
    ///
    /// - ACI APIs (SemanticSearch, KnowledgeRetrieval, AppIndexCapability):
    ///   Use AppContentIndexer.WaitForIndexCapabilitiesAsync() instead.
    ///   See ModelDetailsHelper.cs: "ACI is a subset of WCRAPIs but without
    ///   the same set of hardware restrictions."
    ///
    /// If you add a new API and this test fails, you likely need to register
    /// it in both CompatibilityCheckers and EnsureReadyFuncs in WcrApiHelpers.cs.
    /// Only add to this exclusion list if the API genuinely uses a different
    /// availability mechanism.
    /// </summary>
    private static readonly HashSet<ModelType> ApisExcludedFromStandardAvailabilityCheck = new()
    {
        ModelType.SemanticSearch,
        ModelType.KnowledgeRetrieval,
        ModelType.AppIndexCapability,
        ModelType.IndexStatistics,
    };

    [TestMethod]
    public void AllNonExcludedApiDefinitionsHaveCompatibilityCheckers()
    {
        var apiTypes = ModelTypeHelpers.ApiDefinitionDetails.Keys
            .Except(ApisExcludedFromStandardAvailabilityCheck)
            .ToHashSet();
        var checkerKeys = GetCompatibilityCheckers().Keys.ToHashSet();

        var missing = apiTypes.Except(checkerKeys).ToList();

        Assert.AreEqual(
            0,
            missing.Count,
            $"API ModelTypes missing from CompatibilityCheckers (add to checkers or to exclusion list with reason): {string.Join(", ", missing)}");
    }

    [TestMethod]
    public void AllNonExcludedApiDefinitionsHaveEnsureReadyFuncs()
    {
        var apiTypes = ModelTypeHelpers.ApiDefinitionDetails.Keys
            .Except(ApisExcludedFromStandardAvailabilityCheck)
            .ToHashSet();
        var ensureReadyKeys = WcrApiHelpers.EnsureReadyFuncs.Keys.ToHashSet();

        var missing = apiTypes.Except(ensureReadyKeys).ToList();

        Assert.AreEqual(
            0,
            missing.Count,
            $"API ModelTypes missing from EnsureReadyFuncs (add to funcs or to exclusion list with reason): {string.Join(", ", missing)}");
    }

    [TestMethod]
    public void ImageGeneratorBackedIsSubsetOfCompatibilityCheckers()
    {
        var imageGeneratorBacked = GetImageGeneratorBacked();
        var checkerKeys = GetCompatibilityCheckers().Keys.ToHashSet();

        var missingFromCheckers = imageGeneratorBacked.Except(checkerKeys).ToList();

        Assert.AreEqual(
            0,
            missingFromCheckers.Count,
            $"ModelTypes in ImageGeneratorBacked but missing from CompatibilityCheckers: {string.Join(", ", missingFromCheckers)}");
    }

    [TestMethod]
    public void LanguageModelBackedIsSubsetOfCompatibilityCheckers()
    {
        var languageModelBacked = GetLanguageModelBacked();
        var checkerKeys = GetCompatibilityCheckers().Keys.ToHashSet();

        var missingFromCheckers = languageModelBacked.Except(checkerKeys).ToList();

        Assert.AreEqual(
            0,
            missingFromCheckers.Count,
            $"ModelTypes in LanguageModelBacked but missing from CompatibilityCheckers: {string.Join(", ", missingFromCheckers)}");
    }

    [TestMethod]
    public void LanguageModelApiDefinitionsUseGenericFallbackBranding()
    {
        foreach (var modelType in GetLanguageModelBacked())
        {
            Assert.AreEqual("Language Model", ModelTypeHelpers.ApiDefinitionDetails[modelType].Category);
        }

        Assert.AreEqual("Language Model LoRA", ModelTypeHelpers.ApiDefinitionDetails[ModelType.WindowsAiLanguageModelLora].Name);
    }

    [TestMethod]
    public void WindowsAiLanguageModelDetailsUseGenericRoutesAndStableIds()
    {
        WindowsAiLanguageModelInfo.ResetForTesting();

        foreach (var (modelType, id, url) in new[]
        {
            (ModelType.WindowsAiLanguageModel, "9b56e116-c142-4be1-827c-cb023743aca2", "file://WindowsAiLanguageModel"),
            (ModelType.WindowsAiLanguageModelLora, "6b319cbc-59e5-4ed0-af33-e7575bee7475", "file://WindowsAiLanguageModelLora")
        })
        {
            var model = ModelDetailsHelper.GetModelDetailsFromApiDefinition(
                modelType,
                ModelTypeHelpers.ApiDefinitionDetails[modelType]);

            Assert.AreEqual(id, model.Id);
            Assert.AreEqual(url, model.Url);
            Assert.AreEqual(modelType == ModelType.WindowsAiLanguageModel, model.IsLanguageModel());
        }
    }

    [TestMethod]
    public void LanguageModelCodeSnippetsUseGenericBranding()
    {
        foreach (var modelType in new[] { ModelType.TextSummarizer, ModelType.TextRewriter })
        {
            var snippet = WcrApiCodeSnippet.Snippets[modelType];

            StringAssert.Contains(snippet, "Windows AI Language Model API");
            Assert.IsFalse(snippet.Contains("Phi Silica", StringComparison.Ordinal));
            Assert.IsFalse(snippet.Contains("Aion Instruct", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public void ImageGeneratorAndLanguageModelBackedDoNotOverlap()
    {
        var imageGeneratorBacked = GetImageGeneratorBacked();
        var languageModelBacked = GetLanguageModelBacked();

        var overlap = imageGeneratorBacked.Intersect(languageModelBacked).ToList();

        Assert.AreEqual(
            0,
            overlap.Count,
            $"ModelTypes should not be in both ImageGeneratorBacked and LanguageModelBacked: {string.Join(", ", overlap)}");
    }

    [TestMethod]
    public void GetStringDescriptionReturnsNonEmptyForNotSupported()
    {
        var allCheckerKeys = GetCompatibilityCheckers().Keys;

        foreach (var modelType in allCheckerKeys)
        {
            var description = WcrApiHelpers.GetStringDescription(
                modelType,
                AIFeatureReadyState.NotSupportedOnCurrentSystem);

            Assert.IsFalse(
                string.IsNullOrEmpty(description),
                $"GetStringDescription should return a non-empty message for {modelType} when NotSupportedOnCurrentSystem");
        }
    }

    [TestMethod]
    public void GetApiCompatibilityNotSupportedUsesNeutralMessaging()
    {
        foreach (var apiType in new[] { ModelType.ImageDescription, ModelType.TextRecognitionOCR, ModelType.SpeechRecognition, ModelType.VideoSuperRes })
        {
            var compatibility = ModelCompatibility.GetApiCompatibility(apiType, AIFeatureReadyState.NotSupportedOnCurrentSystem);

            Assert.AreEqual(ModelCompatibilityState.NotCompatible, compatibility.CompatibilityState);
            Assert.AreEqual("Windows AI API unavailable", compatibility.CompatibilityIssueTitle);
            Assert.AreEqual("This Windows AI API is currently unavailable on this device.", compatibility.CompatibilityIssueDescription);
        }
    }

    [TestMethod]
    [DataRow(AIFeatureReadyState.Ready)]
    [DataRow(AIFeatureReadyState.NotReady)]
    public void GetApiCompatibilityReadyAndNotReadyRemainCompatible(AIFeatureReadyState state)
    {
        var compatibility = ModelCompatibility.GetApiCompatibility(ModelType.ImageDescription, state);

        Assert.AreEqual(ModelCompatibilityState.Compatible, compatibility.CompatibilityState);
        Assert.AreEqual(string.Empty, compatibility.CompatibilityIssueDescription);
    }

    [TestMethod]
    public void GetApiCompatibilityDisabledByUserKeepsExistingMessaging()
    {
        foreach (var (apiType, requirement) in new[]
        {
            (ModelType.ImageDescription, "A Copilot+ PC is required."),
            (ModelType.WindowsAiLanguageModel, "A Copilot+ PC, or a Windows 11 PC with a supported GPU, is required."),
            (ModelType.VideoSuperRes, "A Copilot+ PC, or a Windows 11 PC with a supported GPU or CPU, is required.")
        })
        {
            var compatibility = ModelCompatibility.GetApiCompatibility(apiType, AIFeatureReadyState.DisabledByUser);

            Assert.AreEqual(ModelCompatibilityState.NotCompatible, compatibility.CompatibilityState);
            Assert.AreEqual("This device isn't supported", compatibility.CompatibilityIssueTitle);
            Assert.AreEqual($"{requirement}\nAPI is disabled by the user in the Windows settings.", compatibility.CompatibilityIssueDescription);
        }
    }

    [TestMethod]
    public void GetApiCompatibilityUnknownStateKeepsExistingMessaging()
    {
        var compatibility = ModelCompatibility.GetApiCompatibility(ModelType.ImageDescription, (AIFeatureReadyState)int.MaxValue);

        Assert.AreEqual(ModelCompatibilityState.NotCompatible, compatibility.CompatibilityState);
        Assert.AreEqual("This device isn't supported", compatibility.CompatibilityIssueTitle);
        Assert.AreEqual("A Copilot+ PC is required.\n", compatibility.CompatibilityIssueDescription);
    }

    [TestMethod]
    public void GetApiCompatibilityNotSupportedPreservesInsiderGuidance()
    {
        foreach (var apiType in GetImageGeneratorBacked())
        {
            var compatibility = ModelCompatibility.GetApiCompatibility(apiType, AIFeatureReadyState.NotSupportedOnCurrentSystem);

            Assert.AreEqual(ModelCompatibilityState.NotCompatible, compatibility.CompatibilityState);
            Assert.AreEqual("Windows AI API unavailable", compatibility.CompatibilityIssueTitle);
            Assert.AreEqual(
                "This Windows AI API is currently unavailable on this device. This feature is only available on devices enrolled in the Windows Insider Program (Dev or Beta channel).",
                compatibility.CompatibilityIssueDescription);
        }
    }

    [TestMethod]
    public void GetApiCompatibilityNotSupportedUsesNeutralLanguageModelMessaging()
    {
        foreach (var apiType in GetLanguageModelBacked())
        {
            var compatibility = ModelCompatibility.GetApiCompatibility(apiType, AIFeatureReadyState.NotSupportedOnCurrentSystem);

            Assert.AreEqual(ModelCompatibilityState.NotCompatible, compatibility.CompatibilityState);
            Assert.AreEqual("Windows AI API unavailable", compatibility.CompatibilityIssueTitle);
            Assert.AreEqual(
                "This Windows AI API is currently unavailable on this device.",
                compatibility.CompatibilityIssueDescription);
        }
    }

    [TestMethod]
    [DoNotParallelize]
    public void GetModelCompatibilityAvailabilityExceptionUsesNeutralMessaging()
    {
        var checkers = GetCompatibilityCheckers();
        var originalChecker = checkers[ModelType.ImageDescription];

        try
        {
            checkers[ModelType.ImageDescription] = () => throw new InvalidOperationException("Readiness check failed.");
            var model = ModelDetailsHelper.GetModelDetailsFromApiDefinition(
                ModelType.ImageDescription,
                ModelTypeHelpers.ApiDefinitionDetails[ModelType.ImageDescription]);

            var compatibility = ModelCompatibility.GetModelCompatibility(model);

            Assert.AreEqual(ModelCompatibilityState.NotCompatible, compatibility.CompatibilityState);
            Assert.AreEqual("Windows AI API unavailable", compatibility.CompatibilityIssueTitle);
            Assert.AreEqual("This Windows AI API is currently unavailable on this device.", compatibility.CompatibilityIssueDescription);
        }
        finally
        {
            checkers[ModelType.ImageDescription] = originalChecker;
        }
    }

    [TestMethod]
    public void GetHardwareRequirementInfoLanguageModelBackedMentionsGpu()
    {
        foreach (var modelType in GetLanguageModelBacked())
        {
            var (requirement, _) = WcrApiHelpers.GetHardwareRequirementInfo(modelType);

            StringAssert.Contains(
                requirement,
                "GPU",
                $"LanguageModel-backed {modelType} also runs on GPU, so its requirement should mention GPU.");
        }
    }

    [TestMethod]
    public void GetHardwareRequirementInfoCpuCapableApisMentionCpu()
    {
        foreach (var (modelType, api) in ModelTypeHelpers.ApiDefinitionDetails)
        {
            if (api.SupportedHardwareAccelerators?.Contains(HardwareAccelerator.CPU) != true)
            {
                continue;
            }

            var (requirement, _) = WcrApiHelpers.GetHardwareRequirementInfo(modelType);

            StringAssert.Contains(
                requirement,
                "CPU",
                $"{modelType} also runs on CPU, so its requirement should mention CPU.");
        }
    }

    [TestMethod]
    public void ApiDefinitionsMatchNavigationAndDocumentationSamples()
    {
        Assert.IsFalse(ModelTypeHelpers.DisabledApiTypes.Overlaps(ModelTypeHelpers.ApiDefinitionDetails.Keys));
        CollectionAssert.AreEquivalent(
            ModelTypeHelpers.ApiDefinitionDetails.Keys.ToList(),
            ModelTypeHelpers.ParentMapping[ModelType.WCRAPIs]);

        foreach (var (modelType, api) in ModelTypeHelpers.ApiDefinitionDetails)
        {
            if (!string.IsNullOrWhiteSpace(api.SampleIdToShowInDocs))
            {
                Assert.IsTrue(
                    SampleDetails.Samples.Any(sample => sample.Id == api.SampleIdToShowInDocs),
                    $"{modelType} must reference an available documentation sample.");
            }
        }
    }

    [TestMethod]
    public void GallerySamplesHaveEnabledModelsForEachRequiredSlot()
    {
        foreach (var sample in SampleDetails.Samples)
        {
            Assert.IsTrue(sample.Model1Types.Count > 0 && sample.Model2Types is not { Count: 0 }, $"{sample.Name} has an empty model slot.");
            foreach (var modelType in sample.Model1Types.Concat(sample.Model2Types ?? []))
            {
                Assert.IsFalse(ModelTypeHelpers.DisabledApiTypes.Contains(modelType), $"{sample.Name} still offers disabled API {modelType}.");
            }
        }
    }

    [TestMethod]
    public void LiveTranscriptionKeepsWhisperAndTracksSpeechRecognitionAvailability()
    {
        var modelTypes = SampleDetails.Samples
            .Where(sample => sample.Scenario == ScenarioType.AudioAndVideoTranscribeLiveAudio)
            .SelectMany(sample => sample.Model1Types)
            .ToList();

        CollectionAssert.Contains(modelTypes, ModelType.Whisper);
        Assert.AreEqual(
            ModelTypeHelpers.ApiDefinitionDetails.ContainsKey(ModelType.SpeechRecognition),
            modelTypes.Contains(ModelType.SpeechRecognition));
    }

    [TestMethod]
    public void GetHardwareRequirementInfoNpuOnlyFallsBackToDefault()
    {
        // OCR has no SupportedHardwareAccelerators in apis.json, so it is NPU-only and should
        // fall back to the generic Copilot+ PC requirement rather than mention GPU or CPU.
        var (requirement, learnMoreUri) = WcrApiHelpers.GetHardwareRequirementInfo(ModelType.TextRecognitionOCR);

        Assert.AreEqual("A Copilot+ PC is required.", requirement);
        StringAssert.Contains(learnMoreUri, "supported-hardware");
    }

    [TestMethod]
    public void GetHardwareRequirementInfoAllApisHaveValidLearnMoreUri()
    {
        foreach (var modelType in ModelTypeHelpers.ApiDefinitionDetails.Keys)
        {
            var (_, learnMoreUri) = WcrApiHelpers.GetHardwareRequirementInfo(modelType);

            Assert.IsTrue(
                Uri.TryCreate(learnMoreUri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps,
                $"GetHardwareRequirementInfo should return a valid https URL for {modelType}, got '{learnMoreUri}'.");
        }
    }

    [TestMethod]
    [DataRow("21f2c4a5-3d8e-4b7a-9c0f-6d2e5f3b1c8d")]
    [DataRow("3e392b7f-02a8-45e0-bed1-f75186368f12")]
    [DataRow("3b0582ef-3278-489a-8f71-3ee1379aed2b")]
    [DataRow("69e816fe-1893-4884-bea6-b3d247951a6b")]
    [DataRow("ff611809-aa53-47e1-a5d9-5210f01b2e3d")]
    [DataRow("a7d4e8f3-2b6c-4f9a-b1e5-3c7d9a8e5f2b")]
    public void LanguageModelSampleExportsDoNotRequireTokenConfiguration(string sampleId)
    {
        var sample = SampleDetails.Samples.Single(s => s.Id == sampleId);
        var source = sample.GetCleanCSCode(GetExportModelInfos(sample), forExport: true);

        StringAssert.Contains(source, "LanguageModel.GetReadyState()");
        Assert.IsFalse(
            source.Contains(nameof(WindowsAiLanguageModelInfo), StringComparison.Ordinal),
            "Exported sample code must not reference internal Gallery model identity helpers.");
        AssertNoLanguageModelTokenConfiguration(source);
    }

    [TestMethod]
    public void LanguageModelSharedClientExportDoesNotRequireTokenConfiguration()
    {
        var source = SharedCodeHelpers.GetSource(SharedCodeEnum.WindowsAiLanguageModelClient);

        StringAssert.Contains(source, "LanguageModel.GetReadyState()");
        Assert.IsFalse(
            source.Contains(nameof(WindowsAiLanguageModelInfo), StringComparison.Ordinal),
            "Exported shared client code must stay self-contained.");
        AssertNoLanguageModelTokenConfiguration(source);
    }

    [TestMethod]
    public void AppContentSearchExportKeepsItsSeparateAccessNotice()
    {
        var sample = SampleDetails.Samples.First(s => s.IsAppContentSearchSample());
        var source = sample.GetCleanCSCode(GetExportModelInfos(sample), forExport: true);

        StringAssert.Contains(source, "com.microsoft.windows.ai.appcontentindexer");
        StringAssert.Contains(source, "LimitedAccessFeatures.TryUnlockFeature");
        StringAssert.Contains(source, "production app");
    }

    private static Dictionary<ModelType, (ExpandedModelDetails ExpandedModelDetails, string ModelPathStr)> GetExportModelInfos(Sample sample)
    {
        return sample.Model1Types.Take(1)
            .Concat(sample.Model2Types?.Take(1) ?? [])
            .ToDictionary(
                type => type,
                type => (
                    new ExpandedModelDetails("test", $"file://{type}", $"file://{type}", 0, HardwareAccelerator.NPU),
                    $"@\"file://{type}\""));
    }

    private static void AssertNoLanguageModelTokenConfiguration(string source)
    {
        foreach (var token in new[]
        {
            "LimitedAccessFeaturesHelper",
            "_YOUR_LAF_TOKEN_",
            "_YOUR_PUBLISHER_ID_",
            "TryUnlockFeature",
            "com.microsoft.windows.ai.languagemodel"
        })
        {
            Assert.IsFalse(
                source.Contains(token, StringComparison.Ordinal),
                $"Exported LanguageModel code must not require {token}.");
        }
    }
}