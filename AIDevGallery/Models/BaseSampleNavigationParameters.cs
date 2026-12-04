// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.ExternalModelUtils;
using AIDevGallery.Helpers;
using AIDevGallery.Samples.SharedCode;
using AIDevGallery.Utils;
using Microsoft.Extensions.AI;
using Microsoft.Windows.AI.Text;
using System.Threading;
using System.Threading.Tasks;

namespace AIDevGallery.Models;

internal abstract class BaseSampleNavigationParameters(TaskCompletionSource sampleLoadedCompletionSource, CancellationToken loadingCanceledToken)
{
    public CancellationToken CancellationToken { get; private set; } = loadingCanceledToken;
    public TaskCompletionSource SampleLoadedCompletionSource { get; set; } = sampleLoadedCompletionSource;

    protected abstract string ChatClientModelPath { get; }
    protected abstract HardwareAccelerator ChatClientHardwareAccelerator { get; }
    protected abstract LlmPromptTemplate? ChatClientPromptTemplate { get; }

    public abstract WinMlSampleOptions WinMlSampleOptions { get; }

    public void NotifyCompletion()
    {
        SampleLoadedCompletionSource.SetResult();
    }

    public async Task<IChatClient?> GetIChatClientAsync()
    {
        if (ChatClientModelPath == $"file://{ModelType.WindowsAiLanguageModel}")
        {
            var client = await WindowsAiLanguageModelClient.CreateAsync(CancellationToken).ConfigureAwait(false);
            if (client?.GetService<LanguageModel>() is LanguageModel languageModel)
            {
                WindowsAiLanguageModelInfo.UpdateFromLanguageModel(languageModel);
            }

            return client;
        }
        else if (ExternalModelHelper.IsUrlFromExternalProvider(ChatClientModelPath))
        {
            if (ChatClientHardwareAccelerator == HardwareAccelerator.FOUNDRYLOCAL)
            {
                await FoundryLocalModelProvider.Instance.EnsureModelReadyAsync(ChatClientModelPath, CancellationToken).ConfigureAwait(false);
            }

            return ExternalModelHelper.GetIChatClient(ChatClientModelPath);
        }

        return await OnnxRuntimeGenAIChatClientFactory.CreateAsync(
            ChatClientModelPath,
            ChatClientPromptTemplate,
            null,
            CancellationToken).ConfigureAwait(false);
    }

    internal abstract void SendSampleInteractionEvent(string? customInfo = null);
}