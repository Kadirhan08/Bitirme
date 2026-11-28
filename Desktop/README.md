# VR Command: desktop / Raspberry Pi version

A lightweight Linux (x86_64 and ARM64) version of the VR app's **mouse fallback**, built with
**SDL3 + Dear ImGui** instead of Unity. It runs on machines that cannot run Unity, including a
Raspberry Pi 5. You can run it in a desktop window or full-screen without a desktop.

The **mouse is the gaze point**. A **left click on the picture is a double blink**: it selects the QR
code you are looking at. This goes further than the Unity app's mouse fallback, where the mouse only
drives the HUD buttons and selecting a QR code needs the real eye tracker.

![Desktop app: built-in QR demo source, gazed QR highlighted, drone/camera/IoT panels](docs/screenshot.png)

| Feature | Behaviour (same as the Unity app) |
|---|---|
| Cameras | `vr_command.json → cameras` through ffmpeg (RPi stream, RTSP, USB webcam via `v4l2`) |
| QR objects | Look at a QR and click: `udp` command, `camera` switch, or `iot` panel. An IoT device that announced the QR takes precedence. |
| Drone | MAVLink to ArduPilot/SITL, the same commands and safety rules, and the external intent (EEG) UDP port |
| IoT hub | Signed UDP hub: approve new devices, live controls (toggle/slider/enum/button) |

**Not included:** headset eye tracking and passthrough (that part stays on Windows), and the
WeChat/OpenCV QR engine (ZXing is used instead; see *Raspberry Pi notes*).

## How it relates to the Unity project

Nothing under `Assets/` was changed. Unity only compiles `Assets/`, so it ignores this folder.

```
Desktop/
├── src/VrCommand.Desktop/      the app
│   ├── App.cs                  main loop, gaze/click, overlay, --smoke self-test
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

Run `--help` for all flags (`--driver`, `--renderer`, `--fullscreen`, `--ui-scale`, `--video-max-width`, …).

## Raspberry Pi 5

Use **64-bit** Raspberry Pi OS. On the Pi:

```bash
sudo apt install ffmpeg fonts-dejavu-core     # usually already installed on Raspberry Pi OS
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
dotnet test                                                   # shared Core + desktop logic (24 tests)
dotnet run --project src/VrCommand.Desktop -- --smoke 30 --screenshot smoke.png
python3 tools/fake_iot_device.py                              # a fake lamp to approve and control in the IoT panel
sim_vehicle.py -v ArduCopter                                  # ArduPilot SITL on tcp:127.0.0.1:5760 (the config default)
```

`--smoke` is a headless end-to-end check (SDL offscreen driver + software renderer). It opens the demo
QR source through ffmpeg, waits for the first configured QR, moves the "gaze" onto it with injected SDL
mouse events, clicks, checks that the object's action ran, saves a screenshot and exits 0/1.

## Known limitations / status

- Verified on x86_64 Linux and on ARM64 under QEMU emulation (same `--smoke` test, same screenshot).
  **Not yet run on a physical Raspberry Pi.** Real frame rates and the KMSDRM path still need checking
  on the hardware.
- The CPU figures measured so far are from SDL's *software* renderer. On the Pi, SDL uses OpenGL ES and
  the YUV conversion moves to the GPU.
- QR engine: ZXing only. The WeChat/OpenCV engine of the Unity app is not used, because its ARM64
  package pulls in GTK and a specific FFmpeg version. ZXing reads codes down to about 2 px per module
  with the zoom-around-gaze pass.
- When run from the repo, the IoT approval file (`iot.devicesFile`) is written next to the config in
  `Assets/StreamingAssets/`, the same place the Unity app writes it. Approvals are therefore shared
  between the two apps on the same machine.
- The UI text is Turkish, matching the Unity app and the shared Core's messages.
