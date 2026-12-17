// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using Microsoft.Windows.AI.Video;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VideoScalerPrototype.Core;
using Windows.ApplicationModel;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Security.Authorization.AppCapabilityAccess;
using Windows.Storage;
using Windows.Storage.Streams;

namespace VideoScalerPrototype.Checks;

internal static class Program
{
    private static readonly List<CheckResult> Results = [];
    private static readonly JsonSerializerOptions ReportOptions = new() { WriteIndented = true };

    public static async Task<int> Main(string[] args)
    {
        string? outputDirectory = null;
        string? suppliedVideo = null;
        bool checkCamera = false;
        for (int index = 0; index < args.Length; ++index)
        {
            if (args[index] == "--camera")
            {
                checkCamera = true;
            }
            else if ((args[index] is "--output" or "--video") && index + 1 < args.Length)
            {
                string option = args[index++];
                if (option == "--output")
                {
                    outputDirectory = args[index];
                }
                else
                {
                    suppliedVideo = args[index];
                }
            }
            else
            {
                Console.Error.WriteLine("Unknown or incomplete check option.");
                return 2;
            }
        }

        if (outputDirectory is null)
        {
            Console.Error.WriteLine("Usage: VideoScalerPrototype.Checks.exe --output <new-results-directory> [--video <fixture.mp4>] [--camera]");
            return 2;
        }

        string directory = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Console.Error.WriteLine("Choose a new or empty results directory; existing files will not be overwritten.");
            return 2;
        }

        Directory.CreateDirectory(directory);
        string? packageFullName = null;
        string? capabilityStatus = null;
        await RunAsync("package-capability", () =>
        {
            packageFullName = Package.Current.Id.FullName;
            AppCapabilityAccessStatus status = AppCapability.Create("systemAIModels").CheckAccess();
            capabilityStatus = status.ToString();
            Check(status == AppCapabilityAccessStatus.Allowed, $"systemAIModels capability is {status}.");
            return Task.CompletedTask;
        });
        await RunAsync("pixel-conversions-and-bounds", () =>
        {
            byte[] bgra = [10, 20, 30, 255, 40, 50, 60, 255];
            byte[] bgr = new byte[6];
            PixelConversions.BgraToBgr(bgra, bgr);
            Check(bgr.SequenceEqual(new byte[] { 10, 20, 30, 40, 50, 60 }), "BGR channels changed.");
            byte[] restored = new byte[8];
            PixelConversions.BgrToOpaqueBgra(bgr, restored);
            Check(restored.SequenceEqual(bgra), "Opaque BGRA round trip changed pixels.");
            ExpectArgumentError(() => PixelConversions.BgraToBgr(bgra, new byte[5]));
            return Task.CompletedTask;
        });
        await RunAsync("scenario-and-output-policy", () =>
        {
            ScalerSettings settings = new(VideoScalerScenario.FaceFocused, VideoScalerExecutionDevice.Cpu, VideoScalerQualityPreference.Automatic, 2);
            Check(settings.GetOutputSize(642, 482) == (1284, 964), "2x output is incorrect.");
            ExpectArgumentError(() => settings.GetOutputSize(int.MaxValue, 480));
            ExpectArgumentError(() => (settings with { Scenario = VideoScalerScenario.Gaming }).Validate());
            ExpectArgumentError(() => (settings with { Scenario = VideoScalerScenario.TextFocused, Device = VideoScalerExecutionDevice.Npu }).Validate());
            ExpectArgumentError(() => (settings with { Scenario = VideoScalerScenario.Stabilization }).Validate());
            (settings with { Scenario = VideoScalerScenario.Stabilization, Scale = 1 }).Validate();
            return Task.CompletedTask;
        });
        await RunAsync("cpu-upscale-reuse-and-size-change", async () =>
        {
            ScalerSettings settings = new(VideoScalerScenario.FaceFocused, VideoScalerExecutionDevice.Cpu, VideoScalerQualityPreference.Automatic, 2);
            using FrameProcessor processor = await FrameProcessor.CreateAsync(settings, CancellationToken.None);
            foreach ((int width, int height) in new[] { (642, 482), (642, 482), (320, 240) })
            {
                using SoftwareBitmap input = CreatePattern(width, height, 0);
                using ProcessedFrame output = await Task.Run(() => processor.Process(input));
                Check(output.Bitmap.PixelWidth == width * 2 && output.Bitmap.PixelHeight == height * 2, "Incorrect upscaled dimensions.");
                byte[] pixels = new byte[output.Bitmap.PixelWidth * output.Bitmap.PixelHeight * 4];
                output.Bitmap.CopyToBuffer(pixels.AsBuffer());
                Check(pixels.Where((_, index) => index % 4 == 0).Distinct().Take(2).Count() == 2, "Processed output is constant.");
            }
        });
        await RunAsync("stabilization-ordered-frames", async () =>
        {
            ScalerSettings settings = new(VideoScalerScenario.Stabilization, VideoScalerExecutionDevice.Cpu, VideoScalerQualityPreference.Automatic, 1);
            using FrameProcessor processor = await FrameProcessor.CreateAsync(settings, CancellationToken.None);
            for (int index = 0; index < 8; ++index)
            {
                using SoftwareBitmap input = CreatePattern(320, 240, index % 3);
                using ProcessedFrame output = await Task.Run(() => processor.Process(input));
                Check(output.Bitmap.PixelWidth == 320 && output.Bitmap.PixelHeight == 240, "Stabilization changed output dimensions.");
            }
        });

        StorageFile? video = null;
        if (suppliedVideo is not null)
        {
            await RunAsync("load-video-fixture", async () => video = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(suppliedVideo)));
        }
        else
        {
            await RunAsync("create-video-fixture", async () => video = await CreateVideoAsync(directory));
        }

        if (video is not null)
        {
            StorageFile validVideo = video;
            await RunAsync("video-play-pause-resume-and-end", () => CheckPlaybackAsync(validVideo));
            await RunAsync("stop-waits-for-preview-and-invalidates-results", () => CheckStopBarrierAsync(validVideo));
            await RunAsync("decode-failure-and-source-recovery", () => CheckRecoveryAsync(directory, validVideo));
        }
        else
        {
            Results.Add(new CheckResult("video-pipeline-checks", false, "Not run because the generated video fixture was unavailable."));
        }

        if (checkCamera)
        {
            await RunAsync("camera-capture-processing-and-stop", CheckCameraAsync);
        }

        var report = new
        {
            TimestampUtc = DateTime.UtcNow,
            SessionId = Process.GetCurrentProcess().SessionId,
            UserInteractive = Environment.UserInteractive,
            PackageFullName = packageFullName,
            CapabilityStatus = capabilityStatus,
            FixtureSource = suppliedVideo is null ? "generated" : "supplied",
            Results,
            RuntimeVersions = GetRuntimeVersions(),
        };
        await File.WriteAllTextAsync(Path.Combine(directory, "results.json"), JsonSerializer.Serialize(report, ReportOptions));
        return Results.All(result => result.Passed) ? 0 : 1;
    }

    private static async Task CheckCameraAsync()
    {
        int frames = 0;
        TaskCompletionSource received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using VideoPipeline pipeline = new(
            (input, output, generation, position) =>
            {
                Check(input.PixelWidth > 0 && input.PixelHeight > 0, "Camera frame dimensions are invalid.");
                Check(
                    input.PixelWidth * 2 == output.Bitmap.PixelWidth && input.PixelHeight * 2 == output.Bitmap.PixelHeight,
                    "Camera output does not have the requested dimensions.");
                if (Interlocked.Increment(ref frames) >= 3)
                {
                    received.TrySetResult();
                }

                return Task.CompletedTask;
            },
            (generation, error, message) =>
            {
                if (error is not null)
                {
                    received.TrySetException(error);
                }
            });
        await pipeline.StartCameraAsync(CpuSettings(), CancellationToken.None);
        await received.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await pipeline.StopAsync();
        int stoppedAt = Volatile.Read(ref frames);
        await Task.Delay(150);
        Check(Volatile.Read(ref frames) == stoppedAt && !pipeline.IsActive, "Camera callbacks continued after stop.");
    }

    private static async Task CheckPlaybackAsync(StorageFile video)
    {
        int frames = 0;
        TimeSpan? previous = null;
        TaskCompletionSource firstFrames = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource resumed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<Exception?> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int resumeTarget = int.MaxValue;
        await using VideoPipeline pipeline = new(
            (input, output, generation, position) =>
            {
                Check(
                    input.PixelWidth * 2 == output.Bitmap.PixelWidth && input.PixelHeight * 2 == output.Bitmap.PixelHeight,
                    "The paired preview does not have the requested output dimensions.");
                Check(position is not null && (previous is null || position >= previous), "Video frames were reordered.");
                previous = position;
                int count = Interlocked.Increment(ref frames);
                if (count >= 2)
                {
                    firstFrames.TrySetResult();
                }

                if (count >= Volatile.Read(ref resumeTarget))
                {
                    resumed.TrySetResult();
                }

                return Task.CompletedTask;
            },
            (generation, error, message) =>
            {
                if (error is not null)
                {
                    firstFrames.TrySetException(error);
                    resumed.TrySetException(error);
                }

                ended.TrySetResult(error);
            });
        await pipeline.StartFileAsync(video, CpuSettings(), CancellationToken.None);
        await firstFrames.Task.WaitAsync(TimeSpan.FromSeconds(60));
        pipeline.SetPaused(true);
        int pausedAt = Volatile.Read(ref frames);
        await Task.Delay(500);
        Check(Volatile.Read(ref frames) <= pausedAt + 1, "Processing continued while playback was paused.");
        resumeTarget = Volatile.Read(ref frames) + 1;
        pipeline.SetPaused(false);
        await resumed.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Exception? failure = await ended.Task.WaitAsync(TimeSpan.FromSeconds(60));
        if (failure is not null)
        {
            throw new InvalidOperationException("Video playback reported an error.", failure);
        }

        await pipeline.StopAsync();
        Check(!pipeline.IsActive, "The pipeline remained active after stopping.");
    }

    private static async Task CheckStopBarrierAsync(StorageFile video)
    {
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        long presentedGeneration = -1;
        await using VideoPipeline pipeline = new(
            async (input, output, generation, position) =>
            {
                presentedGeneration = generation;
                entered.TrySetResult();
                await release.Task;
            },
            (generation, error, message) =>
            {
                if (error is not null)
                {
                    entered.TrySetException(error);
                }
            });
        try
        {
            await pipeline.StartFileAsync(video, CpuSettings(), CancellationToken.None);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(60));
            Task stop = pipeline.StopAsync();
            await Task.Delay(100);
            Check(!stop.IsCompleted, "Stop disposed resources before the in-flight preview completed.");
            release.TrySetResult();
            await stop.WaitAsync(TimeSpan.FromSeconds(30));
            Check(!pipeline.CanPresent(presentedGeneration), "A stopped session still accepts a late preview.");
        }
        finally
        {
            release.TrySetResult();
        }
    }

    private static async Task CheckRecoveryAsync(string directory, StorageFile video)
    {
        string invalidPath = Path.Combine(directory, "invalid.mp4");
        await File.WriteAllBytesAsync(invalidPath, [1, 2, 3, 4]);
        StorageFile invalid = await StorageFile.GetFileFromPathAsync(invalidPath);
        TaskCompletionSource frame = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using VideoPipeline pipeline = new(
            (input, output, generation, position) =>
            {
                frame.TrySetResult();
                return Task.CompletedTask;
            },
            (generation, error, message) =>
            {
                if (error is not null)
                {
                    frame.TrySetException(error);
                }
            });
        bool rejected = false;
        try
        {
            await pipeline.StartFileAsync(invalid, CpuSettings(), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        }
        catch (Exception error) when (error is not TimeoutException)
        {
            rejected = true;
        }

        Check(rejected && !pipeline.IsActive, "Invalid video did not fail cleanly.");
        for (int attempt = 0; attempt < 2; ++attempt)
        {
            frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await pipeline.StartFileAsync(video, CpuSettings(), CancellationToken.None);
            await frame.Task.WaitAsync(TimeSpan.FromSeconds(60));
            await pipeline.StopAsync();
        }
    }

    private static ScalerSettings CpuSettings()
    {
        return new(VideoScalerScenario.FaceFocused, VideoScalerExecutionDevice.Cpu, VideoScalerQualityPreference.Automatic, 2);
    }

    private static SoftwareBitmap CreatePattern(int width, int height, int shift)
    {
        byte[] pixels = new byte[checked(width * height * 4)];
        for (int y = 0; y < height; ++y)
        {
            for (int x = 0; x < width; ++x)
            {
                byte value = ((x + shift) / 24 + y / 24) % 2 == 0 ? (byte)40 : (byte)210;
                int offset = (y * width + x) * 4;
                pixels[offset] = value;
                pixels[offset + 1] = value;
                pixels[offset + 2] = value;
                pixels[offset + 3] = 255;
            }
        }

        SoftwareBitmap bitmap = new(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        try
        {
            bitmap.CopyFromBuffer(pixels.AsBuffer());
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static async Task<StorageFile> CreateVideoAsync(string directory)
    {
        StorageFolder folder = await StorageFolder.GetFolderFromPathAsync(directory);
        MediaComposition composition = new();
        for (int index = 0; index < 3; ++index)
        {
            StorageFile image = await folder.CreateFileAsync($"pattern-{index}.png", CreationCollisionOption.ReplaceExisting);
            using (IRandomAccessStream stream = await image.OpenAsync(FileAccessMode.ReadWrite))
            using (SoftwareBitmap bitmap = CreatePattern(320, 240, index * 6))
            {
                BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetSoftwareBitmap(bitmap);
                await encoder.FlushAsync();
            }

            composition.Clips.Add(await MediaClip.CreateFromImageFileAsync(image, TimeSpan.FromSeconds(2)));
        }

        StorageFile video = await folder.CreateFileAsync("generated-video.mp4", CreationCollisionOption.ReplaceExisting);
        MediaEncodingProfile profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Vga);
        profile.Video.Width = 320;
        profile.Video.Height = 240;
        profile.Video.FrameRate.Numerator = 15;
        profile.Video.FrameRate.Denominator = 1;
        TranscodeFailureReason failure = await composition.RenderToFileAsync(video, MediaTrimmingPreference.Precise, profile);
        Check(failure == TranscodeFailureReason.None, $"Test-video generation failed: {failure}.");
        return video;
    }

    private static async Task RunAsync(string name, Func<Task> action)
    {
        try
        {
            await action();
            Results.Add(new CheckResult(name, true, null));
            Console.WriteLine($"{name}: PASS");
        }
        catch (Exception error)
        {
            Results.Add(new CheckResult(name, false, error.ToString()));
            Console.Error.WriteLine($"{name}: FAIL: {error.Message} (0x{error.HResult:X8})");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void ExpectArgumentError(Action action)
    {
        try
        {
            action();
        }
        catch (ArgumentException)
        {
            return;
        }

        throw new InvalidOperationException("Invalid input was accepted.");
    }

    private static Dictionary<string, string?> GetRuntimeVersions()
    {
        Dictionary<string, string?> versions = [];
        using Process process = Process.GetCurrentProcess();
        foreach (ProcessModule module in process.Modules)
        {
            if (module.ModuleName is "Microsoft.Windows.AI.Video.dll" or "Microsoft.Windows.AI.MachineLearning.dll" or "onnxruntime.dll")
            {
                versions[module.ModuleName] = module.FileVersionInfo.FileVersion;
            }
        }

        return versions;
    }

    private sealed record CheckResult(string Name, bool Passed, string? Error);
}