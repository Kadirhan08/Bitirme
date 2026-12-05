# Repository layout

This is a Unity project. Unity writes `Library/`, `Temp/`, `Logs/`, `UserSettings/`, `obj/`, `.csproj`, and `.sln` on the machine that opens it. Those paths are in `.gitignore`.

```
Assets/Scenes/MainScene.unity       Gaze, cameras, QR, drone, IoT
Assets/Ocular Detect Test/          Three timed eye-task scenes and their scripts
Assets/Scripts/                     Application C#
Assets/StreamingAssets/             vr_command.json and the WeChat QR models
Assets/ViveSR/                      HTC SRanipal eye scripts and Windows DLLs
Assets/Plugins/                     OpenCvSharp, ZXing, OpenVR (Windows x64)
Assets/XR/                          OpenXR loader and feature settings
Assets/Images/blob.png              Sprite used by the PixelPanel images in MainScene
Assets/Materials/SphereMat.mat      Material asset
Packages/manifest.json              Package versions
ProjectSettings/                    Editor version, player, input, build scenes
```

There is no root `README` on this branch, and there is no desktop or SDL project in this tree.

## Application scripts

`Assets/Scripts/` is the code to change. `Assets/ViveSR/` and `Assets/Scripts/ThirdParty/OpenVR/` are vendor code.

| File | Role |
|---|---|
| `AppConfig.cs` | Loads `vr_command.json` |
| `InputManager.cs` | Keys `S`, `E`, `C` for the eye log and calibration |
| `FaceTracking.cs` | SRanipal v2 samples, world rays, 5-sample smoothing, text log |
| `BlinkDetector.cs` | Classifies double, deliberate, and long blinks from openness |
| `FollowAtGaze.cs` | Optional gaze-contingent transform. `MainScene` leaves it on `None` |
| `Gaze/HeadHud.cs` | Head-locked root, `GazeButton` factory, `HudMenu` |
| `Gaze/GazeButton.cs` | World-space button, dwell bar, click event |
| `Gaze/GazeSelector.cs` | Raycast selection and the mouse fallback |
| `GazeOnCameraFeed.cs` | Headset or network picture, fisheye dome, gaze marker |
| `FisheyeLens.cs` | Dome mesh for a distorted SteamVR frame |
| `SteamVrTrackedCamera.cs` | OpenVR tracked-camera frames |
| `Cameras/IVideoSource.cs` | Texture, size, and `CopyTopDown` for a picture source |
| `Cameras/FfmpegVideoSource.cs` | Spawns FFmpeg and reads raw RGBA |
| `Cameras/CameraMenu.cs` | **Kameralar** button and the camera list |
| `QrGazeSender.cs` | Scans the picture and runs the gazed code's action |
| `WeChatQr.cs` | OpenCV WeChat QR detector, compiled when `OPENCVSHARP` is set |
| `Objects/ObjectCommandSender.cs` | `udp`, `camera`, and `iot` actions |
| `Vehicle/VehicleLinkBehaviour.cs` | Starts the link, applies intents, Editor keyboard |
| `Vehicle/DroneMenu.cs` | **Drone** button, command grid, telemetry text |
| `Vehicle/Core/VehicleLink.cs` | MAVLink heartbeat, telemetry, commands |
| `Vehicle/Core/VehicleIntents.cs` | Word list, safety checks, takeoff sequence |
| `Vehicle/Core/Mavlink.cs` | Message ids, CRC, ArduCopter mode names |
| `Vehicle/Core/MavTransport.cs` | `tcp`, `udp`, `udpin`, `udpout` |
| `Vehicle/Core/MavCrcTable.cs` | MAVLink CRC extra bytes |
| `Vehicle/Core/UdpIntentSource.cs` | External intent datagrams |
| `Iot/IotHubBehaviour.cs` | Creates the hub after scene load when IoT is enabled |
| `Iot/IotMenu.cs` | **IoT** button, approval, device controls |
| `Iot/Core/IotHub.cs` | UDP hub, approval file, command retry |
| `Iot/Core/IotProtocol.cs` | `VRC1` framing, HMAC, command schema |
| `Iot/Core/MdnsResponder.cs` | Answers `<hubName>.local` |
| `Iot/Core/MiniJson.cs` | JSON used by the hub (not `JsonUtility`) |
| `ThirdParty/OpenVR/openvr_api.cs` | OpenVR C# bindings used by the tracked camera |

Namespaces: vehicle core is `VrCommand.Vehicle`, IoT core is `VrCommand.Iot`. The MonoBehaviours are in the global namespace.

`Assets/Ocular Detect Test/Scripts/` has `SaccadesTask.cs`, `SmoothPursuitsTask.cs`, and `VergenceTask.cs`. They are not on `MainScene`.

`Assets/ViveSR/Scripts/Eye/` is the SRanipal framework (`ViveSR.anipal.Eye`), including `SRanipal_Eye_Framework` and `SRanipal_Eye_v2`. `FaceTracking` and the three task scripts call it.

## What `MainScene` contains

Objects that carry application or SRanipal scripts:

| Object | Scripts saved on it |
|---|---|
| System Manager | `InputManager` |
| Kamera | `GazeOnCameraFeed`, `BlinkDetector`, `QrGazeSender`, `HeadHud`, `GazeSelector`, `CameraMenu`, `VehicleLinkBehaviour`, `DroneMenu` |
| Face Tracking | `SRanipal_Eye_Framework`, `FaceTracking` |

`HeadHud` is on **Kamera** (`distance` 1.3). The menus call `HeadHud.Ensure()`, which uses this instance. It creates a `HeadHud` object only when none is in the scene.

**Face Tracking** saves `EnableEye` on, `EnableEyeDataCallback` on, and `EnableEyeVersion` = version 2 (the enum value `1`). That is the component whose `Start` calls `SRanipal_API.Initial` for eye v2.

`Gaze Visualizer Left Eye` is a child of `XR Left Eye`. `Gaze Visualizer Right Eye` is a child of `XR Right Eye`. Each has `FollowAtGaze` with `gazeMode` = `None`, so `Update` does not move them. The script can follow an eye if that enum is changed to `LeftEye` or `RightEye`. The scene also contains `CanvasLeftGaze`, `CanvasRightGaze`, and `PixelPanel` image objects. The PixelPanel images use `Assets/Images/blob.png` as their sprite. No application script looks those objects up by name.

The hierarchy also has `XR Rig`, `XR Head`, `XR Left Eye`, `XR Right Eye`, `Environment`, and `Directional Light`. `FaceTracking.SetNodes` finds `XR Head`, `XR Left Eye`, and `XR Right Eye` with `GameObject.Find`.

`IotHubBehaviour` and `IotMenu` are not in the scene file. After load, `IotHubBehaviour.Bootstrap` creates a GameObject named `IoT` when a `CameraMenu` exists and `iot.enabled` is true, then adds `IotMenu` if one is missing. If `iot.enabled` is false it logs `[IoT] kapalı` and creates nothing.

## Eye-test scenes

Each file under `Assets/Ocular Detect Test/` has a `Task Manager` with `SRanipal_Eye_Framework` (eye enabled, data callback enabled, version 2) and the matching task script, plus a `Camera`, a `Sphere`, and a `Directional Light`.

| Scene | Task script |
|---|---|
| `Saccades_Task.unity` | `SaccadesTask` |
| `SmoothPursuits_Task.unity` | `SmoothPursuitsTask` |
| `Vergence_Task.unity` | `VergenceTask` |

`ProjectSettings/EditorBuildSettings.asset` has `m_Scenes: []`. None of these scenes, including `MainScene`, is in the player build list.

## Packages and XR

From `Packages/manifest.json`:

| Package | Version |
|---|---|
| `com.unity.xr.openxr` | 1.10.0 |
| `com.unity.xr.management` | 4.5.3 |
| `com.unity.textmeshpro` | 3.0.6 |
| `com.unity.ugui` | 1.0.0 |
| `com.unity.timeline` | 1.7.6 |
| `com.unity.visualscripting` | 1.9.4 |

Also listed, and not built-in modules: `com.unity.collab-proxy` 2.10.0 and `com.unity.feature.development` 1.0.1. The remaining dependencies are Unity's built-in modules (`com.unity.modules.*`). `com.unity.inputsystem` is not listed.

`Assets/XR/XRGeneralSettingsPerBuildTarget.asset` has one Standalone entry. Its loader list is `Assets/XR/Loaders/OpenXRLoader.asset`, and `m_InitManagerOnStart` is on. In `Assets/XR/Settings/OpenXR Package Settings.asset` the Standalone features with `m_enabled: 1` are **Eye Gaze Interaction Profile** and **HTC Vive Controller Profile**. Application scripts read gaze with SRanipal (`FaceTracking` calls `SRanipal_Eye_v2.GetGazeRay`). They do not call the OpenXR eye-gaze API.

`ProjectSettings/ProjectSettings.asset` sets Standalone scripting define symbols to `OPENCVSHARP`. `activeInputHandler` is `2`. In Unity 2022 that value is Both. The scripts in this repo read keys with `UnityEngine.Input`.

## StreamingAssets

| Path | Role |
|---|---|
| `vr_command.json` | Cameras, vehicle, QR objects, IoT hub. See [Configuration](configuration.md). |
| `wechat_qrcode/detect.prototxt` | WeChat detector network |
| `wechat_qrcode/detect.caffemodel` | WeChat detector weights (Git LFS) |
| `wechat_qrcode/sr.prototxt` | Super-resolution network |
| `wechat_qrcode/sr.caffemodel` | Super-resolution weights (Git LFS) |

`iot_devices.json` is not committed. `.gitignore` does not mention it (the StreamingAssets rules there cover `aa/` only). The hub writes it at runtime next to `vr_command.json` when `devicesFile` is the sample relative path. A later commit of that folder would pick the file up.

## Native plugins and Git LFS

`.gitattributes` marks these as Git LFS: `dll`, `so`, `bundle`, `caffemodel`, `png`, `jpg`, `jpeg`, `tga`, `psd`, `exr`, `fbx`, `wav`, `mp3`, `mp4`, `zip`.

Windows x64 binaries in the tree:

- `Assets/ViveSR/Plugins/` — `SRanipal.dll`, `ViveSR_Client.dll`, `SRWorks_Log.dll`, `libHTC_License.dll`, `nanomsg.dll`
- `Assets/Plugins/x86_64/` — `OpenCvSharpExtern.dll`, `openvr_api.dll` (plus `openvr_LICENSE.txt`)
- `Assets/Plugins/OpenCvSharp/` — `OpenCvSharp.dll` and `System.Runtime.CompilerServices.Unsafe.dll`
- `Assets/Plugins/zxing.unity.dll`

There are no `.so` files in the tree. A clone without Git LFS, or a GitHub ZIP of the repo, leaves LFS objects as pointer text that starts with `version https://git-lfs.github.com/spec/v1`. Unity then cannot load those DLLs or the `.caffemodel` files.
