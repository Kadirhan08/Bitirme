# Getting started

## Clone

DLLs, the WeChat QR models, and images are Git LFS objects (see `.gitattributes`).

```bash
git lfs install
git clone https://github.com/Kadirhan08/Bitirme.git
cd Bitirme
git lfs pull
```

`git lfs ls-files` should list the DLLs under `Assets/ViveSR/Plugins/` and `Assets/Plugins/`, plus the `.caffemodel` files. A pointer file is a short text file that starts with `version https://git-lfs.github.com/spec/v1`.

## Open the project

1. Install **Unity 2022.3.32f1** (the version in `ProjectSettings/ProjectVersion.txt`, revision `c8300dc0a3fa`).
2. In Unity Hub, add this repository folder as a project and open it with that editor. The first import reads `Packages/manifest.json`.
3. Open `Assets/Scenes/MainScene.unity`.
4. Press **Play**.

Eye tracking starts through the bundled SRanipal scripts. `SRanipal_Eye_Framework` logs `[SRanipal] Initial Eye v2 success!` when initialization works, and logs that the current HMD does not support eye tracking when it does not. The first time you need a calibration, press **C**. That calls `SRanipal_Eye_v2.LaunchEyeCalibration()`.

The headset picture uses SteamVR's tracked camera (`GazeOnCameraFeed` source defaults to `SteamVR`). If that camera cannot be opened, the camera menu shows: `Gözlük kamerası açılamadı (SteamVR → Ayarlar → Kamera)`. The same component can be switched to `WebCam` in the Inspector; its tooltip says the SteamVR camera must be off in that mode.

## Play without a headset

`GazeSelector` has `useMouseFallback` enabled. It uses the mouse when `GazeOnCameraFeed` has no valid gaze ray. If a ray was valid and then stops, the mouse is used after `mouseAfter` seconds (default 2). A left click then selects the HUD button under the cursor (Kameralar, Drone, IoT, and the lists they open).

That click is handled inside `GazeSelector`. It does not raise `BlinkDetector.DoubleBlink`. `QrGazeSender` listens only to that event, so a QR code is selected with the eye tracker.

`VehicleLinkBehaviour.keyboardInEditor` is true, and the keyboard handler runs only when `Application.isEditor` is true. Those keys are listed below.

## Network cameras

A camera entry is opened with FFmpeg (`Assets/Scripts/Cameras/FfmpegVideoSource.cs`). `ffmpegPath` in `vr_command.json` defaults to `ffmpeg`. On Windows the resolver looks for `ffmpeg.exe` on `PATH`, then in the WinGet links directory, under `%LOCALAPPDATA%\Microsoft\WinGet\Packages\Gyan.FFmpeg*\**\bin`, in `C:\ffmpeg\bin`, and in `Program Files\ffmpeg\bin`. The error text names `winget install Gyan.FFmpeg`. A full path in `ffmpegPath` is used as-is when the file exists.

The sample entries point at `tcp://etukendk:5000` and `udp://0.0.0.0:5000`. Change them to an address you can reach. This repository does not include a camera publisher.

## Vehicle link

With `vehicle.enabled` true, Play opens the MAVLink connection in `vehicle.connection`. The default is `tcp:127.0.0.1:5760`, which the field tooltip labels as SITL. Nothing in this repository starts a simulator. The drone telemetry text mentions `sitl\start_sitl.cmd` when no heartbeat has arrived; that file is not in the tree. Point `vehicle.connection` at an ArduPilot vehicle that is already speaking MAVLink. Accepted address forms are `tcp:host:port`, `udp:host:port`, `udpin:host:port`, and `udpout:host:port`.

## IoT devices

With `iot.enabled` true, Play opens a UDP hub on `iot.port` (4200) and, when `iot.mdns` is true, answers mDNS for `<hubName>.local`. Devices must speak the `VRC1` framing in [Systems](systems.md#iot-hub). This repository does not include device firmware. `iot.sharedKey` in the sample file is a placeholder (`vrcmd-anahtar-degistir`); the config tooltip says it must match the device's `IOT_KEY`. `requireKey` is true, so unsigned datagrams are dropped. `autoAccept` is false, so a new device shows up as pending until you choose **Kabul et** or **Reddet** in the IoT menu.

## Keys and HUD

HUD buttons are world-space quads parented to the head. Look at one until the edge turns green (default dwell 0.3 s), then double-blink. A left click does the same for a button when the mouse fallback is active. The three root buttons are **Kameralar**, **Drone**, and **IoT**. Opening one closes the others.

| Input | Action |
|---|---|
| Gaze + double blink | Select the HUD button or the QR code under the gaze point |
| Eyes closed about 2–4 s, then open | Long blink: return from a network camera to passthrough (`BlinkDetector.longMin` / `longMax`, default 2 s and 4 s) |
| `C` | Launch SRanipal eye calibration |
| `S` / `E` | Start / stop the `FaceTracking` eye log |
| `V` | Return to passthrough. A controller trigger does this too (`toggleWithController`) |
| `H` | Return to passthrough. A trackpad click does this too, and is ignored while the grip is held |
| `F` | Toggle the fisheye dome for the SteamVR camera |
| `I` | Toggle immersive mode (black around the panel, panel sized to the camera field of view) |
| `Tab` | Show or hide drone telemetry |
| `T` `L` `Space` arrows `PgUp`/`PgDn` `Z`/`X` | Editor only: takeoff, land, hover, move, up/down, yaw |

Blink timing on the `BlinkDetector` component, used because every override in the sample `vr_command.json` is `-1`:

| Kind | Closed time |
|---|---|
| One blink of a double blink | 0.02–0.4 s, and the second close starts within 0.6 s of the first open |
| Deliberate single blink | 0.4–1.0 s, with 0.5 s cooldown. Logged; no HUD action is wired to it in code |
| Long blink | 2–4 s. Longer than `longMax` is ignored |

Both eyes must cross `closedThreshold` (0.35) to count as closed and `openThreshold` (0.5) to count as open.

## Eye-test scenes

Open one of these and press Play. Each scene runs on its own and then exits Play mode (or quits a built player).

| Scene | Script | What the sphere does |
|---|---|---|
| `Saccades_Task.unity` | `SaccadesTask` | Hidden for 3 s, then jumps to five positions at 3, 6, 9, 12, and 15 s. Recording stops at 18 s. |
| `SmoothPursuits_Task.unity` | `SmoothPursuitsTask` | Appears at 3 s. From 6 s to 18 s it moves on X by `sin(time) * 3` around `(0, 0, 3.5)`. |
| `Vergence_Task.unity` | `VergenceTask` | Appears at 3 s. From 6 s to 18 s its Z offset is `sin(time * 1) * 2` around `(0, 0, 3.5)`. |

The task camera is held at `(0, 0, -4)`. Samples are appended to `SaccadesTask.txt`, `SmoothPursuitsTask.txt`, or `VergenceTask.txt` in the process working directory. The header row and the samples share that file. Each task registers the SRanipal v2 eye callback only when `SRanipal_Eye_Framework.Instance.EnableEyeDataCallback` is set.

These scenes are not in the Build Settings list.

## Player build

Build Settings has no scenes enabled. Add `Assets/Scenes/MainScene.unity` (and any eye-test scene you want in the player) before building. `StreamingAssets` is copied into the player automatically, which is where `AppConfig` reads `vr_command.json` from at runtime (`Application.streamingAssetsPath`).

`FaceTracking` sample rows go to `FaceData<n>.txt` in the process working directory. `S` increments `n` and calls `Data_txt` with `Directory.GetCurrentDirectory()`. That method appends the header to the path it is given, so the header is not written into `FaceData<n>.txt`.
