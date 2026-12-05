# ViveProEye_OculomotorLab

Unity project for an **HTC Vive Pro Eye**. You look at something and blink to select it. The same scene can show the headset camera, open a network camera, send a command for a QR code, fly an ArduPilot vehicle over MAVLink, and approve IoT devices that announce themselves on UDP.

The Player Settings name is `ViveProEye_OculomotorLab` (company `MattBarb`, bundle version `1.1`). The editor version pinned in `ProjectSettings/ProjectVersion.txt` is **Unity 2022.3.32f1**.

In-app labels, logs, and most code comments are Turkish.

## What you can do from the main scene

`Assets/Scenes/MainScene.unity` is the scene to open. It wires the pieces below together. Three more scenes under `Assets/Ocular Detect Test/` run timed eye-movement tasks and write eye samples to text files.

| Piece | What it does |
|---|---|
| Gaze and blink | SRanipal eye data. A double blink selects the HUD button or QR code you are looking at. |
| Headset view | SteamVR tracked camera (or a webcam) as passthrough, with an optional fisheye dome. |
| Network cameras | FFmpeg decodes a configured URL onto a head-locked panel. |
| QR actions | A QR code maps to a UDP command, a camera switch, or an IoT device panel. |
| Drone | MAVLink link to ArduPilot, with a gaze menu and Editor keyboard commands. |
| IoT hub | HMAC-signed UDP. A new device stays unused until someone accepts it in the HUD. |

Without eye data, the mouse can stand in for gaze on the HUD buttons, and a left click selects the button. QR selection uses the eye tracker. See [Getting started](getting-started.md).

## Read next

- [Repository layout](repository-layout.md) — folders, shared code, what Git LFS stores.
- [Getting started](getting-started.md) — clone, open, Play, keys, player builds.
- [Configuration](configuration.md) — `Assets/StreamingAssets/vr_command.json`.
- [Systems](systems.md) — how gaze, cameras, QR, the vehicle link, and the IoT hub fit together.
