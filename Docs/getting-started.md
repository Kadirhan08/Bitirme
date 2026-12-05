# Getting started

## Clone

DLLs, the WeChat `.caffemodel` files, and `blob.png` are Git LFS objects (`.gitattributes`).

GitHub's default branch is `main`. A clone with no branch lands there. `main` has a root `README.md`, an `SDLI/` app, and an extra `kpi5_kamera` entry in `vr_command.json`. Those are not on `documentation`, which is the tree these pages describe.

```bash
git lfs install
git clone -b documentation https://github.com/Kadirhan08/Bitirme.git
cd Bitirme
git lfs pull
```

`git lfs ls-files` should list the DLLs under `Assets/ViveSR/Plugins/` and `Assets/Plugins/`, plus both `.caffemodel` files. If a "DLL" opens as a few lines of text beginning with `version https://git-lfs.github.com/spec/v1`, LFS did not smudge that file.

## Open the project

1. Install **Unity 2022.3.32f1**, revision `c8300dc0a3fa`, from `ProjectSettings/ProjectVersion.txt`.
2. In Unity Hub, add this folder and open it with that editor. The first import resolves `Packages/manifest.json`.
3. Open `Assets/Scenes/MainScene.unity`.
4. Press **Play**.

On Play, `SRanipal_Eye_Framework` on **Face Tracking** starts eye v2 because the scene sets `EnableEyeVersion` to version 2. Success logs `[SRanipal] Initial Eye v2 success!`. If the runtime returns `NOT_SUPPORT_EYE_TRACKING`, the log is `[SRanipal] Current HMD do not support eye tracking!`. Any other failure logs `[SRanipal] Initial Eye v2:` plus the error code. **C** calls `SRanipal_Eye_v2.LaunchEyeCalibration()`.

The repo ships the SRanipal scripts and Windows DLLs (`SRanipal.dll`, `ViveSR_Client.dll`, and the other files under `Assets/ViveSR/Plugins/`). It does not include an installer or setup steps for the HTC eye-tracking runtime. The headset picture uses OpenVR's tracked camera. The only camera-setup string in the project is the toast `Gözlük kamerası açılamadı (SteamVR → Ayarlar → Kamera)`, shown when passthrough has no texture. The repo does not include steps for installing Steam or SteamVR. FFmpeg is the one external tool the code names: the failure text in `FfmpegVideoSource` says `winget install Gyan.FFmpeg`, or a full path in `ffmpegPath`.

`AppConfig` logs either `[AppConfig] vr_command.json: …` or a warning that the file is missing or unreadable. With the sample file that line reports 2 cameras, 2 objects, and the vehicle connection string.

## Headset picture

`GazeOnCameraFeed` on **Kamera** has `source` = `SteamVR`. `Start` creates `SteamVrTrackedCamera(undistorted && !fisheye)`. The scene sets both `undistorted` and `fisheye` true, so that argument is false and the camera is asked for **distorted** frames. Those frames are what the fisheye dome uses. **F** flips `fisheye` and switches the frame type.

If `SteamVrTrackedCamera.Start` returns an error, the feed logs `SteamVR kamerası açılamadı, WebCam'e geçiliyor`, stops the tracked camera, and looks through `WebCamTexture.devices` for a name containing `deviceNameContains` (`Vive` in the scene). It logs every device name it sees. If none match, it logs an error telling you to put a name from that list into `deviceNameContains`, and passthrough stays empty. You can still open a network camera. Setting `source` to `WebCam` in the Inspector skips SteamVR; the field tooltip says the SteamVR camera should be off in that mode.

`CameraMenu.ShowPassthrough` toasts `Gözlük kamerası açılamadı (SteamVR → Ayarlar → Kamera)` when the feed has no passthrough texture.

## Play without a headset

`GazeSelector.useMouseFallback` is on. The mouse is used only when the feed's gaze ray is not valid **and** the last valid ray was at least `mouseAfter` seconds ago (2). `lastEyeGaze` starts at -10, so with no eye data the mouse is used immediately. After real gaze stops, there is a 2 second wait before the mouse takes over.

A left click selects the `GazeButton` under the cursor. Dwell still applies (`dwellBeforeBlink` 0.3 s). The click is handled inside `GazeSelector` and does not raise `BlinkDetector.DoubleBlink`. `QrGazeSender` listens only to that event, so QR actions need the eye tracker.

The buttons you can hit are **Kameralar**, **Drone**, and **IoT**, plus whatever list is open. Opening one list closes the others.

`VehicleLinkBehaviour.keyboardInEditor` is true. The vehicle keys run only when `Application.isEditor` is true, so a built player does not take those keys.

## Network cameras

Open **Kameralar**. The list is **Passthrough (gözlük)**, one row per `cameras` entry (`name`, or `id` if the name is empty), then **Listeyi kapat**. Choosing an entry starts FFmpeg. The resolver in `FfmpegVideoSource.ResolveFfmpeg`:

- If `ffmpegPath` is a full path (anything other than `ffmpeg` or `ffmpeg.exe`), that file must exist.
- Otherwise it searches `PATH` (process, then user, then machine), `%LOCALAPPDATA%\Microsoft\WinGet\Links`, `%LOCALAPPDATA%\Microsoft\WinGet\Packages\Gyan.FFmpeg*\**\bin`, `C:\ffmpeg\bin`, and `Program Files\ffmpeg\bin`.
- On Windows the file name it looks for is `ffmpeg.exe`. The failure string includes `winget install Gyan.FFmpeg`.

The sample URLs are `tcp://etukendk:5000` and `udp://0.0.0.0:5000`. This repository does not include a program that publishes those streams. Point `url` at a stream you have. A missing `ffmpeg` or a dead URL is a red toast from `CameraMenu`; the source status string is also on the **Kamera** component.

`V`, `H`, a controller trigger, a trackpad click while the grip is not held, and a long blink all call `ShowPassthrough` and the camera menu stops FFmpeg when the view changes back to the headset.

## Vehicle

With `vehicle.enabled` true, Play opens `vehicle.connection`. The sample is `tcp:127.0.0.1:5760`. The field tooltip calls that SITL. Nothing in this repository starts a simulator. Until a heartbeat arrives, the telemetry text (on by default, **Tab** hides it) includes the line `SITL açık mı? (sitl\start_sitl.cmd)`. That path is only a string in `DroneMenu`. The file is not in the repo.

Accepted address forms, from `MavTransportFactory`: `tcp:host:port` (client), `udp:host:port` and `udpin:host:port` (listen), `udpout:host:port` (send). An empty override on `VehicleLinkBehaviour` is ignored; a non-empty `connectionOverride` replaces the JSON address.

The intent UDP port in the sample is 14600. A datagram may be a bare word (`takeoff`) or JSON with a `"command"` string and an optional `"source"` string. Words and safety rules are in [Systems](systems.md#vehicle-link).

## IoT

With `iot.enabled` true, Play binds UDP `iot.port` (4200) and, when `mdns` is true, answers `<hubName>.local` (sample `bitirme-hub.local`). Devices must use the `VRC1` frame in [Systems](systems.md#iot-hub). This repository does not include device firmware.

`iot.sharedKey` in the sample is `vrcmd-anahtar-degistir`. The tooltip says it must match the device's `IOT_KEY`. `requireKey` is true, so a bad signature logs `imza tutmuyor (anahtar farklı?)` and an unsigned frame logs `imzasız mesaj`. `autoAccept` is false. A registration then shows **Yeni: … (onayla?)**. **Kabul et** and **Reddet** are on that page.

## Keys and HUD

Buttons are world-space quads on the `HeadHud` root, which follows the enabled game cameras. Look until the edge turns green (dwell 0.3 s), then double-blink. Yellow means the dwell bar is still filling. The three root buttons are **Kameralar** (yaw 26°, pitch 17°), **Drone** (yaw 26°, pitch 7°), and **IoT** (yaw 26°, pitch -3°). Those angles are the script values; `CameraMenu` and `DroneMenu` have no overrides in the scene file, and `IotMenu` is created at runtime.

| Input | Action |
|---|---|
| Gaze + double blink | Select the HUD button, or the QR code if no button owns the gaze |
| Eyes closed 1.5–2.5 s, then open | Long blink. If the view is a network camera, return to the headset picture. Ignored when the view is already the headset |
| `C` | `SRanipal_Eye_v2.LaunchEyeCalibration()` |
| `S` / `E` | Start / stop the `FaceTracking` log |
| `V` | `ShowPassthrough`. A controller trigger does this too (`toggleWithController`) |
| `H` | `ShowPassthrough`. A trackpad click does this too, and is ignored while the grip is held |
| `F` | Toggle fisheye. On asks the SteamVR camera for distorted frames and builds the dome. Off asks for the undistorted frame and uses the flat panel |
| `I` | Toggle `immersive`. While on, a black sphere (`ImmersiveBackdrop`) is placed on the game camera, and the flat panel is sized from the horizontal field of view |
| `Tab` | Show or hide drone telemetry. The scene default of `showTelemetry` is true, so the text starts visible |
| `T` `L` `Space` arrows `PgUp`/`PgDn` `Z`/`X` | Editor only: takeoff, land, hover, forward/back/left/right, up/down, yaw left/yaw right |

`V` is KeyCode 118, `H` is 104, `F` is 102, `I` is 105, matching the values saved on `GazeOnCameraFeed`.

Blink times below are the values **saved on MainScene**. `vr_command.json` sets every blink override to `-1`, so these Inspector numbers are what run. The script initializers for `longMin` / `longMax` are 2 and 4; the scene overrides them to 1.5 and 2.5. The tooltip on the feed still says "about 2 s".

| Kind | Closed time on MainScene |
|---|---|
| One blink of a double blink | 0.02–0.4 s. The second close must start within 0.6 s of the first open |
| Deliberate single blink | 0.4–1.0 s, then 0.5 s cooldown. A closure of exactly 0.4 s also counts as a short blink. The event is logged. No HUD action is wired to `DeliberateBlink` |
| Long blink | 1.5–2.5 s. Longer than `longMax` does not fire it |

Both eyes must fall below `closedThreshold` (0.35) to count as closed, and both must rise above `openThreshold` (0.5) to count as open.

## Eye-test scenes

Open one of these scenes and press Play. The task script moves the sphere, writes a text file, then leaves Play mode in the Editor (`EditorApplication.isPlaying = false`) or calls `Application.Quit()` in a player. Each scene's `Task Manager` has `SRanipal_Eye_Framework` with the data callback and eye version 2 enabled. The task registers its callback only when `EnableEyeDataCallback` is true.

All three call `StartDataRecord` at 3 s, in the same step that shows the sphere, and `StopDataRecord` at 18 s.

| Scene | Script | Sphere |
|---|---|---|
| `Saccades_Task.unity` | `SaccadesTask` | Hidden until 3 s. Recording starts at 3 s. The sphere then jumps at 3, 6, 9, 12, and 15 s through `(0,0,0)`, `(-1,1,0)`, `(1,1,0)`, `(1,-1,0)`, `(-1,-1,0)`. Recording stops at 18 s. |
| `SmoothPursuits_Task.unity` | `SmoothPursuitsTask` | Appears at 3 s on `(0, 0, 3.5)`, which is when recording starts. From 6 s to 18 s, position is that point plus `(3, 0, 0) * sin(Time.time)`. Recording stops at 18 s. |
| `Vergence_Task.unity` | `VergenceTask` | Appears at 3 s on `(0, 0, 3.5)`, which is when recording starts. From 6 s to 18 s, Z offset is `sin(Time.time * z_frequency) * z_amplitude`. The scene saves `z_amplitude` 7 and `z_frequency` 1. `Awake` only calls `SetInitialPose`, which sets the camera and `initial_pos` and does not assign `z_amplitude`. Recording stops at 18 s. |

The task camera is held at `(0, 0, -4)`. Rows go to `SaccadesTask.txt`, `SmoothPursuitsTask.txt`, or `VergenceTask.txt` in the process working directory. Header and samples are both appended to that file. Columns are the header string in each script's `Data_txt`: Unity time, eye timestamp, frame, per-eye validity and openness, pupil diameter and sensor position, and per-eye plus combined gaze origin (mm) and direction.

These scenes are not in the Build Settings list. Building one means adding it there first. The task will quit the player when the timeline ends.

## Player build

`EditorBuildSettings` lists no scenes. Add `Assets/Scenes/MainScene.unity` in Build Settings before building, and add an eye-test scene only if that scene should be in the player. `StreamingAssets` is copied into the player; `AppConfig` reads `Application.streamingAssetsPath` + `vr_command.json`.

Player settings that name a target use Standalone: the application id `com.MattBarb.ViveProEye-OculomotorLab`, the scripting define `OPENCVSHARP`, and the OpenXR loader. `platformArchitecture` in `ProjectSettings.asset` is empty, and the repo has no `EditorUserBuildSettings.asset`, so these files do not record an x86 or x64 selection or which desktop OS the Editor last targeted. The native plugins in the tree are Windows x64 DLLs (`Assets/Plugins/x86_64` and `Assets/ViveSR/Plugins`). There is no `.so` build of them.

Editor-only vehicle keys do not run in a player. The gaze menu still submits the same intents.

`FaceTracking` sample rows are appended to `FaceData<n>.txt` in the working directory. `S` increments `n` and calls `Data_txt` with `Directory.GetCurrentDirectory()`. `Data_txt` appends the header to the path it is given, so the header is not written into `FaceData<n>.txt`. The column list is the header string in `FaceTracking.Data_txt` (eye samples plus head pose, world gaze, and contingency).
