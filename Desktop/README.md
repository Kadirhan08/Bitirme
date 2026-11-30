# VR Command: desktop / Raspberry Pi version

A lightweight Linux (x86_64 and ARM64) version of the VR app's **mouse fallback**, built with
**SDL3 + Dear ImGui** instead of Unity. It runs on machines that cannot run Unity, including a
Raspberry Pi 5. You can run it in a desktop window or full-screen without a desktop.

The window is the **headset view**. The **mouse is the gaze point** and a **left click is a double blink**: it
selects the QR code you are looking at. This goes further than the Unity app's mouse fallback, where the mouse
only drives the HUD buttons and selecting a QR code needs the real eye tracker.

With no camera open you see the **passthrough**, as in the headset. The desktop has no headset camera, so the
passthrough is a 3D room (built-in camera `demo_qr`, the default). It has a table, and on it one device with a
QR code for every configured object. You walk with `W A S D`, look at a QR code and click it. A camera you open
is shown the way the Unity app shows it: a head-locked panel at the camera's real field of view, with black
around it.

![Desktop app, older screenshot: a QR image source with the gazed QR highlighted, drone/camera/IoT panels](docs/screenshot.png)

| Feature | Behaviour (same as the Unity app) |
|---|---|
| Passthrough | No headset camera: a 3D room whose devices carry QR codes, scanned like the headset camera |
| Cameras | `vr_command.json → cameras` through ffmpeg (RPi stream, RTSP, USB webcam via `v4l2`), on a head-locked panel as wide as the camera's `hfov`, black around it (`immersive`) |
| QR objects | Look at a QR and click: `udp` command, `camera` switch, or `iot` panel (a device still waiting for approval opens its approval card). An IoT device that announced the QR takes precedence. Same timings as Unity's scene (codes kept 1 s after last seen, the gazed code selectable 1.2 s after looking away) and a "QR algılandı" notice for each new code. |
| Drone | MAVLink to ArduPilot/SITL, the same commands and safety rules, and the external intent (EEG) UDP port. The keyboard keys are the Unity app's, but Unity only enables them in the Editor; here they always work (switch them off in the Drone panel) |
| IoT hub | Signed UDP hub: approve new devices, live controls (toggle/slider/enum/button) |

**Not included:** headset eye tracking and the real headset-camera passthrough (that part stays on Windows), and the
WeChat/OpenCV QR engine (ZXing is used instead; see *Raspberry Pi notes*).

## How it relates to the Unity project

The desktop app's code lives entirely in this folder; under `Assets/` it only shares the config
(`Assets/StreamingAssets/vr_command.json`, where e.g. the Pi camera entry was added) and the Core files below.
Unity only compiles `Assets/`, so it ignores this folder.

```
Desktop/
├── src/VrCommand.Desktop/      the app
│   ├── App.cs                  main loop, gaze/click, overlay, --smoke self-test
│   ├── Scene/                  passthrough room: head camera, software clipping/projection, table + QR devices
│   ├── Config/                 reads the same vr_command.json (mirrors Assets/Scripts/AppConfig.cs)
│   ├── Platform/ImGuiSdl.cs    Dear ImGui renderer + input on SDL3
│   ├── Video/                  ffmpeg → yuv420p frames → GPU texture; built-in demo sources
│   ├── Qr/                     ZXing scanner (background) + gaze matching (port of QrGazeSender)
│   ├── Services/               ports of VehicleLinkBehaviour, IotHubBehaviour, CameraMenu, ObjectCommandSender
│   └── Ui/                     ImGui panels (ports of DroneMenu, IotMenu, CameraMenu)
├── tests/VrCommand.Desktop.Tests/
├── scripts/build-cimgui.sh     ARM64 build of ImGui's native library
├── scripts/publish.sh          self-contained bundle for the Pi (no .NET needed there)
└── tools/fake_iot_device.py    simulated ESP32 for testing the IoT hub without hardware
```

`Assets/Scripts/Vehicle/Core/*.cs` and `Assets/Scripts/Iot/Core/*.cs` are **compiled directly from
`Assets/`** (linked in the `.csproj`, never copied). A fix to the MAVLink code, the IoT protocol or
the drone safety rules therefore applies to both apps. The Unity-specific glue (MonoBehaviours,
HUD) was ported into `Services/` and `Ui/`.

## Quick start (development machine, x86_64 Linux)

Requirements: the [.NET 8 SDK](https://learn.microsoft.com/dotnet/core/install/linux) and `ffmpeg`
(`sudo apt install dotnet-sdk-8.0 ffmpeg`).

```bash
cd Desktop
dotnet run --project src/VrCommand.Desktop
```

It starts in the passthrough room (`demo_qr`). Other built-in sources: `qr_sheet` is a still image with one QR
code per configured object, played through ffmpeg like a real camera; `test_pattern` is a moving 1280×720@30
pattern for checking the frame rate. Pick one with `--camera ID` or from the Cameras panel.

The config is found automatically: `--config PATH`, then `$VRCOMMAND_CONFIG`, then `./vr_command.json`,
then the file next to the binary, then `Assets/StreamingAssets/vr_command.json` (when run from the repo).

### Controls

| Input | Action |
|---|---|
| Mouse | gaze (red marker; turns yellow on a QR) |
| Left click, or `B` | double blink, on release like Unity's blink detector: run the gazed QR's action. A real double blink cannot repeat within about half a second, so a second click within 0.5 s is ignored (a double-click does not toggle twice) |
| Hold left click or `B` for 1.5–2.5 s | long blink (Unity `toggleWithLongBlink`): from a camera back to the passthrough room |
| `V` / `H` | close the camera, back to the passthrough room (as in the VR app) |
| `I` | around the camera panel: black, or a sky and ground like Unity's default procedural skybox (Unity's `immersive` on/off; `--no-immersive` starts with the skybox). As in Unity, the passthrough room never shows behind a camera |
| `Tab` | telemetry overlay on/off |
| `T` `L` `Space` arrows `PgUp`/`PgDn` `Z`/`X` | drone: takeoff, land, hover, move, up/down, yaw (toggle in the Drone panel) |
| `F11` / `F12` / `Ctrl+Q` | fullscreen / screenshot / quit |

**Passthrough room.** On the table stands one device per QR code: every `vr_command.json` object, every
approved IoT device that announces a QR code (e.g. `tools/fake_iot_device.py` after you approve it), and one
unregistered sample (selecting it shows "no registered command"). Moving is the head moving:

| Input | Action |
|---|---|
| `W` `A` `S` `D` | walk forward / left / back / right (`Shift` runs) |
| `Q` / `E` | turn left / right |
| `R` / `F` | look up / down |
| right mouse button + drag | look around |
| `C` | back to the starting view |

As in the Unity app, the QR codes are found by scanning the picture you see. After drawing the room, the app
reads it back and gives it to the same ZXing scanner as a camera frame. It does this only when the view
changes. The room is drawn with SDL's own renderer (`SDL_RenderGeometry`), so it needs no extra library and runs
on the same backends as the rest of the app (OpenGL ES on a Raspberry Pi).

The **camera panel** follows the head (Unity `followHead`), so walking or looking around does not move it. Its
width matches the camera's field of view (`hfov` in `vr_command.json`, Unity `matchCameraFov`), so a small
window shows a small panel, as the headset would.

Run `--help` for all flags (`--driver`, `--renderer`, `--fullscreen`, `--ui-scale`, `--video-max-width`, …).

## Raspberry Pi USB camera

`tools/pi-camera-stream.sh` streams a USB webcam from a Raspberry Pi to either app (MJPEG over TCP, port 5000).
It passes the camera's own JPEG frames through, so the Pi does almost no work.

```bash
scp tools/pi-camera-stream.sh kpi5.local:~ && ssh kpi5.local ./pi-camera-stream.sh   # try it
```

`tools/pi-camera-stream.service` keeps it running across reboots (install steps are in the file). The camera
is in `vr_command.json` as `kpi5_kamera` (`tcp://kpi5.local:5000`, format `mjpeg`). MJPEG streams need
`"extraInputArgs": "-probesize 1000000"`: both apps open streams with a tiny probe for low delay, and MJPEG
never starts with it. The example webcam delivers about 15 fps in a dim room; more light raises it.

## Raspberry Pi 5

Use **64-bit** Raspberry Pi OS. On the Pi:

```bash
sudo apt install ffmpeg fonts-dejavu-core libegl1 libgles2
# libegl1 + libgles2 let SDL draw with the GPU (OpenGL ES). Raspberry Pi OS without a desktop often lacks them;
# the app then falls back to software drawing, which works but costs CPU.
```

Build the bundle, either on a PC (cross-build) or on the Pi itself:

```bash
cd Desktop
./scripts/publish.sh            # → out/linux-arm64/ (self-contained, ~90 MB)
```

`publish.sh` runs `scripts/build-cimgui.sh` first if needed. ImGui.NET ships no ARM64 Linux library,
so we build it. On a PC that needs `g++-aarch64-linux-gnu`; on the Pi it needs `g++`. Copy
`out/linux-arm64/` to the Pi, then:

```bash
./vrcommand-desktop                     # in a desktop window (Wayland/X11)
./vrcommand-desktop --driver kmsdrm     # no desktop: straight to the screen (lowest overhead)
```

`--driver kmsdrm` must run from a text console, with no desktop session holding the display. The
user must be in the `video`, `render` and `input` groups (the default `pi` user is).

### Performance notes for weak machines

- **Video decode is the main cost.** The Pi 5 has *no* hardware H.264 decoder, so ffmpeg decodes on
  the CPU. Sending **720p instead of 1080p** from the camera is the most effective change.
  `--video-max-width 960` lets ffmpeg downscale, but that also costs CPU.
- ffmpeg outputs **yuv420p**, 2.7× less data than RGBA. The frame goes to the GPU as a YUV texture
  and SDL converts it to RGB on the GPU (OpenGL ES on the Pi).
- The UI is **drawn only when something changes**: a new video frame, input, a QR result, or a 4 Hz
  telemetry tick. Without video the app mostly sleeps.
- QR scanning runs on a background thread on the luma plane, at most 5 times per second, with only one
  scan in flight. A slow CPU lowers the QR update rate, not the UI frame rate. Every third scan also reads
  overlapping tiles one code at a time, painting each code it finds white and trying again (a few full-frame
  passes in cost): ZXing's multi-code pass often misses codes standing side by side. The passthrough room is scanned only when the view changes, with the tiles
  every time.
- `--smoke` and the *Performance* readout in the menu bar show frames/s, video frames/s and QR scan time.

## Testing

```bash
dotnet test                                                   # shared Core, desktop logic, 3D, fake device (47 tests)
dotnet run --project src/VrCommand.Desktop -- --smoke 30 --screenshot smoke.png              # passthrough room
dotnet run --project src/VrCommand.Desktop -- --smoke 30 --camera qr_sheet                   # camera panel (ffmpeg)
dotnet run --project src/VrCommand.Desktop -- --camera kpi5_kamera --exit-after 8 --screenshot live.png
python3 tools/fake_iot_device.py                              # a fake lamp to approve and control in the IoT panel
sim_vehicle.py -v ArduCopter                                  # ArduPilot SITL on tcp:127.0.0.1:5760 (the config default)
```

`--smoke` is a headless end-to-end check (SDL offscreen driver + software renderer). It opens the
passthrough room (or the `--camera` given) and waits until the scanner reads a configured QR: in the room the
non-camera object nearest the view centre, otherwise the first one. It moves the "gaze" onto it with injected
SDL mouse events, clicks, and checks that the object's action ran. In the room it also checks that the code was
found where the room drew it. It then walks towards the table, checks the rescan finds the code at its new
place, and stands still longer than unseen codes are kept, checking the code stays. It saves a screenshot and
exits 0/1.

## Known limitations / status

- Verified on x86_64 Linux, where the room `--smoke` test passes with the software, OpenGL ES, OpenGL and
  Vulkan renderers, and on a **real Raspberry Pi 5** with SDL's *software* renderer (the test Pi lacked
  `libegl1`/`libgles2`). On the Pi both `--smoke` tests pass (room and camera panel). The live USB camera on the
  camera panel is drawn at about 47 frames/s with QR scans of about 20 ms, and a room scan takes about 45 ms.
  GPU drawing and the KMSDRM path have not been tried on the Pi yet.
- The room is built for a handful of devices: with more, the start position moves back so the row still fits
  in view (also for a narrow window), and codes get smaller (about 2.5 px per module with six). If devices
  arrive later (an IoT device announcing itself) the view moves back only if you have not moved yet; otherwise
  a notice says to press `C`. Codes seen from a steep side angle are often not read; walk around to face them.
- QR engine: ZXing only. The WeChat/OpenCV engine of the Unity app is not used, because its ARM64
  package pulls in GTK and a specific FFmpeg version. ZXing reads codes down to about 2 px per module
  with the zoom-around-gaze pass.
- When run from the repo, the IoT approval file (`iot.devicesFile`) is written next to the config in
  `Assets/StreamingAssets/`, the same place the Unity app writes it. Approvals are therefore shared
  between the two apps on the same machine.
- The config loader here also accepts comments, trailing commas and any key casing; Unity's JsonUtility does
  not (it falls back to defaults, or ignores a wrongly cased key). The app warns at start when the file would
  not load the same way in Unity.
- The UI text is Turkish, matching the Unity app and the shared Core's messages.
