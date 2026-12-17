# VideoScaler camera/video prototype

This is an isolated C# WinUI prototype using public Windows App SDK
`2.6.6-experimental`. It is **not integrated into AI Dev Gallery** and does not
change the Gallery application's package pins, source, or project exporter.
The build/package files in this directory apply only to this prototype.

## What it demonstrates

- Default-camera capture and ordinary video-file playback.
- Scenario, execution-device, quality, and actual 1x/2x output sizing.
- Original and processed previews from the same input frame. Both new images
  are prepared before the displayed pair is replaced.
- One in-flight frame, with ordered processing and no accumulating frame queue.
- Pause/resume for files, source switching, cancellation during preparation,
  and cleanup that waits for synchronous inference to finish.
- Input/output dimensions, scaler-call timing, and displayed-frame rate.

Camera and file decoding supply BGRA pixels. The sample converts these to
full-range BGR and uses `ScaleImageBuffer`; it does not treat arbitrary YUV
data as RGB or guess NV12 color-matrix metadata. The native D3D11-surface
reference is a separate example.

`CreateAsync` is the scaler initialization boundary. There is no independent
ORT package or manual ORT preload. A missing provider/device or failed setup
is reported rather than silently selecting another explicit device.

Stabilization uses CPU, full frames in order, and 1x output. Each source change
creates a new scaler so unrelated streams do not share temporal history.
Unsupported scenario/device combinations are not offered in the device list.
An offered explicit device can still fail if the hardware/runtime is ineligible.

GPU processing requires native FP16 shader operations and at least 512
driver-reported total lanes. Gaming has no CPU fallback, including with Automatic
selection. See the [public device-selection requirements](https://learn.microsoft.com/windows/ai/apis/video-super-resolution-device-selection#gpu-requirements).

There is no video export, seeking/timeline editor, benchmark suite, private API,
or internal feature switch. Timing excludes some capture/conversion/display
costs and is not a performance qualification.

## Prerequisites

- A supported Windows 11 device and the selected Windows AI API's deployment
  prerequisites.
- .NET 9 SDK, Visual Studio's WinUI/C# build tools, and a Windows SDK.
- Developer Mode when registering these unsigned development sparse packages.
  The helper does not change this setting.
- The appropriate Visual C++ runtime when deploying to another device.

Only x64 and ARM64 are targeted. The application and checks are self-contained
for .NET and Windows App Runtime; copy the entire output directory.

The prototype-local NuGet configuration uses NuGet.org's HTTPS v2 feed and
Microsoft's public .NET package mirror. It does not modify user-wide sources
or Gallery's package configuration.

## Build and run

From this directory:

```powershell
pwsh -File .\Invoke-PrototypeBuild.ps1 -Platform x64 -Configuration Release
```

Use `ARM64` for the ARM64 build. Register the UI output with Windows PowerShell:

```powershell
powershell -NoProfile -File .\Register-Prototype.ps1 -Directory .\VideoScalerPrototype\bin\x64\Release\net9.0-windows10.0.26100.0\win-x64
```

Then launch:

```powershell
.\VideoScalerPrototype\bin\x64\Release\net9.0-windows10.0.26100.0\win-x64\VideoScalerPrototype.exe
```

For initial CPU testing, start with a short, low-resolution clip. The file
picker accepts common video extensions, but actual decoding depends on the
codecs installed on Windows. Playback is muted.

**Start camera** and **Open video file** stop the old source before preparing
the new one. Canceling the file picker leaves playback stopped. Stop before
changing processing options. **Stop / cancel** requests cancellation but does
not forcibly interrupt a synchronous scaler call.

## Functional checks

Register the checks application's output directory in the same way, then run:

```powershell
.\VideoScalerPrototype.Checks\bin\x64\Release\net9.0-windows10.0.26100.0\win-x64\VideoScalerPrototype.Checks.exe --output .\check-results
```

The checks cover pixel conversion/bounds, supported-option policy, real CPU
scaling with reuse and dimension changes, ordered stabilization, generated
video playback, pause/resume, the in-flight stop barrier, stale-result
invalidation, decoding failure, and source recovery. The video fixture is
generated from synthetic images; no external media is downloaded.

If a device cannot encode the fixture, supply the generated MP4 from another
test device with `--video <path>`. Playback checks then use that exact file
without requiring an encoder. Add `--camera` to check three physical-camera
frames and stopping; the camera check does not save captured images.

Add `--matrix` to exercise every supported scenario/device pair, including
Automatic selection. Frame checks cover all offered quality preferences and
1x/2x output, reuse, and dimension changes; stabilization stays at Automatic
quality and 1x. Video playback checks cover each pair with Automatic quality.
Run this mode serially on an idle device. An unavailable or ineligible explicit
device is reported as a failure, not silently skipped or replaced by another
device. Matrix-case creation requests have a two-minute cancellation deadline;
synchronous inference must still finish before resources can be disposed.

`results.json` records failures, process/OS architecture, desktop session ID, and
loaded runtime versions. The runner returns a nonzero exit code when a check fails.
These checks do not qualify physical camera behavior, every accelerator,
screen-reader use, contrast themes, image quality, or real-time performance.

## Code map

- `MainWindow.xaml.cs`: UI actions, synchronized preview publication, and close.
- `Core\VideoPipeline.cs`: camera/file sources and in-flight work ownership.
- `Core\FrameProcessor.cs`: public scaler creation and frame processing.
- `Core\ScalerSettings.cs`: scenario/device/output policy.
- `VideoScalerPrototype.Checks`: functional checks sharing the actual core.

The package logos are reused from the repository's project-export template.
The publisher identities are development placeholders, not distribution-ready
application identities.
