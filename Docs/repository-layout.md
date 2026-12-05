# Repository layout

The repository is a Unity project. Unity generates `Library/`, `Temp/`, `Logs/`, `UserSettings/`, `.csproj`, and `.sln` locally. Those paths are listed in `.gitignore` and are not part of the tree.

```
Assets/Scenes/MainScene.unity          Main scene (gaze, cameras, drone, QR)
Assets/Ocular Detect Test/             Saccades, smooth pursuit, and vergence scenes
Assets/Scripts/                        Application scripts
Assets/StreamingAssets/                vr_command.json and the WeChat QR models
Assets/ViveSR/                         HTC SRanipal eye-tracking scripts and DLLs
Assets/Plugins/                        OpenCvSharp, ZXing, OpenVR (Windows x64)
Assets/XR/                             OpenXR loader and package settings
Assets/Images/                         blob.png
Assets/Materials/                      SphereMat.mat
Packages/manifest.json                 Unity package dependencies
ProjectSettings/                       Editor version, player, input, build settings
```

## Scripts

`Assets/Scripts/` is the application. Vendor code lives beside it and should be treated as a dependency.

| Path | Role |
|---|---|
| `FaceTracking.cs`, `InputManager.cs`, `BlinkDetector.cs`, `FollowAtGaze.cs` | SRanipal samples, blink classification, Editor keys, gaze-contingent markers |
| `Gaze/` | Head-locked HUD, gaze buttons, selection |
| `GazeOnCameraFeed.cs`, `FisheyeLens.cs`, `SteamVrTrackedCamera.cs` | Passthrough and remote picture, fisheye dome |
| `Cameras/` | Camera HUD and the FFmpeg decode process |
| `QrGazeSender.cs`, `WeChatQr.cs`, `Objects/ObjectCommandSender.cs` | QR scan and the action for a code |
| `Vehicle/` | MAVLink link, intent checks, drone HUD. Core types are in the `VrCommand.Vehicle` namespace |
| `Iot/` | UDP hub, HMAC framing, mDNS, IoT HUD. Core types are in the `VrCommand.Iot` namespace |
| `AppConfig.cs` | Loads `vr_command.json` |
| `ThirdParty/OpenVR/` | OpenVR C# bindings used by the tracked camera |

`Assets/Ocular Detect Test/Scripts/` holds `SaccadesTask`, `SmoothPursuitsTask`, and `VergenceTask`. Those scripts are not on `MainScene`.

`Assets/ViveSR/Scripts/` is the SRanipal eye framework (`ViveSR.anipal.Eye`). `FaceTracking` and the ocular tasks call it.

## What `MainScene` contains

The scene objects that carry application scripts are:

| Object | Scripts |
|---|---|
| System Manager | `InputManager` |
| Kamera | `GazeOnCameraFeed`, `BlinkDetector`, `QrGazeSender`, `GazeSelector`, `CameraMenu`, `VehicleLinkBehaviour`, `DroneMenu` |
| Face Tracking | `FaceTracking` |
| Gaze Visualizer Left Eye, Gaze Visualizer Right Eye | `FollowAtGaze` |

The hierarchy also has `XR Rig`, `XR Head`, `XR Left Eye`, `XR Right Eye`, and `Environment`. `FaceTracking` looks up the head and eye objects by those names.

`IotHubBehaviour` and `IotMenu` are not saved in the scene. After the scene loads, `IotHubBehaviour` creates an `IoT` object when `CameraMenu` is present and `iot.enabled` is true, and it adds `IotMenu` if one is missing. `HeadHud` is created at runtime by the menus.

## Packages and XR

`Packages/manifest.json` includes:

- `com.unity.xr.openxr` 1.10.0
- `com.unity.xr.management` 4.5.3
- `com.unity.textmeshpro` 3.0.6
- `com.unity.ugui` 1.0.0
- `com.unity.timeline` 1.7.6
- `com.unity.visualscripting` 1.9.4
- the usual built-in modules

Standalone XR settings load `Assets/XR/Loaders/OpenXRLoader.asset` when the player starts. In `Assets/XR/Settings/OpenXR Package Settings.asset`, the Standalone features **Eye Gaze Interaction Profile** and **HTC Vive Controller Profile** are enabled. Gaze rays in this project are read through SRanipal (`FaceTracking`), not through the OpenXR eye-gaze feature.

`ProjectSettings/ProjectSettings.asset` sets `scriptingDefineSymbols` for Standalone to `OPENCVSHARP`, which is what compiles the WeChat QR reader. `activeInputHandler` is `2` (the old Input Manager and the new Input System both active). The application scripts use `UnityEngine.Input`.

`ProjectSettings/EditorBuildSettings.asset` has an empty scene list (`m_Scenes: []`).

## Native plugins and Git LFS

`.gitattributes` stores these types in Git LFS: `dll`, `so`, `bundle`, `caffemodel`, images (`png`, `jpg`, `jpeg`, `tga`, `psd`, `exr`), `fbx`, audio, `mp4`, and `zip`.

The native libraries checked in are Windows x64 DLLs:

- `Assets/ViveSR/Plugins/` — `SRanipal.dll`, `ViveSR_Client.dll`, `SRWorks_Log.dll`, `libHTC_License.dll`, `nanomsg.dll`
- `Assets/Plugins/x86_64/` — `OpenCvSharpExtern.dll`, `openvr_api.dll`
- `Assets/Plugins/OpenCvSharp/` — `OpenCvSharp.dll`
- `Assets/Plugins/zxing.unity.dll`

There are no matching `.so` binaries in the tree. The QR model weights are `Assets/StreamingAssets/wechat_qrcode/*.caffemodel` and are also LFS objects.

Clone with Git LFS installed. A GitHub ZIP download, or a clone without LFS, leaves those files as pointer text. Unity then fails to load the plugins and the QR models.
