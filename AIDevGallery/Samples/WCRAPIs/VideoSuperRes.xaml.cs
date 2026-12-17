// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using AIDevGallery.Models;
using AIDevGallery.Samples.Attributes;
using CommunityToolkit.WinUI.Controls;
using CommunityToolkit.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.AI;
using Microsoft.Windows.AI.MachineLearning;
using Microsoft.Windows.AI.Video;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Media;

namespace AIDevGallery.Samples.WCRAPIs;

[GallerySample(
    Name = "Video Super Resolution",
    Model1Types = [ModelType.VideoSuperRes],
    Scenario = ScenarioType.AudioAndVideoVideoSuperResolution,
    NugetPackageReferences = [
        "CommunityToolkit.WinUI.Controls.CameraPreview",
        "System.Drawing.Common"
    ],
    Id = "c3252e18-1d47-4689-adae-78fc66968650",
    Icon = "\uE714")]
internal sealed partial class VideoSuperRes : BaseSamplePage
{
    private readonly SemaphoreSlim _frameProcessingLock = new(1, 1);
    private CancellationTokenSource? _session;
    private bool _isUnloaded;
    private VideoScaler? _videoScaler;
    private VideoFrame? _outputVideoFrame;
    private SoftwareBitmapSource? _bitmapSource;
    private int _outputWidth;
    private int _outputHeight;
    private int _originalImageWidth = 1280;
    private int _originalImageHeight = 720;

    public VideoSuperRes()
    {
        this.Unloaded += VideoSuperResUnloaded;
        this.InitializeComponent();
    }

    private async void VideoSuperResUnloaded(object sender, RoutedEventArgs e)
    {
        _isUnloaded = true;
        await StopAsync();
    }

    private async Task StopAsync(Exception? error = null)
    {
        if (_session is not { } session)
        {
            return;
        }

        _session = null;
        var wasCanceled = session.IsCancellationRequested;
        session.Cancel();
        ProcessedVideoImage.Source = null;
        await _frameProcessingLock.WaitAsync();
        try
        {
            CameraPreviewControl.PreviewFailed -= CameraPreviewControl_PreviewFailed;
            CameraPreviewControl.SizeChanged -= CameraPreviewControl_SizeChanged;
            if (CameraPreviewControl.CameraHelper is { } cameraHelper)
            {
                cameraHelper.FrameArrived -= CameraPreviewControl_FrameArrived;
                try
                {
                    CameraPreviewControl.Stop();
                }
                finally
                {
                    await cameraHelper.CleanUpAsync();
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to stop camera preview: {ex.Message}");
        }
        finally
        {
            _bitmapSource?.Dispose();
            _bitmapSource = null;
            _outputVideoFrame?.Dispose();
            _outputVideoFrame = null;
            _videoScaler?.Dispose();
            _videoScaler = null;
            session.Dispose();
            _frameProcessingLock.Release();
        }

        if (error != null && !wasCanceled && !_isUnloaded)
        {
            ShowException(error, $"Video Super Resolution failed: {error.Message}");
        }
    }

    protected override async Task LoadModelAsync(SampleNavigationParameters sampleParams)
    {
        _isUnloaded = false;
        _session = CancellationTokenSource.CreateLinkedTokenSource(sampleParams.CancellationToken);
        var token = _session.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            if (VideoScaler.GetReadyState() != AIFeatureReadyState.Ready)
            {
                await StopAsync(new InvalidOperationException("This feature is currently unavailable on this device."));
                return;
            }

            await StartAsync(token);
        }
        catch (Exception ex)
        {
            await StopAsync(ex);
        }
        finally
        {
            sampleParams.NotifyCompletion();
        }
    }

    private async Task StartAsync(CancellationToken token)
    {
        await _frameProcessingLock.WaitAsync(token);
        try
        {
            var catalog = ExecutionProviderCatalog.GetDefault();
            await catalog.EnsureAndRegisterCertifiedAsync().AsTask(token);
            token.ThrowIfCancellationRequested();

            _videoScaler = await VideoScaler.CreateAsync();
            token.ThrowIfCancellationRequested();

            CameraPreviewControl.PreviewFailed += CameraPreviewControl_PreviewFailed;
            await CameraPreviewControl.StartAsync();
            token.ThrowIfCancellationRequested();

            CameraPreviewControl.CameraHelper.FrameArrived += CameraPreviewControl_FrameArrived;
            CameraPreviewControl.SizeChanged += CameraPreviewControl_SizeChanged;
        }
        finally
        {
            _frameProcessingLock.Release();
        }
    }

    private async void CameraPreviewControl_PreviewFailed(object? sender, PreviewFailedEventArgs e)
    {
        await StopAsync(new InvalidOperationException($"Camera preview failed: {e.Error}"));
    }

    private void CameraPreviewControl_FrameArrived(object? sender, FrameEventArgs e)
    {
        if (!_frameProcessingLock.Wait(0))
        {
            return;
        }

        VideoFrame? frame = null;
        try
        {
            frame = e.VideoFrame;
            if (frame != null && DispatcherQueue.TryEnqueue(async () => await ProcessFrameAsync(frame)))
            {
                return;
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to queue camera frame: {ex.Message}");
        }

        ReleaseFrame(frame);
    }

    private void ReleaseFrame(VideoFrame? frame)
    {
        try
        {
            frame?.Dispose();
        }
        finally
        {
            _frameProcessingLock.Release();
        }
    }

    private async Task ProcessFrameAsync(VideoFrame frame)
    {
        Exception? failure = null;
        try
        {
            if (_session is not { IsCancellationRequested: false } session || _videoScaler is not { } scaler)
            {
                return;
            }

            using var bitmap = await Task.Run(() => ScaleFrameAsync(frame, scaler), session.Token);
            if (session.IsCancellationRequested)
            {
                return;
            }

            _bitmapSource ??= new SoftwareBitmapSource();
            await _bitmapSource.SetBitmapAsync(bitmap);
            if (!session.IsCancellationRequested && ProcessedVideoImage.Source == null)
            {
                ProcessedVideoImage.Source = _bitmapSource;
            }
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            ReleaseFrame(frame);
        }

        if (failure != null)
        {
            await StopAsync(failure);
        }
    }

    private async Task<SoftwareBitmap> ScaleFrameAsync(VideoFrame videoFrame, VideoScaler scaler)
    {
        var inputSurface = videoFrame.Direct3DSurface;
        using var inputFrame = inputSurface == null && videoFrame.SoftwareBitmap is { } bitmap
            ? VideoFrame.CreateAsDirect3D11SurfaceBacked(DirectXPixelFormat.NV12, bitmap.PixelWidth, bitmap.PixelHeight)
            : null;
        if (inputFrame != null)
        {
            await videoFrame.CopyToAsync(inputFrame);
            inputSurface = inputFrame.Direct3DSurface;
        }

        if (inputSurface == null)
        {
            throw new InvalidOperationException("The camera frame has no readable video surface.");
        }

        var size = inputSurface.Description;
        if (_outputVideoFrame == null || _outputWidth != size.Width || _outputHeight != size.Height)
        {
            var outputFrame = VideoFrame.CreateAsDirect3D11SurfaceBacked(
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                size.Width,
                size.Height);
            _outputVideoFrame?.Dispose();
            _outputVideoFrame = outputFrame;
            _outputWidth = size.Width;
            _outputHeight = size.Height;
        }

        var outputSurface = _outputVideoFrame.Direct3DSurface
            ?? throw new InvalidOperationException("Could not create the enhanced video surface.");
        var result = scaler.Scale(inputSurface, outputSurface, new VideoScalerOptions());
        if (result.Status != VideoScalerStatus.Success)
        {
            throw new InvalidOperationException($"Could not enhance the frame ({result.Status}).");
        }

        return await SoftwareBitmap.CreateCopyFromSurfaceAsync(outputSurface, BitmapAlphaMode.Premultiplied);
    }

    private void CameraPreviewControl_SizeChanged(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        UpdateCameraPreviewSize();
    }

    private void UpdateCameraPreviewSize()
    {
        var ratio = _originalImageWidth / (float)_originalImageHeight;
        var container = (Grid)CameraPreviewControl.Parent;

        if (container.ActualWidth / container.ActualHeight > ratio)
        {
            CameraPreviewControl.Width = container.ActualHeight * ratio;
            CameraPreviewControl.Height = container.ActualHeight;
        }
        else
        {
            CameraPreviewControl.Width = container.ActualWidth;
            CameraPreviewControl.Height = container.ActualWidth / ratio;
        }
    }
}