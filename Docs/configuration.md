# Configuration

`AppConfig` reads `Application.streamingAssetsPath` + `vr_command.json` the first time something touches `AppConfig.Data`. In the Editor that folder is `Assets/StreamingAssets/`. A missing file sets `LoadError` to `<path> yok, varsayılanlar kullanılıyor`. A parse exception sets `LoadError` to `vr_command.json okunamadı (…)`, and the in-memory defaults are used. Either warning is logged with the `[AppConfig]` prefix, and `CameraMenu` shows it as a yellow toast.

`JsonUtility.FromJson` parses the file. Field names must match the C# fields. Unknown JSON fields are ignored. After a successful parse, a null `cameras`, `objects`, `vehicle`, `iot`, `blink`, or `gaze` is replaced with an empty array or a new default object.

There is no reload key. `GazeSelector` copies `blink` and `gaze` in `Start`. Edit the file before Play.

Negative numbers in `blink` and `gaze` mean "leave the component value". The sample sets every one of them to `-1`, so Play uses the numbers saved on **Kamera**. Those are not all equal to the C# initializers. See [Scene values the JSON does not change](#scene-values-the-json-does-not-change).

## Sample file

This is the committed `Assets/StreamingAssets/vr_command.json`:

```json
{
    "ffmpegPath": "ffmpeg",
    "cameras": [
        {
            "id": "rpi_kamera",
            "name": "RPi kamerası (etukendk)",
            "url": "tcp://etukendk:5000",
            "format": "h264",
            "hfov": 62,
            "extraInputArgs": ""
        },
        {
            "id": "rpi_kamera_udp",
            "name": "RPi kamerası (UDP)",
            "url": "udp://0.0.0.0:5000?overrun_nonfatal=1&fifo_size=50000",
            "format": "h264",
            "hfov": 62,
            "extraInputArgs": ""
        }
    ],
    "vehicle": {
        "enabled": true,
        "connection": "tcp:127.0.0.1:5760",
        "takeoffAlt": 3,
        "speed": 1,
        "yawRate": 0.5,
        "moveTime": 1,
        "intentUdpPort": 14600
    },
    "objects": [
        {
            "qr": "masa_lambasi",
            "name": "Masa lambası",
            "type": "udp",
            "host": "",
            "port": 4210,
            "command": "toggle"
        },
        {
            "qr": "rpi_kamera",
            "name": "RPi kamerası",
            "type": "camera",
            "host": "",
            "port": 0,
            "command": "rpi_kamera"
        }
    ],
    "iot": {
        "enabled": true,
        "hubName": "bitirme-hub",
        "mdns": true,
        "port": 4200,
        "sharedKey": "vrcmd-anahtar-degistir",
        "requireKey": true,
        "autoAccept": false,
        "offlineFactor": 3,
        "removeAfterSec": 300,
        "devicesFile": "iot_devices.json"
    },
    "blink": { "shortMin": -1, "shortMax": -1, "doubleWindow": -1, "closedThreshold": -1, "openThreshold": -1 },
    "gaze": { "dwellBeforeBlink": -1, "rememberAfterLeave": -1 }
}
```

## `cameras`

`CameraMenu` builds one HUD row per entry. `AppConfig.FindCamera` matches `id` with ordinal ignore-case. A QR object of type `camera` puts that id in `command`.

| Field | Meaning |
|---|---|
| `id` | Lookup key. |
| `name` | HUD label. Empty falls back to `id`. |
| `url` | FFmpeg input. Tooltip examples: `tcp://host:5000`, `udp://0.0.0.0:5000`, `rtsp://...`, `http://.../stream.mjpg`. |
| `format` | Passed as `ffmpeg -f` when non-empty. The sample uses `h264`. Empty lets FFmpeg detect the format; the tooltip names RTSP and HTTP for that case. |
| `hfov` | Degrees. `ShowRemote` uses this when it is greater than 1, otherwise 62. The tooltip cites Raspberry Pi Camera Module v2 as 62, Module 3 as 66, Module 3 Wide as 102. |
| `extraInputArgs` | Inserted before `-i`. Tooltip example: `-rtsp_transport tcp`. |

`ffmpegPath` is the FFmpeg executable. `"ffmpeg"` or `"ffmpeg.exe"` means "search". Any other string is used only if that file exists. Search order is in [Getting started](getting-started.md#network-cameras).

## `vehicle`

| Field | Sample | Meaning |
|---|---|---|
| `enabled` | true | False: `VehicleLinkBehaviour` sets `StartError` to `araç bağlantısı kapalı (vr_command.json → vehicle.enabled)` and disables itself. |
| `connection` | `tcp:127.0.0.1:5760` | `tcp` connects out. `udp` and `udpin` listen. `udpout` sends. Tooltip examples: `tcp:127.0.0.1:5760` (SITL), `udp:0.0.0.0:14550` (listen), `udpout:100.x.x.x:14550`. A non-empty `connectionOverride` on the component replaces this. |
| `takeoffAlt` | 3 | Metres, `MAV_CMD_NAV_TAKEOFF` altitude. |
| `speed` | 1 | Metres per second for forward, back, left, right, up, down. |
| `yawRate` | 0.5 | Radians per second for `yaw_left` / `yaw_right`. |
| `moveTime` | 1 | Seconds a motion intent keeps sending that velocity. |
| `intentUdpPort` | 14600 | Bind `0.0.0.0` on this UDP port. `0` leaves it closed. Tooltip text: a future external source such as EEG. |

## `objects`

`ObjectCommandSender.Find` first looks for an **accepted** IoT device whose `qr` field equals the code (ignore-case). It then scans this array the same way. The IoT match wins, and the action type becomes `iot` with `command` set to the device id.

| Field | Meaning |
|---|---|
| `qr` | Payload that must equal the decoded QR text. |
| `name` | Toast text. Empty uses `qr`. |
| `type` | `udp`, `camera`, or `iot`. Anything else returns `bilinmeyen nesne türü`. |
| `host` | UDP only. Empty sends to `255.255.255.255`. Otherwise an IPv4 address, or a DNS name (tooltip example `esp32-lamba.local`) resolved to the first IPv4 address. |
| `port` | UDP destination for type `udp`. The sample object `masa_lambasi` uses 4210, which is `IotProtocol.DefaultDevicePort`. The sample camera object sets `port` to 0; a `camera` action does not read `port`. |
| `command` | UDP: UTF-8 payload. `camera`: camera `id`. `iot`: device id passed to `IotMenu.OpenDevice`. |

The sample QR `masa_lambasi` broadcasts the bytes of `toggle` to port 4210. The sample QR `rpi_kamera` opens camera id `rpi_kamera`. A UDP send listens for one second. A reply is queued for `QrGazeSender` to toast. A timeout toasts `cevap yok (ESP32 açık ve aynı ağda mı?)`.

## `iot`

| Field | Sample | Meaning |
|---|---|---|
| `enabled` | true | False: the after-scene bootstrap does not create the hub. |
| `hubName` | `bitirme-hub` | mDNS host label. Devices look up `<hubName>.local`. The tooltip says the name `etuken` is a Linux hostname and should not be used. |
| `mdns` | true | Listen on UDP 5353, group `224.0.0.251`. |
| `port` | 4200 | Hub UDP port. Tooltip: match the device's `HUB_PORT`. |
| `sharedKey` | `vrcmd-anahtar-degistir` | HMAC-SHA256 key. Tooltip: match the device's `IOT_KEY`. The committed value is a placeholder. |
| `requireKey` | true | Drop frames signed with `-` or with a bad HMAC. Tooltip: `false` is for experiments. |
| `autoAccept` | false | False: a new id is `Pending` until **Kabul et**. Tooltip: `true` is for experiments. |
| `offlineFactor` | 3 | Mark offline after this many of the device's own heartbeat intervals of silence. |
| `removeAfterSec` | 300 | Remove the live entry after this many seconds of silence. An accepted device is written to `devicesFile` first. |
| `devicesFile` | `iot_devices.json` | Relative paths are under `StreamingAssets`. The file is not in the tree and is not listed in `.gitignore`. |

The approval file is JSON written by `IotHub.SaveKnown`, with `_aciklama` and a `devices` array of `id`, `name`, `type`, `approval` (`accepted` or `rejected`), `firstSeen`, `lastSeen`, `lastIp`. It is created on the first accept or reject. It is not in git. The `_aciklama` string says to delete an entry if that device should be asked again. `IotHub.Forget` also removes an id from that file; no HUD button calls `Forget`.

Message fields (`t`, `fw`, `hb`, `cmd`) are in [Systems](systems.md#iot-hub). They are not keys in `vr_command.json`.

## `blink` and `gaze`

`GazeSelector` applies a value only when it is `>= 0`.

| JSON field | Copied onto | Value saved on MainScene |
|---|---|---|
| `blink.shortMin` / `shortMax` | `BlinkDetector` | 0.02 / 0.4 |
| `blink.doubleWindow` | `BlinkDetector` | 0.6 |
| `blink.closedThreshold` / `openThreshold` | `BlinkDetector` | 0.35 / 0.5 |
| `gaze.dwellBeforeBlink` | `GazeSelector` | 0.3 |
| `gaze.rememberAfterLeave` | `GazeSelector` | 0.7 |

`minClosed`, `maxClosed`, `cooldown`, `longMin`, and `longMax` are not in the JSON. On MainScene they are 0.4, 1.0, 0.5, 1.5, and 2.5.

## Scene values the JSON does not change

These are serialized on **Kamera** in `MainScene.unity`. The C# initializers differ; Play uses the scene.

| Field | Scene | Script initializer |
|---|---|---|
| `BlinkDetector.longMin` / `longMax` | 1.5 / 2.5 | 2 / 4 |
| `GazeOnCameraFeed.cropTop` / `cropBottom` | 0.25 / 0.25 | 0.15 / 0.15 |
| `GazeOnCameraFeed.cropLeft` / `cropRight` | 0.15 / 0.15 | 0.08 / 0.08 |
| `GazeOnCameraFeed.cameraHorizontalFov` | 70 | 100 |
| `GazeOnCameraFeed.fisheyeScale` | 1.5 | 1 |
| `QrGazeSender.forgetAfter` | 1 | 1.5 |
| `QrGazeSender.gazeHoldTime` | 1.2 | 1.5 |

`cameraHorizontalFov` sizes the **headset** flat panel. A network camera uses that entry's `hfov` instead.
