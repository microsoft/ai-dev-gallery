// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.Windows.AI.Video;
using System;

namespace VideoScalerPrototype.Core;

internal sealed record ScalerSettings(
    VideoScalerScenario Scenario,
    VideoScalerExecutionDevice Device,
    VideoScalerQualityPreference Quality,
    int Scale)
{
    public static bool SupportsDevice(VideoScalerScenario scenario, VideoScalerExecutionDevice device)
    {
        return scenario switch
        {
            VideoScalerScenario.FaceFocused => device is VideoScalerExecutionDevice.Automatic
                or VideoScalerExecutionDevice.Cpu or VideoScalerExecutionDevice.Gpu or VideoScalerExecutionDevice.Npu,
            VideoScalerScenario.TextFocused => device is VideoScalerExecutionDevice.Automatic
                or VideoScalerExecutionDevice.Cpu or VideoScalerExecutionDevice.Gpu,
            VideoScalerScenario.Gaming => device is VideoScalerExecutionDevice.Automatic or VideoScalerExecutionDevice.Gpu,
            VideoScalerScenario.Stabilization => device is VideoScalerExecutionDevice.Automatic or VideoScalerExecutionDevice.Cpu,
            _ => false,
        };
    }

    public void Validate()
    {
        if (!SupportsDevice(Scenario, Device))
        {
            throw new ArgumentException("The selected execution device does not support this scenario.");
        }

        if (Scale is not (1 or 2))
        {
            throw new ArgumentException("Select 1x or 2x output.");
        }

        if (Scenario == VideoScalerScenario.Stabilization && (Scale != 1 || Quality != VideoScalerQualityPreference.Automatic))
        {
            throw new ArgumentException("This stabilization example uses 1x output and Automatic quality.");
        }

        if (!Enum.IsDefined(Quality))
        {
            throw new ArgumentException("Select a supported quality preference.");
        }
    }

    public (int Width, int Height) GetOutputSize(int width, int height)
    {
        Validate();
        if (width <= 0 || height <= 0 || width > 16384 / Scale || height > 16384 / Scale)
        {
            throw new ArgumentException("Input and output dimensions must be positive and fit within 16384 pixels per side.");
        }

        return (checked(width * Scale), checked(height * Scale));
    }
}