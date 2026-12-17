// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Windows.AI.Video;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using VideoScalerPrototype.Core;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace VideoScalerPrototype;

/// <summary>Presents synchronized original and processed video frames.</summary>
public sealed partial class MainWindow : Window
{
    private static readonly string[] VideoExtensions = [".mp4", ".mov", ".mkv", ".avi", ".wmv"];
    private readonly VideoPipeline _pipeline;
    private readonly Stopwatch _fpsWindow = Stopwatch.StartNew();
    private CancellationTokenSource? _operationCancellation;
    private Task _userOperation = Task.CompletedTask;
    private Task _stopOperation = Task.CompletedTask;
    private SoftwareBitmapSource? _originalSource;
    private SoftwareBitmapSource? _processedSource;
    private bool _updatingOptions = true;
    private bool _busy;
    private bool _stopping;
    private bool _closing;
    private bool _closeCompleted;
    private int _framesInWindow;
    private double _displayedFps;
    private int _uiRequest;

    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow()
    {
        InitializeComponent();
        _pipeline = new VideoPipeline(PresentFrameAsync, SourceStopped);
        foreach (VideoScalerScenario scenario in Enum.GetValues<VideoScalerScenario>())
        {
            ScenarioBox.Items.Add(new ComboBoxItem { Content = ScenarioName(scenario), Tag = scenario });
        }

        QualityBox.Items.Add(new ComboBoxItem { Content = "Automatic", Tag = VideoScalerQualityPreference.Automatic });
        QualityBox.Items.Add(new ComboBoxItem { Content = "Favor performance", Tag = VideoScalerQualityPreference.FavorPerformance });
        QualityBox.Items.Add(new ComboBoxItem { Content = "Favor quality", Tag = VideoScalerQualityPreference.FavorQuality });
        QualityBox.SelectedIndex = 0;
        ScaleBox.SelectedIndex = 1;
        ScenarioBox.SelectedIndex = 0;
        _updatingOptions = false;
        UpdateScenarioOptions();
        AppWindow.Resize(new SizeInt32(1280, 900));
        AppWindow.Closing += WindowClosing;
        UpdateControls();
    }

    private static string ScenarioName(VideoScalerScenario scenario)
    {
        return scenario switch
        {
            VideoScalerScenario.FaceFocused => "Face-focused video",
            VideoScalerScenario.TextFocused => "Camera-captured text",
            VideoScalerScenario.Gaming => "Game stream",
            VideoScalerScenario.Stabilization => "Camera stabilization",
            _ => scenario.ToString(),
        };
    }

    private static T SelectedValue<T>(ComboBox box)
        where T : struct, Enum
    {
        return (box.SelectedItem as ComboBoxItem)?.Tag is T value
            ? value
            : throw new InvalidOperationException("Select a value for every processing option.");
    }

    private ScalerSettings ReadSettings()
    {
        ScalerSettings settings = new(
            SelectedValue<VideoScalerScenario>(ScenarioBox),
            SelectedValue<VideoScalerExecutionDevice>(DeviceBox),
            SelectedValue<VideoScalerQualityPreference>(QualityBox),
            ScaleBox.SelectedIndex == 0 ? 1 : 2);
        settings.Validate();
        return settings;
    }

    private void ScenarioChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingOptions && ScenarioBox.SelectedItem is ComboBoxItem)
        {
            UpdateScenarioOptions();
        }
    }

    private void UpdateScenarioOptions()
    {
        _updatingOptions = true;
        VideoScalerScenario scenario = SelectedValue<VideoScalerScenario>(ScenarioBox);
        VideoScalerExecutionDevice previous = (DeviceBox.SelectedItem as ComboBoxItem)?.Tag
            is VideoScalerExecutionDevice value ? value : VideoScalerExecutionDevice.Automatic;
        DeviceBox.Items.Clear();
        foreach (VideoScalerExecutionDevice device in Enum.GetValues<VideoScalerExecutionDevice>())
        {
            if (ScalerSettings.SupportsDevice(scenario, device))
            {
                ComboBoxItem item = new() { Content = device.ToString(), Tag = device };
                DeviceBox.Items.Add(item);
                if (device == previous)
                {
                    DeviceBox.SelectedItem = item;
                }
            }
        }

        if (DeviceBox.SelectedIndex < 0)
        {
            DeviceBox.SelectedIndex = 0;
        }

        bool stabilization = scenario == VideoScalerScenario.Stabilization;
        if (stabilization)
        {
            ScaleBox.SelectedIndex = 0;
            QualityBox.SelectedIndex = 0;
        }

        ScenarioHelp.Text = scenario switch
        {
            VideoScalerScenario.FaceFocused => "Enhance faces in camera video or recorded presentations. Explicit devices never fall back to another device.",
            VideoScalerScenario.TextFocused => "For camera-captured documents and whiteboards, not desktop screen sharing. GPU or CPU.",
            VideoScalerScenario.Gaming => "For streamed gameplay on the viewer's device. Requires an eligible GPU.",
            VideoScalerScenario.Stabilization => "CPU-only temporal stabilization. Frames stay ordered; output remains 1x. This is not super resolution.",
            _ => string.Empty,
        };
        ProcessedTitle.Text = stabilization ? "Stabilized frame" : "Processed frame";
        _updatingOptions = false;
        UpdateControls();
    }

    private void UpdateControls()
    {
        bool preparing = _busy || _stopping || _closing;
        bool running = _pipeline.IsActive;
        CameraButton.IsEnabled = !preparing;
        VideoButton.IsEnabled = !preparing;
        StopButton.IsEnabled = !_closing && !_stopping && (running || _busy);
        PauseButton.IsEnabled = !preparing && running && _pipeline.IsVideoFile;
        PauseButton.Content = _pipeline.IsPaused ? "Resume" : "Pause";
        ScenarioBox.IsEnabled = !preparing && !running;
        DeviceBox.IsEnabled = !preparing && !running;
        bool stabilization = (ScenarioBox.SelectedItem as ComboBoxItem)?.Tag is VideoScalerScenario.Stabilization;
        QualityBox.IsEnabled = !preparing && !running && !stabilization;
        ScaleBox.IsEnabled = !preparing && !running && !stabilization;
        BusyRing.IsActive = preparing;
    }

    private async void StartCameraClicked(object sender, RoutedEventArgs e)
    {
        await RunUserOperationAsync(
            async token =>
        {
            ScalerSettings settings = ReadSettings();
            await _pipeline.StopAsync();
            ClearPreviews();
            StatusText.Text = "Creating the scaler and opening the camera...";
            await _pipeline.StartCameraAsync(settings, token);
            if (_pipeline.IsActive)
            {
                StatusText.Text = "Camera is running. Start another source or stop before changing options.";
            }
        },
            "Camera startup failed. Check camera availability and privacy permissions, or choose a video file.");
    }

    private async void OpenVideoClicked(object sender, RoutedEventArgs e)
    {
        await RunUserOperationAsync(
            async token =>
        {
            ScalerSettings settings = ReadSettings();
            await _pipeline.StopAsync();
            ClearPreviews();
            FileOpenPicker picker = new();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            foreach (string extension in VideoExtensions)
            {
                picker.FileTypeFilter.Add(extension);
            }

            StatusText.Text = "Choose a video file. Decoding depends on installed Windows codecs.";
            StorageFile? file = await picker.PickSingleFileAsync().AsTask(token);
            token.ThrowIfCancellationRequested();
            if (file is null)
            {
                StatusText.Text = "No file selected.";
                return;
            }

            StatusText.Text = "Opening video and creating the scaler...";
            await _pipeline.StartFileAsync(file, settings, token);
            if (_pipeline.IsActive)
            {
                StatusText.Text = $"Playing {file.Name} (muted).";
            }
        },
            "Video startup failed.");
    }

    private async Task RunUserOperationAsync(Func<CancellationToken, Task> action, string errorMessage)
    {
        if (_busy || _stopping || _closing)
        {
            return;
        }

        _busy = true;
        ++_uiRequest;
        ErrorBar.IsOpen = false;
        _operationCancellation = new CancellationTokenSource();
        UpdateControls();
        _userOperation = ExecuteUserOperationAsync(action, errorMessage, _operationCancellation);
        await _userOperation;
    }

    private async Task ExecuteUserOperationAsync(Func<CancellationToken, Task> action, string errorMessage, CancellationTokenSource cancellation)
    {
        try
        {
            await action(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            StatusText.Text = "Operation canceled.";
        }
        catch (Exception error)
        {
            ShowError(errorMessage, error);
        }
        finally
        {
            _busy = false;
            _operationCancellation = null;
            cancellation.Dispose();
            UpdateControls();
        }
    }

    private async void PauseClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            _pipeline.SetPaused(!_pipeline.IsPaused);
            _fpsWindow.Restart();
            _framesInWindow = 0;
            StatusText.Text = _pipeline.IsPaused ? "Video paused." : "Video resumed.";
            UpdateControls();
        }
        catch (Exception error)
        {
            await RequestStopAsync();
            ShowError("Could not change playback state.", error);
        }
    }

    private async void StopClicked(object sender, RoutedEventArgs e)
    {
        await RequestStopAsync();
    }

    private Task RequestStopAsync()
    {
        if (!_stopOperation.IsCompleted)
        {
            return _stopOperation;
        }

        _stopOperation = StopUiAsync();
        return _stopOperation;
    }

    private async Task StopUiAsync()
    {
        _stopping = true;
        _operationCancellation?.Cancel();
        StatusText.Text = "Stopping after the current operation finishes...";
        UpdateControls();
        try
        {
            await _userOperation;
            await _pipeline.StopAsync();
            StatusText.Text = "Stopped.";
        }
        catch (Exception error)
        {
            ShowError("Stopping failed.", error);
        }
        finally
        {
            _stopping = false;
            UpdateControls();
        }
    }

    private Task PresentFrameAsync(SoftwareBitmap input, ProcessedFrame output, long generation, TimeSpan? position)
    {
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (_closing || !_pipeline.CanPresent(generation))
                {
                    completion.SetResult();
                    return;
                }

                SoftwareBitmapSource original = new();
                SoftwareBitmapSource processed = new();
                bool published = false;
                try
                {
                    await original.SetBitmapAsync(input);
                    await processed.SetBitmapAsync(output.Bitmap);
                    if (!_closing && _pipeline.CanPresent(generation))
                    {
                        SoftwareBitmapSource? previousOriginal = _originalSource;
                        SoftwareBitmapSource? previousProcessed = _processedSource;
                        _originalSource = original;
                        _processedSource = processed;
                        OriginalImage.Source = original;
                        ProcessedImage.Source = processed;
                        published = true;
                        previousOriginal?.Dispose();
                        previousProcessed?.Dispose();
                        InputDimensions.Text = $"Input: {input.PixelWidth} x {input.PixelHeight}";
                        OutputDimensions.Text = $"Output: {output.Bitmap.PixelWidth} x {output.Bitmap.PixelHeight}";
                        ++_framesInWindow;
                        if (_fpsWindow.Elapsed.TotalSeconds >= 1)
                        {
                            _displayedFps = _framesInWindow / _fpsWindow.Elapsed.TotalSeconds;
                            _framesInWindow = 0;
                            _fpsWindow.Restart();
                        }

                        TimingText.Text = $"Scale time: {output.ProcessingMilliseconds:F1} ms | Displayed frames/s: {_displayedFps:F1} (not a benchmark)";
                        PositionText.Text = position is TimeSpan timestamp ? $"Video position: {timestamp:hh\\:mm\\:ss\\.fff}" : "Live camera";
                    }
                }
                finally
                {
                    if (!published)
                    {
                        original.Dispose();
                        processed.Dispose();
                    }
                }

                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        }))
        {
            completion.SetException(new InvalidOperationException("The preview dispatcher is unavailable."));
        }

        return completion.Task;
    }

    private void SourceStopped(long generation, Exception? error, string message)
    {
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            if (_closing || !_pipeline.IsCurrent(generation))
            {
                return;
            }

            int request = _uiRequest;
            await RequestStopAsync();
            if (_closing || request != _uiRequest)
            {
                return;
            }

            if (error is not null)
            {
                ShowError(message, error);
            }
            else
            {
                StatusText.Text = message;
            }
        }) && !_closing)
        {
            Debug.WriteLine("The source stopped, but its status could not be dispatched to the window.");
        }
    }

    private void ShowError(string message, Exception error)
    {
        Exception detail = error is AggregateException aggregate
            ? aggregate.Flatten().InnerExceptions[0].GetBaseException()
            : error.GetBaseException();
        ErrorBar.Title = message;
        ErrorBar.Message = $"{detail.Message} (HRESULT 0x{detail.HResult:X8})";
        ErrorBar.IsOpen = true;
        StatusText.Text = "Processing stopped. Correct the options or source and try again.";
    }

    private void ClearPreviews()
    {
        OriginalImage.Source = null;
        ProcessedImage.Source = null;
        _originalSource?.Dispose();
        _processedSource?.Dispose();
        _originalSource = null;
        _processedSource = null;
        InputDimensions.Text = "Input: --";
        OutputDimensions.Text = "Output: --";
        TimingText.Text = "Scale time: -- | Displayed frames/s: --";
        PositionText.Text = string.Empty;
        _framesInWindow = 0;
        _displayedFps = 0;
        _fpsWindow.Restart();
    }

    private async void WindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closeCompleted)
        {
            return;
        }

        args.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        UpdateControls();
        await RequestStopAsync();
        try
        {
            await _pipeline.DisposeAsync();
        }
        catch (Exception error)
        {
            Debug.WriteLine($"Video shutdown failed: {error}");
        }

        ClearPreviews();
        _closeCompleted = true;
        Close();
    }
}