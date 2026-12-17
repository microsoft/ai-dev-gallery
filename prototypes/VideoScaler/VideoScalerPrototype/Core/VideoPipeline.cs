// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.DirectX;
using Windows.Graphics.Imaging;
using Windows.Media;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Playback;
using Windows.Storage;

namespace VideoScalerPrototype.Core;

internal sealed class VideoPipeline : IAsyncDisposable
{
    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly SemaphoreSlim _frameGate = new(1, 1);
    private readonly Func<SoftwareBitmap, ProcessedFrame, long, TimeSpan?, Task> _presentFrame;
    private readonly Action<long, Exception?, string> _sourceStopped;
    private MediaCapture? _camera;
    private MediaFrameReader? _reader;
    private MediaPlayer? _player;
    private MediaSource? _mediaSource;
    private VideoFrame? _fileFrame;
    private FrameProcessor? _processor;
    private CancellationTokenSource? _sessionCancellation;
    private TaskCompletionSource? _fileOpened;
    private long _generation;
    private bool _active;
    private bool _paused;
    private bool _preparing;
    private Exception? _sourceFailure;
    private bool _disposed;

    public VideoPipeline(
        Func<SoftwareBitmap, ProcessedFrame, long, TimeSpan?, Task> presentFrame,
        Action<long, Exception?, string> sourceStopped)
    {
        _presentFrame = presentFrame;
        _sourceStopped = sourceStopped;
    }

    public bool IsActive => Volatile.Read(ref _active);

    public bool IsVideoFile => _player is not null;

    public bool IsPaused => Volatile.Read(ref _paused);

    public bool IsCurrent(long generation)
    {
        return !_disposed && generation == Interlocked.Read(ref _generation);
    }

    public bool CanPresent(long generation)
    {
        return IsCurrent(generation) && IsActive;
    }

    public async Task StartCameraAsync(ScalerSettings settings, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await StopCoreAsync();
            cancellationToken.ThrowIfCancellationRequested();
            BeginPreparation();
            _sessionCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            CancellationToken token = _sessionCancellation.Token;
            _processor = await FrameProcessor.CreateAsync(settings, token);
            _camera = new MediaCapture();
            _camera.Failed += CameraFailed;
            await _camera.InitializeAsync(new MediaCaptureInitializationSettings
            {
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.SharedReadOnly,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            }).AsTask(token);

            MediaFrameSource source = _camera.FrameSources.Values.FirstOrDefault(candidate =>
                candidate.Info.SourceKind == MediaFrameSourceKind.Color &&
                candidate.Info.MediaStreamType is MediaStreamType.VideoPreview or MediaStreamType.VideoRecord)
                ?? throw new InvalidOperationException("No color camera stream is available. You can open a video file instead.");
            _reader = await _camera.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8).AsTask(token);
            _reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            _reader.FrameArrived += CameraFrameArrived;
            ActivateSession();

            MediaFrameReaderStartStatus status = await _reader.StartAsync().AsTask(token);
            if (status != MediaFrameReaderStartStatus.Success)
            {
                throw new InvalidOperationException($"Camera start failed: {status}. Check camera access or choose a video file.");
            }

            token.ThrowIfCancellationRequested();
            lock (_stateLock)
            {
                if (_sourceFailure is not null)
                {
                    throw new InvalidOperationException("The camera failed during startup.", _sourceFailure);
                }
            }
        }
        catch (Exception error)
        {
            await CleanUpFailedStartAsync(error);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StartFileAsync(StorageFile file, ScalerSettings settings, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await StopCoreAsync();
            cancellationToken.ThrowIfCancellationRequested();
            BeginPreparation();
            _sessionCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            CancellationToken token = _sessionCancellation.Token;
            _fileOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _player = new MediaPlayer
            {
                AutoPlay = false,
                IsVideoFrameServerEnabled = true,
                IsMuted = true,
            };
            _player.MediaOpened += FileOpened;
            _player.MediaFailed += FileFailed;
            _player.MediaEnded += FileEnded;
            _player.VideoFrameAvailable += FileFrameAvailable;
            _mediaSource = MediaSource.CreateFromStorageFile(file);
            _player.Source = _mediaSource;
            await _fileOpened.Task.WaitAsync(token);
            if (_player.PlaybackSession.NaturalVideoWidth == 0 || _player.PlaybackSession.NaturalVideoHeight == 0)
            {
                throw new InvalidOperationException("The selected file does not contain a supported video stream.");
            }

            _processor = await FrameProcessor.CreateAsync(settings, token);
            token.ThrowIfCancellationRequested();
            ActivateSession();

            _player.Play();
        }
        catch (Exception error)
        {
            await CleanUpFailedStartAsync(error);
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public void SetPaused(bool paused)
    {
        if (_player is null || !IsActive)
        {
            return;
        }

        lock (_stateLock)
        {
            _paused = paused;
        }

        if (paused)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }
    }

    public async Task StopAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _lifecycleGate.WaitAsync();
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await StopAsync();
        }
        finally
        {
            lock (_stateLock)
            {
                _disposed = true;
            }

            _frameGate.Dispose();
            _lifecycleGate.Dispose();
        }
    }

    private async Task CleanUpFailedStartAsync(Exception original)
    {
        try
        {
            await StopCoreAsync();
        }
        catch (Exception cleanup)
        {
            throw new AggregateException("Initialization failed and cleanup reported another error.", original, cleanup);
        }
    }

    private void BeginPreparation()
    {
        lock (_stateLock)
        {
            _preparing = true;
            _sourceFailure = null;
        }
    }

    private void ActivateSession()
    {
        lock (_stateLock)
        {
            if (_sourceFailure is not null)
            {
                throw new InvalidOperationException("The media source failed during startup.", _sourceFailure);
            }

            _preparing = false;
            _active = true;
        }
    }

    private async Task StopCoreAsync()
    {
        lock (_stateLock)
        {
            _active = false;
            _paused = false;
            _preparing = false;
            _sourceFailure = null;
            Interlocked.Increment(ref _generation);
        }

        _sessionCancellation?.Cancel();
        List<Exception> errors = [];
        if (_reader is not null)
        {
            _reader.FrameArrived -= CameraFrameArrived;
            try
            {
                await _reader.StopAsync();
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        if (_camera is not null)
        {
            _camera.Failed -= CameraFailed;
        }

        if (_player is not null)
        {
            _player.MediaOpened -= FileOpened;
            _player.MediaFailed -= FileFailed;
            _player.MediaEnded -= FileEnded;
            _player.VideoFrameAvailable -= FileFrameAvailable;
            try
            {
                _player.Pause();
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        // A synchronous ScaleImageBuffer call must finish before its resources are closed.
        await _frameGate.WaitAsync();
        try
        {
            foreach (IDisposable? resource in new IDisposable?[] { _reader, _camera, _fileFrame, _player, _mediaSource, _processor, _sessionCancellation })
            {
                try
                {
                    resource?.Dispose();
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }

            _reader = null;
            _camera = null;
            _fileFrame = null;
            _player = null;
            _mediaSource = null;
            _processor = null;
            _sessionCancellation = null;
            _fileOpened = null;
        }
        finally
        {
            _frameGate.Release();
        }

        if (errors.Count != 0)
        {
            throw new AggregateException("Could not cleanly stop every video resource.", errors);
        }
    }

    private bool TryBeginFrame(object sender, out long generation, out CancellationToken token)
    {
        lock (_stateLock)
        {
            generation = _generation;
            token = CancellationToken.None;
            if (_disposed || !_active || _paused ||
                (!ReferenceEquals(sender, _reader) && !ReferenceEquals(sender, _player)))
            {
                return false;
            }

            token = _sessionCancellation!.Token;
            return _frameGate.Wait(0, CancellationToken.None);
        }
    }

    private async void CameraFrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (!TryBeginFrame(sender, out long generation, out CancellationToken token))
        {
            return;
        }

        try
        {
            SoftwareBitmap input;
            using (MediaFrameReference? frame = sender.TryAcquireLatestFrame())
            {
                VideoMediaFrame? video = frame?.VideoMediaFrame;
                if (video is null)
                {
                    return;
                }

                if (video.SoftwareBitmap is SoftwareBitmap borrowedBitmap)
                {
                    input = SoftwareBitmap.Convert(borrowedBitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                }
                else if (video.Direct3DSurface is { } surface)
                {
                    using SoftwareBitmap copy = await SoftwareBitmap.CreateCopyFromSurfaceAsync(surface);
                    input = SoftwareBitmap.Convert(copy, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
                }
                else
                {
                    throw new InvalidOperationException("The camera supplied a frame without readable image data.");
                }
            }

            using (input)
            {
                await ProcessFrameAsync(input, generation, null, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            FailSession(generation, error, "Camera frame processing failed.");
        }
        finally
        {
            _frameGate.Release();
        }
    }

    private async void FileFrameAvailable(MediaPlayer sender, object args)
    {
        if (!TryBeginFrame(sender, out long generation, out CancellationToken token))
        {
            return;
        }

        try
        {
            int width = checked((int)sender.PlaybackSession.NaturalVideoWidth);
            int height = checked((int)sender.PlaybackSession.NaturalVideoHeight);
            if (width <= 0 || height <= 0)
            {
                return;
            }

            if (_fileFrame is null || _fileFrame.Direct3DSurface.Description.Width != width ||
                _fileFrame.Direct3DSurface.Description.Height != height)
            {
                _fileFrame?.Dispose();
                _fileFrame = VideoFrame.CreateAsDirect3D11SurfaceBacked(DirectXPixelFormat.B8G8R8A8UIntNormalized, width, height);
            }

            sender.CopyFrameToVideoSurface(_fileFrame.Direct3DSurface);
            TimeSpan position = sender.PlaybackSession.Position;
            using SoftwareBitmap input = await SoftwareBitmap.CreateCopyFromSurfaceAsync(
                _fileFrame.Direct3DSurface, BitmapAlphaMode.Premultiplied);
            await ProcessFrameAsync(input, generation, position, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            FailSession(generation, error, "Video frame processing failed.");
        }
        finally
        {
            _frameGate.Release();
        }
    }

    private async Task ProcessFrameAsync(SoftwareBitmap input, long generation, TimeSpan? position, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FrameProcessor processor = _processor ?? throw new InvalidOperationException("The scaler is not initialized.");
        using ProcessedFrame output = await Task.Run(() => processor.Process(input), token);
        if (CanPresent(generation))
        {
            await _presentFrame(input, output, generation, position);
        }
    }

    private void FailSession(long generation, Exception? error, string message)
    {
        lock (_stateLock)
        {
            if (_disposed || generation != _generation || !_active)
            {
                return;
            }

            _active = false;
        }

        _sourceStopped(generation, error, message);
    }

    private void CameraFailed(MediaCapture sender, MediaCaptureFailedEventArgs args)
    {
        SourceFailed(sender, new InvalidOperationException($"Camera error 0x{args.Code:X8}: {args.Message}"), "Camera capture failed.");
    }

    private void FileOpened(MediaPlayer sender, object args)
    {
        lock (_stateLock)
        {
            if (ReferenceEquals(sender, _player) && _preparing)
            {
                _fileOpened?.TrySetResult();
            }
        }
    }

    private void FileFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        InvalidOperationException error = new($"Media playback failed ({args.Error}): {args.ErrorMessage}", args.ExtendedErrorCode);
        SourceFailed(sender, error, "The file could not be decoded. Codec availability depends on Windows.");
    }

    private void FileEnded(MediaPlayer sender, object args)
    {
        long generation;
        lock (_stateLock)
        {
            if (_disposed || !ReferenceEquals(sender, _player) || !_active)
            {
                return;
            }

            generation = _generation;
            _active = false;
        }

        _sourceStopped(generation, null, "Video playback finished.");
    }

    private void SourceFailed(object sender, Exception error, string message)
    {
        long generation;
        lock (_stateLock)
        {
            if (_disposed || (!ReferenceEquals(sender, _player) && !ReferenceEquals(sender, _camera)) ||
                (!_active && !_preparing))
            {
                return;
            }

            _sourceFailure = error;
            if (_preparing)
            {
                _fileOpened?.TrySetException(error);
                return;
            }

            generation = _generation;
            _active = false;
        }

        _sourceStopped(generation, error, message);
    }
}