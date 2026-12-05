# Configuration

`AppConfig` reads `Assets/StreamingAssets/vr_command.json` the first time `AppConfig.Data` is used. The path is `Application.streamingAssetsPath` plus `vr_command.json`. A missing file or a JSON error is stored in `AppConfig.LoadError`, logged as a warning, and the in-memory defaults are used. `CameraMenu` shows that warning as a toast.

Unity's `JsonUtility` parses the file, so names must match the C# fields and unknown fields are ignored. Arrays that fail to parse are replaced with empty arrays.

Negative numbers in `blink` and `gaze` mean "leave the component value". The sample file sets every one of those to `-1`.

## Top-level fields

| Field | Used by | Sample / default |
|---|---|---|
| `ffmpegPath` | `FfmpegVideoSource` | `"ffmpeg"` |
| `cameras` | `CameraMenu`, QR `camera` actions | Two entries, see below |
| `vehicle` | `VehicleLinkBehaviour` | Enabled, `tcp:127.0.0.1:5760` |
| `objects` | `ObjectCommandSender` | A UDP lamp and a camera QR |
| `iot` | `IotHubBehaviour` | Enabled, port 4200 |
| `blink` | `GazeSelector` copies values `>= 0` onto `BlinkDetector` | All `-1` |
| `gaze` | `GazeSelector` copies `dwellBeforeBlink` and `rememberAfterLeave` when `>= 0` | All `-1` |

`GazeSelector` applies `blink` and `gaze` in `Start`. Edit the JSON before Play; there is no reload key.

## `cameras`

Each `CameraEntry`:

| Field | Meaning |
|---|---|
| `id` | Lookup key. A QR action of type `camera` puts this id in `command`. Matching is case-insensitive. |
| `name` | HUD label. The id is shown when the name is empty. |
| `url` | FFmpeg input URL. The tooltip examples are `tcp://host:5000`, `udp://0.0.0.0:5000`, `rtsp://...`, and `http://.../stream.mjpg`. |
| `format` | Passed as `ffmpeg -f`. Sample entries use `h264`. An empty string lets FFmpeg detect the format (the tooltip names RTSP and HTTP for that). |
| `hfov` | Horizontal field of view in degrees, applied to the head-locked panel. The tooltip cites Raspberry Pi Camera Module v2 as 62, Module 3 as 66, and Module 3 Wide as 102. |
| `extraInputArgs` | Inserted before `-i`. The tooltip example is `-rtsp_transport tcp`. |

The committed entries are `rpi_kamera` (`tcp://etukendk:5000`, hfov 62) and `rpi_kamera_udp` (`udp://0.0.0.0:5000?overrun_nonfatal=1&fifo_size=50000`, hfov 62).

## `vehicle`

| Field | Meaning |
|---|---|
| `enabled` | When false, `VehicleLinkBehaviour` disables itself and records `araç bağlantısı kapalı`. |
| `connection` | `tcp:host:port`, `udp:host:port`, `udpin:host:port` (listen), or `udpout:host:port` (send). The tooltip examples are `tcp:127.0.0.1:5760` (SITL), `udp:0.0.0.0:14550` (listen), and `udpout:100.x.x.x:14550`. An Inspector `connectionOverride` on `VehicleLinkBehaviour` replaces this string when it is non-empty. |
| `takeoffAlt` | Metres, passed to `IntentExecutor` (sample 3). |
| `speed` | Metres per second for forward/back/left/right/up/down (sample 1). |
| `yawRate` | Radians per second for yaw intents (sample 0.5). |
| `moveTime` | How long a motion intent keeps sending that velocity (sample 1 second). |
| `intentUdpPort` | UDP port for external intent text. `0` leaves it closed. Sample value is 14600. The field tooltip describes this as a future external source such as EEG. |

## `objects`

`ObjectCommandSender.Find` checks accepted IoT devices first (a device whose `qr` field equals the code). It then scans this array, case-insensitive on `qr`.

| Field | Meaning |
|---|---|
| `qr` | Exact QR payload. |
| `name` | Text used in the toast. Falls back to `qr`. |
| `type` | `udp`, `camera`, or `iot`. Anything else fails with `bilinmeyen nesne türü`. |
| `host` | UDP only. Empty sends a broadcast to `255.255.255.255`. Otherwise an IPv4 address or a DNS name (the tooltip example is `esp32-lamba.local`). |
| `port` | UDP destination port. Sample objects use 4210, which is also `IotProtocol.DefaultDevicePort`. |
| `command` | UDP: the UTF-8 payload. `camera`: the camera `id`. `iot`: the device id to open. |

The sample objects are QR `masa_lambasi` (UDP `toggle` on port 4210, empty host) and QR `rpi_kamera` (open camera `rpi_kamera`).

A `udp` send waits up to one second for a reply datagram and enqueues it for `QrGazeSender` to show. A timeout reports that there was no reply.

## `iot`

| Field | Sample | Meaning |
|---|---|---|
| `enabled` | true | When false, the runtime bootstrap does not create the hub. |
| `hubName` | `bitirme-hub` | mDNS name. Devices resolve `<hubName>.local`. The tooltip says not to use the name `etuken`. |
| `mdns` | true | Answer mDNS queries on UDP 5353. |
| `port` | 4200 | Hub UDP port. The tooltip says this must match the device's `HUB_PORT`. |
| `sharedKey` | `vrcmd-anahtar-degistir` | HMAC-SHA256 key. The tooltip says it must match the device's `IOT_KEY`. Replace the sample value. |
| `requireKey` | true | Reject frames whose signature is `-` or which fail HMAC. The tooltip says `false` is for experiments only. |
| `autoAccept` | false | When false, a registering device waits for **Kabul et**. The tooltip says `true` is for experiments only. |
| `offlineFactor` | 3 | A device is offline after this many heartbeat intervals of silence. |
| `removeAfterSec` | 300 | Drop a silent device from the live list after this many seconds. The tooltip says the approval decision is kept. |
| `devicesFile` | `iot_devices.json` | Approval store. A relative path is under `StreamingAssets`. The file is created at runtime and is not committed. |

## `blink` and `gaze`

| JSON field | Component field | Inspector default |
|---|---|---|
| `blink.shortMin` / `shortMax` | `BlinkDetector.shortMin` / `shortMax` | 0.02 / 0.4 |
| `blink.doubleWindow` | `BlinkDetector.doubleWindow` | 0.6 |
| `blink.closedThreshold` / `openThreshold` | same names on `BlinkDetector` | 0.35 / 0.5 |
| `gaze.dwellBeforeBlink` | `GazeSelector.dwellBeforeBlink` | 0.3 |
| `gaze.rememberAfterLeave` | `GazeSelector.rememberAfterLeave` | 0.7 |

`minClosed`, `maxClosed`, `cooldown`, `longMin`, and `longMax` exist only on the `BlinkDetector` component. They are not in the JSON.
