// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Helpers;
using AIDevGallery.Models;
using AIDevGallery.Samples;
using AIDevGallery.Utils;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace AIDevGallery.Tests.UnitTests;

[TestClass]
[DoNotParallelize]
public class WindowsAiLanguageModelInfoTests
{
    [TestInitialize]
    public void TestInitialize()
    {
        WindowsAiLanguageModelInfo.ResetForTesting();
    }

    [TestCleanup]
    public void TestCleanup()
    {
        WindowsAiLanguageModelInfo.ResetForTesting();
    }

    [TestMethod]
    [DataRow("", nameof(WindowsAiLanguageModelKind.PhiSilica), "Phi Silica")]
    [DataRow("   ", nameof(WindowsAiLanguageModelKind.PhiSilica), "Phi Silica")]
    [DataRow(null, nameof(WindowsAiLanguageModelKind.PhiSilica), "Phi Silica")]
    [DataRow("Phi", nameof(WindowsAiLanguageModelKind.PhiSilica), "Phi Silica")]
    [DataRow("phi", nameof(WindowsAiLanguageModelKind.PhiSilica), "Phi Silica")]
    [DataRow("PhiSilica", nameof(WindowsAiLanguageModelKind.PhiSilica), "Phi Silica")]
    [DataRow("Phi Silica", nameof(WindowsAiLanguageModelKind.PhiSilica), "Phi Silica")]
    [DataRow("AionInstruct", nameof(WindowsAiLanguageModelKind.AionInstruct), "Aion Instruct")]
    [DataRow("aioninstruct", nameof(WindowsAiLanguageModelKind.AionInstruct), "Aion Instruct")]
    [DataRow("Aion Instruct", nameof(WindowsAiLanguageModelKind.AionInstruct), "Aion Instruct")]
    [DataRow("FutureModel", nameof(WindowsAiLanguageModelKind.Other), "FutureModel")]
    public void ResolveFromApiModelNameMapsExpectedDisplayNames(
        string? rawName,
        string expectedKindName,
        string expectedDisplayName)
    {
        var expectedKind = Enum.Parse<WindowsAiLanguageModelKind>(expectedKindName);
        var resolved = WindowsAiLanguageModelInfo.ResolveFromApiModelName(rawName);

        Assert.AreEqual(expectedKind, resolved.Kind);
        Assert.AreEqual(expectedDisplayName, resolved.DisplayName);
    }

    [TestMethod]
    public void UnresolvedStateUsesNeutralLanguageModelLabels()
    {
        Assert.IsFalse(WindowsAiLanguageModelInfo.IsResolved);
        Assert.AreEqual("Language Model", WindowsAiLanguageModelInfo.CurrentDisplayName);

        var textGenDef = ModelTypeHelpers.ApiDefinitionDetails[ModelType.WindowsAiLanguageModel];
        var loraDef = ModelTypeHelpers.ApiDefinitionDetails[ModelType.WindowsAiLanguageModelLora];
        var loraScenario = ScenarioCategoryHelpers.AllScenarioCategories
            .SelectMany(category => category.Scenarios)
            .Single(scenario => scenario.ScenarioType == ScenarioType.TextLoRAAdapters);

        Assert.AreEqual("Language Model", WindowsAiLanguageModelInfo.GetApiCategory(ModelType.WindowsAiLanguageModel, textGenDef));
        Assert.AreEqual("Text Generation", WindowsAiLanguageModelInfo.GetApiDisplayName(ModelType.WindowsAiLanguageModel, textGenDef));
        Assert.AreEqual("Language Model LoRA", WindowsAiLanguageModelInfo.GetApiDisplayName(ModelType.WindowsAiLanguageModelLora, loraDef));
        Assert.AreEqual("LoRA fine-tuning for Language Model", WindowsAiLanguageModelInfo.GetScenarioDisplayName(loraScenario));
    }

    [TestMethod]
    [DataRow("Phi", "Phi Silica")]
    [DataRow("", "Phi Silica")]
    [DataRow("AionInstruct", "Aion Instruct")]
    public void DynamicUiLabelsUpdateForActiveLanguageModel(string apiModelName, string expectedDisplayName)
    {
        WindowsAiLanguageModelInfo.UpdateFromRawModelName(apiModelName);

        Assert.IsTrue(WindowsAiLanguageModelInfo.IsResolved);
        Assert.AreEqual(expectedDisplayName, WindowsAiLanguageModelInfo.CurrentDisplayName);

        var textGenDef = ModelTypeHelpers.ApiDefinitionDetails[ModelType.WindowsAiLanguageModel];
        var loraDef = ModelTypeHelpers.ApiDefinitionDetails[ModelType.WindowsAiLanguageModelLora];
        var ocrDef = ModelTypeHelpers.ApiDefinitionDetails[ModelType.TextRecognitionOCR];
        var loraScenario = ScenarioCategoryHelpers.AllScenarioCategories
            .SelectMany(category => category.Scenarios)
            .Single(scenario => scenario.ScenarioType == ScenarioType.TextLoRAAdapters);

        Assert.AreEqual(expectedDisplayName, WindowsAiLanguageModelInfo.GetApiCategory(ModelType.WindowsAiLanguageModel, textGenDef));
        Assert.AreEqual(expectedDisplayName, WindowsAiLanguageModelInfo.GetApiCategory(ModelType.TextSummarizer, ModelTypeHelpers.ApiDefinitionDetails[ModelType.TextSummarizer]));
        Assert.AreEqual("Text Generation", WindowsAiLanguageModelInfo.GetApiDisplayName(ModelType.WindowsAiLanguageModel, textGenDef));
        Assert.AreEqual($"{expectedDisplayName} LoRA", WindowsAiLanguageModelInfo.GetApiDisplayName(ModelType.WindowsAiLanguageModelLora, loraDef));
        Assert.AreEqual(ocrDef.Name, WindowsAiLanguageModelInfo.GetApiDisplayName(ModelType.TextRecognitionOCR, ocrDef));
        Assert.AreEqual($"LoRA fine-tuning for {expectedDisplayName}", WindowsAiLanguageModelInfo.GetScenarioDisplayName(loraScenario));
        StringAssert.Contains(WindowsAiLanguageModelInfo.GetScenarioDescription(loraScenario), expectedDisplayName);

        var mru = new MostRecentlyUsedItem
        {
            Type = MostRecentlyUsedItemType.Scenario,
            ItemId = WindowsAiLanguageModelInfo.LoRaScenarioId,
            DisplayName = "LoRA fine-tuning for Aion Instruct",
            Description = "Old description",
        };
        Assert.AreEqual($"LoRA fine-tuning for {expectedDisplayName}", WindowsAiLanguageModelInfo.GetMruDisplayName(mru));
        StringAssert.Contains(WindowsAiLanguageModelInfo.GetMruDescription(mru), expectedDisplayName);
    }

    [TestMethod]
    public void ModelInfoChangedFiresOnlyWhenValueChanges()
    {
        int eventCount = 0;
        ResolvedLanguageModelInfo lastInfo = default;
        void Handler(object? sender, ResolvedLanguageModelInfo info)
        {
            eventCount++;
            lastInfo = info;
        }

        WindowsAiLanguageModelInfo.ModelInfoChanged += Handler;
        try
        {
            WindowsAiLanguageModelInfo.UpdateFromRawModelName("AionInstruct");
            Assert.AreEqual(1, eventCount);
            Assert.AreEqual("Aion Instruct", lastInfo.DisplayName);

            WindowsAiLanguageModelInfo.UpdateFromRawModelName("AionInstruct");
            Assert.AreEqual(1, eventCount);

            WindowsAiLanguageModelInfo.UpdateFromRawModelName("Phi");
            Assert.AreEqual(2, eventCount);
            Assert.AreEqual("Phi Silica", lastInfo.DisplayName);
        }
        finally
        {
            WindowsAiLanguageModelInfo.ModelInfoChanged -= Handler;
        }
    }
}