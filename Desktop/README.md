# VR Command: desktop / Raspberry Pi version

A lightweight Linux (x86_64 and ARM64) version of the VR app's **mouse fallback**, built with
**SDL3 + Dear ImGui** instead of Unity. It runs on machines that cannot run Unity, including a
Raspberry Pi 5. You can run it in a desktop window or full-screen without a desktop.

The **mouse is the gaze point**. A **left click on the picture is a double blink**: it selects the QR
code you are looking at. This goes further than the Unity app's mouse fallback, where the mouse only
drives the HUD buttons and selecting a QR code needs the real eye tracker.

![Desktop app in the 3D room: the built-in QR demo on the screen, gazed QR highlighted, drone/camera/IoT panels](docs/screenshot.png)

| Feature | Behaviour (same as the Unity app) |
|---|---|
| Cameras | `vr_command.json → cameras` through ffmpeg (RPi stream, RTSP, USB webcam via `v4l2`) |
| QR objects | Look at a QR and click: `udp` command, `camera` switch, or `iot` panel. An IoT device that announced the QR takes precedence. |
| Drone | MAVLink to ArduPilot/SITL, the same commands and safety rules, and the external intent (EEG) UDP port |
| IoT hub | Signed UDP hub: approve new devices, live controls (toggle/slider/enum/button) |

**Not included:** headset eye tracking and passthrough (that part stays on Windows), and the
WeChat/OpenCV QR engine (ZXing is used instead; see *Raspberry Pi notes*).

## How it relates to the Unity project

The desktop app's code lives entirely in this folder; under `Assets/` it only shares the config
(`Assets/StreamingAssets/vr_command.json`, where e.g. the Pi camera entry was added) and the Core files below.
Unity only compiles `Assets/`, so it ignores this folder.

```
Desktop/
├── src/VrCommand.Desktop/      the app
│   ├── App.cs                  main loop, gaze/click, overlay, --smoke self-test
│   ├── Scene/                  3D room: camera, software clipping/projection, world (screen, table, props)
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
dotnet run --project src/VrCommand.Desktop -- --camera demo_qr
```

`demo_qr` is a built-in source: a still image with one QR code per configured object. Use it to
try the look-and-click flow without a camera. `test_pattern` is a moving 1280×720@30 pattern for
checking the frame rate.

The config is found automatically: `--config PATH`, then `$VRCOMMAND_CONFIG`, then `./vr_command.json`,
then the file next to the binary, then `Assets/StreamingAssets/vr_command.json` (when run from the repo).

### Controls

| Input | Action |
|---|---|
| Mouse over the picture | gaze (red marker; turns yellow on a QR) |
| Left click on the picture, or `B` | double blink: run the gazed QR's action |
| `V` / `H` | close the camera (the VR app's "back to passthrough") |
| `Tab` | telemetry overlay on/off |
| `T` `L` `Space` arrows `PgUp`/`PgDn` `Z`/`X` | drone: takeoff, land, hover, move, up/down, yaw (toggle in the Drone panel) |
| `F11` / `F12` / `Ctrl+Q` | fullscreen / screenshot / quit |

**3D room** (the default view; `F2` switches to the flat picture and back). The camera picture is a big
screen in a room, like the panel in the headset, and every `vr_command.json` object is a cube on a table.

| Input | Action |
|---|---|
| `W` `A` `S` `D` | walk forward / left / back / right (`Shift` runs) |
| `Q` / `E` | turn left / right |
| `R` / `F` | look up / down |
| right mouse button + drag | look around |
| `C` | back to the starting view |
| left click on a cube | run that object's action, like looking at the device and blinking |

The 3D view is drawn with SDL's own renderer (`SDL_RenderGeometry`), so it needs no extra library and runs
on the same backends as the rest of the app (OpenGL ES on a Raspberry Pi).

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
  scan in flight. A slow CPU lowers the QR update rate, not the UI frame rate.
- `--smoke` and the *Performance* readout in the menu bar show frames/s, video frames/s and QR scan time.

## Testing

```bash
dotnet test                                                   # shared Core, desktop logic, 3D, fake device (34 tests)
dotnet run --project src/VrCommand.Desktop -- --smoke 30 --screenshot smoke.png              # 3D view
dotnet run --project src/VrCommand.Desktop -- --smoke 30 --view 2d                           # flat view
dotnet run --project src/VrCommand.Desktop -- --camera kpi5_kamera --exit-after 8 --screenshot live.png
python3 tools/fake_iot_device.py                              # a fake lamp to approve and control in the IoT panel
sim_vehicle.py -v ArduCopter                                  # ArduPilot SITL on tcp:127.0.0.1:5760 (the config default)
```

`--smoke` is a headless end-to-end check (SDL offscreen driver + software renderer). It opens the demo
QR source through ffmpeg, waits for the first configured QR, moves the "gaze" onto it with injected SDL
mouse events, clicks, checks that the object's action ran, saves a screenshot and exits 0/1.

## Known limitations / status

- Verified on x86_64 Linux (software, OpenGL ES, OpenGL and Vulkan renderers) and on a **real Raspberry
  Pi 5**: the `--smoke` test passes there, and the 3D view with the live USB camera runs at about 46 frames/s
  with QR scans of about 17 ms, using SDL's *software* renderer (the test Pi lacked `libegl1`/`libgles2`).
  GPU drawing and the KMSDRM path have not been tried on the Pi yet.
- QR engine: ZXing only. The WeChat/OpenCV engine of the Unity app is not used, because its ARM64
  package pulls in GTK and a specific FFmpeg version. ZXing reads codes down to about 2 px per module
  with the zoom-around-gaze pass.
- When run from the repo, the IoT approval file (`iot.devicesFile`) is written next to the config in
  `Assets/StreamingAssets/`, the same place the Unity app writes it. Approvals are therefore shared
  between the two apps on the same machine.
- The UI text is Turkish, matching the Unity app and the shared Core's messages.
