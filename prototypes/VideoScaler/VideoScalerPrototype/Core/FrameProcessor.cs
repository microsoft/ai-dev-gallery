// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.Graphics.Imaging;
using Microsoft.Windows.AI.Video;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;

namespace VideoScalerPrototype.Core;

internal sealed class FrameProcessor : IDisposable
{
    private readonly ScalerSettings _settings;
    private VideoScaler? _scaler;
    private ImageBuffer? _input;
    private ImageBuffer? _output;
    private byte[] _inputBgra = [];
    private byte[] _inputBgr = [];
    private byte[] _outputBgr = [];
    private byte[] _outputBgra = [];
    private int _width;
    private int _height;
    private int _outputWidth;
    private int _outputHeight;

    private FrameProcessor(VideoScaler scaler, ScalerSettings settings)
    {
        _scaler = scaler;
        _settings = settings;
    }

    public static Task<FrameProcessor> CreateAsync(ScalerSettings settings, CancellationToken cancellationToken)
    {
        settings.Validate();
        return Task.Run(
            async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var operation = VideoScaler.CreateAsync(new VideoScalerCreationOptions
            {
                Scenario = settings.Scenario,
                ExecutionDevice = settings.Device,
                QualityPreference = settings.Quality,
            });
            using CancellationTokenRegistration registration = cancellationToken.Register(operation.Cancel);
            VideoScaler scaler = await operation;
            if (cancellationToken.IsCancellationRequested)
            {
                scaler.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
            }

            return new FrameProcessor(scaler, settings);
        },
            cancellationToken);
    }

    public ProcessedFrame Process(SoftwareBitmap bitmap)
    {
        VideoScaler scaler = _scaler ?? throw new ObjectDisposedException(nameof(FrameProcessor));
        if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
        {
            throw new ArgumentException("Frame processing requires decoded BGRA8 input.", nameof(bitmap));
        }

        PrepareBuffers(bitmap.PixelWidth, bitmap.PixelHeight);
        bitmap.CopyToBuffer(_inputBgra.AsBuffer());
        PixelConversions.BgraToBgr(_inputBgra, _inputBgr);

        long start = Stopwatch.GetTimestamp();
        VideoScalerResult result = scaler.ScaleImageBuffer(_input!, _output!, null);
        double milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (result.Status != VideoScalerStatus.Success)
        {
            throw new InvalidOperationException($"ScaleImageBuffer failed with status {result.Status}.");
        }

        _output!.CopyToByteArray(_outputBgr);
        PixelConversions.BgrToOpaqueBgra(_outputBgr, _outputBgra);
        ProcessedFrame output = new(_outputWidth, _outputHeight, milliseconds);
        try
        {
            output.Bitmap.CopyFromBuffer(_outputBgra.AsBuffer());
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _scaler?.Dispose();
        _scaler = null;
        _input = null;
        _output = null;
        _inputBgra = [];
        _inputBgr = [];
        _outputBgr = [];
        _outputBgra = [];
    }

    private void PrepareBuffers(int width, int height)
    {
        if (width == _width && height == _height)
        {
            return;
        }

        (_outputWidth, _outputHeight) = _settings.GetOutputSize(width, height);
        _inputBgra = new byte[checked(width * height * 4)];
        _inputBgr = new byte[checked(width * height * 3)];
        _outputBgr = new byte[checked(_outputWidth * _outputHeight * 3)];
        _outputBgra = new byte[checked(_outputWidth * _outputHeight * 4)];
        _input = ImageBuffer.CreateForBuffer(_inputBgr.AsBuffer(), ImageBufferPixelFormat.Bgr8, width, height, checked(width * 3));
        _output = ImageBuffer.CreateForBuffer(_outputBgr.AsBuffer(), ImageBufferPixelFormat.Bgr8, _outputWidth, _outputHeight, checked(_outputWidth * 3));
        _width = width;
        _height = height;
    }
}

internal sealed class ProcessedFrame : IDisposable
{
    public ProcessedFrame(int width, int height, double processingMilliseconds)
    {
        Bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        ProcessingMilliseconds = processingMilliseconds;
    }

    public SoftwareBitmap Bitmap { get; }

    public double ProcessingMilliseconds { get; }

    public void Dispose()
    {
        Bitmap.Dispose();
    }
}