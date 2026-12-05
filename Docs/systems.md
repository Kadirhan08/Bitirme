# Systems

Play on `MainScene` starts SRanipal v2, opens the MAVLink socket and the IoT hub, and builds the three HUD buttons. Each frame, `FaceTracking` updates openness and gaze, `BlinkDetector` classifies blinks, and `GazeSelector` or `QrGazeSender` turns a double blink into a button or a QR action.

## Startup

1. `SRanipal_Eye_Framework` on **Face Tracking** calls `SRanipal_API.Initial` for eye v2 (`EnableEyeVersion` is version 2, `EnableEyeDataCallback` is on).
2. `FaceTracking.Measurement` registers the v2 eye callback because that flag is on.
3. `GazeOnCameraFeed.Start` opens the SteamVR tracked camera in distorted mode (scene `fisheye` is on) or, if that fails, a webcam whose name contains `Vive`.
4. `CameraMenu`, `DroneMenu`, and `IotMenu` call `HeadHud.Ensure()`. The `HeadHud` already on **Kamera** is used. They create **Kameralar**, **Drone**, and **IoT**.
5. `VehicleLinkBehaviour` opens `vehicle.connection` unless `vehicle.enabled` is false, and binds the intent UDP port when it is greater than 0.
6. After the scene loads, `IotHubBehaviour.Bootstrap` creates `IoT` when `CameraMenu` is present and `iot.enabled` is true.

Execution order on the feed object: `BlinkDetector` -50, `IotHubBehaviour` 70 (on the runtime object), `VehicleLinkBehaviour` 80, `CameraMenu` 90, `IotMenu` 91, `GazeOnCameraFeed` 100, `GazeSelector` 105, `QrGazeSender` 110.

## Eye tracking

`FaceTracking.Tracking` (in `Update`) reads the XR head node (`CommonUsages.devicePosition` and `deviceRotation`). Gaze rays come from `SRanipal_Eye_v2.GetGazeRay` for the left and right eye, using the callback's `EyeData_v2` when the callback is registered. Origins are transformed by `XR Head`. Directions are transformed by `XR Left Eye` and `XR Right Eye`.

`LateUpdate` then calls `SetHeadEyesHandsPosition`, which writes that head pose onto the `XR Head` object and moves each eye object to that eye's gaze origin. `GazeContingency` pushes world origins and directions through a queue of at most 5 samples (`filterSize`), replaces them with the average, and sets `gaze_contingency_L` / `_R` to origin + direction.

Per-eye X gaze directions stored for the log are negated (`gaze_direct_L.x *= -1` and the same for the right eye) inside the callback, before the log row is built. The world-space rays used for selection are the `GetGazeRay` results, not those negated log fields.

`FollowAtGaze` can copy `gaze_contingency_L` or `_R` onto its transform. If the chosen eye's validity mask is below 31 it uses the other eye. `MainScene` saves `gazeMode` = `None` on both visualizers, so this does not run until that enum is changed.

`InputManager` handles only `S` (`StartDataRecord`), `E` (`StopDataRecord`), and `C` (`EyesCalibration`). Where the log file goes is in [Getting started](getting-started.md#player-build).

## Blinks and HUD selection

`BlinkDetector` reads `FaceTracking.openness_L` and `openness_R`. Both eyes must cross `closedThreshold`, then both must cross `openThreshold`. On open it may raise:

- `DeliberateBlink` when the closure lasted `minClosed`–`maxClosed` (0.4–1.0 s on the scene) and `cooldown` (0.5 s) has elapsed
- `LongBlink` when it lasted `longMin`–`longMax` (1.5–2.5 s on the scene)
- `DoubleBlink` when two closures each lasted `shortMin`–`shortMax` (0.02–0.4 s) and the second close began within `doubleWindow` (0.6 s) of the first open

`GazeOnCameraFeed` subscribes to `LongBlink`. The handler returns immediately when `toggleWithLongBlink` is off or the view is already `Headset`. Otherwise it calls `ShowPassthrough`.

`GazeSelector` raycasts to `maxDistance` (2.5 m). The ray is `GazeOnCameraFeed.GazeOrigin` / `GazeDirection` when `GazeRayValid` is set. That ray is the average of the valid eyes' world rays from `FaceTracking`. While the eyes are closing, `holdGazeDuringBlink` (on in the scene) keeps the last clean sample (`preCloseLookback` 0.1 s) so the tracker does not jump to the middle of the picture. `compensateHeadRotation` moves that held direction with the head, except while a HUD button owns the gaze, in which case the held direction is stored in head space.

A hit must be a `GazeButton` that is interactable and active. It must be looked at for `dwellBeforeBlink` (0.3 s). After the ray leaves, it stays eligible for `rememberAfterLeave` (0.7 s). Another selection inside `cooldown` (0.8 s) is ignored. While a button is current, `GazeSelector.OwnsGaze` is true and `QrGazeSender` ignores the double blink.

`GazeButton` uses a dark quad, a yellow edge while dwell is below 1, and a green edge at full dwell. Labels are `TextMesh` with the built-in `LegacyRuntime` font.

`HudMenu.Add` places buttons in a grid: column = `index % columns`, row = `index / columns`, yaw increases to the right, pitch decreases downward.

- **Kameralar** opens **Passthrough (gözlük)**, one row per camera, and **Listeyi kapat**. One column, 24° wide, anchored at yaw 4°, pitch 12°.
- **Drone** opens 14 intents in 3 columns, then **Menüyü kapat**. Labels, in order: Kalkış, Havada dur, İniş, İleri, Geri, Eve dön (RTL), Sol, Sağ, Yukarı, Sola dön, Sağa dön, Aşağı, Arm, Disarm.
- **IoT** lists pending devices as `Yeni: <name> (onayla?)`, then known devices with `· çevrimdışı` when `Online` is false. Six rows per page, then **Sonraki sayfa** when needed, then **Listeyi kapat**.

Opening any of the three calls the others' close methods.

The mouse fallback is in [Getting started](getting-started.md#play-without-a-headset). It calls the same `OnDoubleBlink` as a real double blink, including dwell and cooldown, and it does not raise `BlinkDetector.DoubleBlink`.

## Cameras and the view

`GazeOnCameraFeed` has views `Headset` and `Remote`.

**Headset.** `FeedSource.SteamVR` (scene `source` 0) uses `SteamVrTrackedCamera` and OpenVR. At subsystem registration `ShutdownLeftoverOpenVR` calls `OpenVR.Shutdown()`. A missing `openvr_api` DLL is ignored. Any other exception is logged as `Eski OpenVR bağlantısı kapatılamadı`. `undistorted` true with `fisheye` true still starts distorted frames, because `Start` passes `undistorted && !fisheye`. `FeedSource.WebCam` uses `WebCamTexture`. The SteamVR failure path uses that webcam search too.

Frame layout `Auto` (scene value 0) treats aspect under 1 as top/bottom, over 2.2 as side by side, and anything else as mono. Stereo frames keep one eye. On the flat headset picture, with `cropOnlySteamVR` true, the scene crop (top/bottom 0.25, left/right 0.15) is applied when `steamCam` is non-null. The webcam fallback has `steamCam == null`, so that crop is skipped.

**Network.** `CameraMenu.Open` builds `FfmpegVideoSource`, starts it, and calls `ShowRemote(source, hfov, name)`. The process arguments are:

```text
-hide_banner -loglevel info -nostdin -fflags nobuffer -flags low_delay -probesize 32 -analyzeduration 0
<extraInputArgs> -f <format> -i "<url>" -an -sn -pix_fmt rgba -f rawvideo -fps_mode passthrough pipe:1
```

`-f <format>` is omitted when `format` is empty. Width and height are parsed from the first stderr `Video:` line that contains `NNNxNNN`. `CameraMenu` warns when no frame has arrived for `staleAfter` seconds (2; the component has no scene override). `V`, `H`, trigger, trackpad-click without grip, and a long blink call `ShowPassthrough`. Changing the view to `Headset` stops FFmpeg. Trigger and pad also read OpenVR buttons when Unity's XR input lists no controllers.

The panel is placed on each game camera at `distance` 3 m (`followHead` is on). `FisheyeActive` requires `fisheye`, headset view, a SteamVR camera in the distorted frame type, and a built lens. The dome radius is 8 m, `fisheyeMaxAngle` is 95°, `fisheyePitch` is 0, and `fisheyeScale` is 1.5 in the scene (the script initializer is 1). If SteamVR provides no lens, `FisheyeLens.Equidistant` uses `fisheyeFallbackFov` 150. **F** calls `SetFisheye`, which switches `SetFrameType` and drops the dome mesh so it is rebuilt.

When the dome is not active, `immersive` or `matchCameraFov` (both true in the scene) sizes the quad from `FeedHorizontalFov`: the remote entry's `hfov`, or `cameraHorizontalFov` (70 in the scene) for the headset. **I** toggles `immersive`. While it is true, `ImmersiveBackdrop` (a black inside-out sphere) is active on the game camera. The field tooltip describes this as black around the panel, with the panel matching the camera's field of view.

The red gaze marker (`markerSize` 0.05) is shown when the gaze ray hits the panel. `OnBlink` is subscribed to `DeliberateBlink` only. It sets `flashUntil` for 0.5 s, and while that time remains the marker uses `blinkColor` (green). `DoubleBlink` and `LongBlink` are subscribed to `OnBlinkEvent`, which updates the held gaze and does not change the marker color. `LongBlink` also calls `OnLongBlink`, which can return to passthrough. `QrGazeSender` calls `Flash()` after a send, and `Flash` calls `OnBlink`, so a sent QR action turns the marker green as well. `HasGaze` is true only for that panel hit. QR code positions use `GazePixel` from the hit's texture coordinate.

## QR codes

`QrGazeSender` scans every `scanInterval` seconds (0.2). The scene `engine` is `WeChat` (enum 0). `WeChatQr.Init` loads `detect.prototxt`, `detect.caffemodel`, `sr.prototxt`, and `sr.caffemodel` from `StreamingAssets/wechat_qrcode/`. Missing models still construct `WeChatQRCode` and return a warning that reading will be weaker. If `Init` throws, or `OPENCVSHARP` is not defined (`Available` is then false and `Init` returns `OpenCvSharp etkin değil…`), the component switches to ZXing (`zxing.unity.dll`, QR only, `TryHarder`). Standalone player settings define `OPENCVSHARP`.

`zoomAroundGaze` also scans a `zoomCropSize` (220) crop around the gaze pixel, scaled by `zoomFactor` (3). A code that disappears stays in `tracks` for `forgetAfter` seconds (1 on the scene; the script initializer is 1.5). Outlines are cyan (`drawOutlines` on). The code under the gaze is yellow.

On `DoubleBlink`, if `GazeSelector.OwnsGaze` is set, the handler returns. Otherwise it uses the code held for `gazeHoldTime` (1.2 s on the scene; initializer 1.5) or, failing that, the nearest code within `doubleBlinkSnap` (1) box-sizes of `GazePixel`. `ObjectCommandSender.Send` then runs:

| `type` | Effect |
|---|---|
| `udp` | One UTF-8 datagram of `command`, to `host:port` or to `255.255.255.255` when `host` is empty. A background receive waits 1 s. |
| `camera` | `CameraMenu.Open(command)` with `command` as the camera id. |
| `iot` | `IotMenu.OpenDevice(command)`. A pending device opens the approval view. A missing menu returns `IoT menüsü yok`. |

An unknown code toasts `Kayıtlı komut yok: … (vr_command.json → objects)`. Toasts stay `notificationTime` seconds (2.5).

## Vehicle link

`VehicleLink` sends a GCS heartbeat once a second (`MAV_TYPE_GCS`, which is 6 in `Mavlink.cs`). After the link is connected, and again every 15 s, it requests `REQUEST_DATA_STREAM` at `TelemetryRateHz` (4) and `MAV_CMD_SET_MESSAGE_INTERVAL` for `GLOBAL_POSITION_INT`, `SYS_STATUS`, `GPS_RAW_INT`, `VFR_HUD`, `ATTITUDE`, and `EXTENDED_SYS_STATE`.

Incoming heartbeats with type GCS are ignored. After any heartbeat has been seen, a heartbeat with `CompId != 1` from the same system id is ignored. `Connected` means a non-GCS heartbeat arrived within `HeartbeatTimeout` (3 s).

Telemetry (`Tab`) shows link state, mode name from `ArduCopterModes`, arm flag, landed name (`1` yerde, `2` havada, `3` kalkıyor, `4` iniyor, otherwise `?`), relative altitude, lat/lon, heading, ground speed, GPS fix and satellite count, and battery voltage. The no-heartbeat text mentions `sitl\start_sitl.cmd`, which is not a file in this repo.

Gaze commands, the Editor keyboard, and intent UDP all go through `VehicleLinkBehaviour.Submit`. If the link object exists but `Connected` is false, the command is rejected with `araçtan kalp atışı yok`.

| Word | What the executor does | Alias |
|---|---|---|
| `takeoff` | GUIDED, then arm, then `MAV_CMD_NAV_TAKEOFF` at `takeoffAlt` | `grasp` |
| `land` | Custom mode 9 (`LAND` in the ArduCopter table) | `release` |
| `hover` | Velocity 0,0,0,0 | `stop` |
| `rtl` | Custom mode 6 (`RTL`) | |
| `arm` | `SetMode("GUIDED")` and `Arm(true)` | |
| `disarm` | `Arm(false)` | |
| `forward` `back` `left` `right` `up` `down` | Body velocity for `moveTime` seconds | |
| `yaw_left` `yaw_right` | Yaw rate for `moveTime` seconds | |

`IntentArbiter.Submit`:

| Check | Result |
|---|---|
| Word not in the table | `bilinmeyen komut` |
| `now - tSource > MaxAge` (1 s) | `bayat` |
| Less than `MinInterval` (0.3 s) since the last accept | `önceki komuta çok yakın` |
| Takeoff while `Airborne` | `zaten havada` |
| Motion or land while not airborne | `havada değil` |
| Disarm while airborne | `havadayken disarm reddedildi (önce iniş)` |

`VehicleLinkBehaviour.Submit` passes the current clock as both `tSource` and `now`, so the age check does not reject commands that enter through `Submit`. `UdpIntentSource` stores `ReceivedAt` on each datagram and the behaviour does not pass that timestamp in. A datagram is either a bare word or a JSON object; the parser reads `"command"` and optional `"source"` with regular expressions, not a full JSON library.

`Airborne` is set true on an accepted takeoff and false on an accepted land. `VehicleState` does not overwrite it for `Settle` seconds (3) after the last accept. After that, landed state `1` means on the ground and states `2`–`4` mean airborne. Any other landed state uses the arm flag.

`VehicleLinkBehaviour` calls `LinkSeen` only while `Link.Connected` is true. `Connected` stays true for `HeartbeatTimeout` (3 s) after the last non-GCS heartbeat, and those frames keep refreshing `lastLink`. `CheckLinkLost` then waits until `now - lastLink > LinkTimeout` (1 s). Hover is requested about 4 s after that last heartbeat: 3 s while the link still counts as connected, then 1 s. It runs only when the vehicle is airborne and a link has been seen. The message is `bağlantı koptu: havada dur istendi`.

Takeoff in `IntentExecutor`: wait until the mode name is `GUIDED` (`ModeTimeout` 5 s, `SetMode` retried once a second), then arm (`ArmTimeout` 120 s, retried every 2 s), then `Takeoff(takeoffAlt)`. It finishes when relative altitude exceeds 90% of that target, cancels if the vehicle disarms, and stops the phase if the altitude is still short after 30 s. While a motion intent is active, velocity is resent every 0.1 s; when `moveTime` ends it sends zeros. `Velocity` is `SET_POSITION_TARGET_LOCAL_NED` with arguments `(forward, right, down, yawRate)`. The up intent passes `-speed` as down; down passes `+speed`.

## IoT hub

`IotHub` listens on `iot.port`. A datagram is UTF-8 `VRC1 <hex hmac>\n<json>`. The HMAC is HMAC-SHA256 of the JSON bytes with `sharedKey`, lowercase hex. Signature `-` means unsigned. With `requireKey`, unsigned frames and bad signatures are dropped (`UnframeResult.Unsigned` / `BadSignature`) and a warning is logged. `BadFormat` is ignored quietly.

The message kind is the JSON string `t`, not a field named `type`. Values on `IotProtocol`:

| `t` | Hub behaviour |
|---|---|
| `discover` | Replies `t=hub`, `name` = `hubName`, `port` = the bound port |
| `register` | Stores the device. See fields below |
| `hb` | Refreshes last-seen. Unknown ids get `t=unknown`. Accepted devices get `t=hb_ack` |
| `state` | Merges `state` when the device is accepted |
| `ack` | Completes a command. Reads `ref`, `ok`, optional `msg` and `state` |
| `bye` | Marks the device offline immediately |
| `hub`, `cmd`, `reg_ack`, `hb_ack`, `unknown` | Ignored (those are replies the hub sends, not requests it handles) |

`register` fields read by `OnRegister`:

| JSON field | Stored as |
|---|---|
| `id` | Device id. Empty or longer than 64 characters is rejected with `reg_ack` status `error` |
| `name` | Display name. Defaults to `id` |
| `type` | Device type string |
| `fw` | Firmware string (`IotDevice.Firmware`) |
| `qr` | QR payload. An accepted device with this set is found before `objects` in `vr_command.json` |
| `hb` | Heartbeat period in milliseconds. Default 2000. Clamped to 100–60000 |
| `state` | Object merged into the device state |
| `commands` | Array of command objects |

A command object (`IotCommandSpec.FromJson`) needs `id`. `label` defaults to `id`. `type` is `button` (the default), `toggle`, `slider`, or `enum`. A slider needs `max > min`; `min` defaults to 0, `max` to 100, `step` to 1. An enum needs a non-empty `options` array. `unit` is optional. A bad command rejects the whole registration with `şema hatası`.

If the id is already in `iot_devices.json`, that approval is reused. Otherwise `autoAccept` false stores `Pending` and the HUD shows `Yeni cihaz`. **Kabul et** calls `Accept`, **Reddet** calls `Reject`, and both write the file. The approval page lists command labels and the sender address.

The device page shows at most 7 commands, then toasts `ilk 7 komut gösteriliyor`. Buttons send `t=cmd` with `ref` and `cmd`. Toggles, sliders, and enums also send `value`. A toggle sends the opposite of the current bool. A slider has **−** and **+** buttons that step by `step`, clamped to `min`/`max`. An enum button cycles `options`. Offline devices are not given a successful send (`çevrimdışı`). The hub retries every `RetryMs` (300) up to `MaxAttempts` (4), then reports `cevap yok (zaman aşımı)`.

`MdnsResponder` joins `224.0.0.251:5353`. It answers a query whose name is `<hubName>.local` and whose type is 1 (A) or 255 (ANY), with one A record. The status string is included in the log line when the hub starts (`UDP <port>, mDNS: …`).

A device is marked offline when silence exceeds `offlineFactor` times its `hb` interval. After `removeAfterSec` the live object is removed. If it was accepted, `Remember` writes the approval file first. A later `register` with the same id reads that approval back.

## Ocular tasks

The three scenes under `Assets/Ocular Detect Test/` do not use the HUD, FFmpeg, MAVLink, or the IoT hub. Each `Task Manager` runs `SRanipal_Eye_Framework` (v2, callback on) and one task script. The script holds the camera at `(0, 0, -4)`, moves one sphere on the timer in [Getting started](getting-started.md#eye-test-scenes), and appends tab-separated samples to `<TaskName>.txt` while `start_printing` is true. `StartDataRecord` runs at 3 s and `StopDataRecord` at 18 s. The scene value of `VergenceTask.z_amplitude` is 7. At the end of the timeline the task exits Play mode, or quits a built player.

The task log does not include head pose. `FaceTracking`'s log does. Column names are the header literals in each `Data_txt` method.
