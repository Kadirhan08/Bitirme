# ViveProEye_OculomotorLab

Unity **2022.3.32f1** project on the `documentation` branch. The player product name is `ViveProEye_OculomotorLab` (company `MattBarb`, bundle `1.1`). The project name stored in Player Settings is `HTC_ViveProEye_Master`. Eye tracking goes through the HTC SRanipal scripts under `Assets/ViveSR/`.

GitHub's default branch is `main`. These pages do not describe `main`. That branch adds a root `README.md`, an `SDLI/` app, and a `kpi5_kamera` entry in `vr_command.json`. Clone with `-b documentation`, as in [Getting started](getting-started.md).

On `Assets/Scenes/MainScene.unity` you look at a HUD button or a QR code and blink twice to select it. The same scene shows the headset camera, can switch to a network camera decoded by FFmpeg, sends a UDP command or opens an IoT panel for a QR code, and talks MAVLink to a vehicle using ArduCopter mode numbers. Three other scenes under `Assets/Ocular Detect Test/` run a timed sphere task and write eye samples to a text file.

In-app labels, toasts, and most comments are Turkish.

`MainScene` saves a few values that differ from the C# field initializers. The other pages use the **scene** values for anything Play mode actually runs, and they name the initializer when it differs. `vr_command.json` does not override those Inspector fields unless the page says it does.

## What the main scene does

| Piece | What it does |
|---|---|
| Gaze and blink | SRanipal v2 openness and gaze rays. A double blink selects the HUD button or the QR code under the gaze point. |
| Headset picture | SteamVR tracked camera by default. If that camera fails to start, the feed looks for a webcam whose name contains `Vive`. `F` toggles a fisheye dome. |
| Network cameras | FFmpeg decodes a URL from `vr_command.json` onto a head-locked panel. |
| QR actions | The code's text maps to a UDP payload, a camera id, or an IoT device panel. |
| Drone | MAVLink link. Gaze menu plus, in the Editor only, keyboard commands. |
| IoT hub | HMAC-signed UDP. A new device stays pending until **Kabul et** or **Reddet**. |

With no eye data, the mouse aims at HUD buttons and a left click selects the button under the cursor, after the same dwell time as a blink. That click does not select QR codes. See [Getting started](getting-started.md).

## Read next

- [Repository layout](repository-layout.md) — folders, which scripts are on which objects, Git LFS.
- [Getting started](getting-started.md) — clone, open, Play, keys, eye-test scenes, player build.
- [Configuration](configuration.md) — `Assets/StreamingAssets/vr_command.json`, and which timings that file does not change.
- [Systems](systems.md) — gaze, cameras, QR, MAVLink, and the IoT framing.
