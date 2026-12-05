# Systems

Play mode on `MainScene` is one loop: SRanipal updates eye openness and gaze, `BlinkDetector` classifies blinks, `GazeSelector` and `QrGazeSender` turn a double blink into a HUD click or a QR action, and the camera, vehicle, and IoT menus are head-locked buttons built by `HeadHud`.

## Eye tracking

`FaceTracking` on the **Face Tracking** object calls into `ViveSR.anipal.Eye` (`SRanipal_Eye_v2`). Each update it stores per-eye validity, openness, pupil data, and gaze origins/directions, plus world-space rays using the `XR Head`, `XR Left Eye`, and `XR Right Eye` transforms. Head position is read from the XR head node (`CommonUsages.devicePosition`). Gaze directions are averaged with a 5-sample queue before the contingency points are computed.

`FollowAtGaze` on the two gaze visualizers copies `FaceTracking.gaze_contingency_L` or `_R`. If the preferred eye's validity mask is below 31 it uses the other eye. Mode `None` does not move the object.

`InputManager` only handles three keys: `S` calls `FaceTracking.StartDataRecord`, `E` calls `StopDataRecord`, `C` calls `EyesCalibration`. The log format is a tab-separated row of the fields listed in `FaceTracking.Data_txt` (timestamps, validity, openness, pupil, gaze origins and directions, head pose, world gaze, contingency). See [Getting started](getting-started.md) for where those files are written.

## Blinks and HUD selection

`BlinkDetector` (execution order -50) reads `FaceTracking.openness_L` and `openness_R`. Both eyes must pass the closed threshold, then both must pass the open threshold. On open it may raise:

- `DeliberateBlink` for a mid-length closure
- `LongBlink` for a 2–4 s closure
- `DoubleBlink` for two short closures inside `doubleWindow`

`GazeOnCameraFeed` subscribes to `LongBlink` when `toggleWithLongBlink` is set, and returns to the headset camera.

`GazeSelector` (order 105) raycasts against `GazeButton` colliders, out to `maxDistance` (2.5 m). The ray comes from `GazeOnCameraFeed` when `GazeRayValid` is true. The button must be looked at for `dwellBeforeBlink` seconds. After the ray leaves, the button stays eligible for `rememberAfterLeave` seconds, which covers the blink itself. A second selection inside `cooldown` (0.8 s) is ignored. While a button is the current target, `GazeSelector.OwnsGaze` is true and `QrGazeSender` ignores the double blink so the HUD wins.

`GazeButton` draws a dark quad, a yellow edge while dwell is filling, and a green edge when dwell is complete. `HeadHud` keeps the button root on the average pose of the enabled game cameras that do not render to a texture. Buttons are created in code:

- **Kameralar** (`CameraMenu`) opens passthrough plus one row per `cameras` entry.
- **Drone** (`DroneMenu`) opens the 14 vehicle intents in a 3-column grid.
- **IoT** (`IotMenu`) lists pending and known devices.

## Cameras and the view

`GazeOnCameraFeed` (order 100) has two picture sources.

**Headset.** `FeedSource.SteamVR` starts `SteamVrTrackedCamera`, which uses OpenVR's tracked camera. `undistorted` defaults to true. At subsystem registration `ShutdownLeftoverOpenVR` calls `OpenVR.Shutdown()`. A missing `openvr_api` DLL is ignored; any other failure is logged as `Eski OpenVR bağlantısı kapatılamadı`. `FeedSource.WebCam` uses a `WebCamTexture` whose device name contains `deviceNameContains` (`Vive` by default). Frame layout is `Auto` unless set to `Mono`, `SideBySide`, or `TopBottom`. Stereo frames are cropped to one eye. SteamVR frames can be cropped further (`cropTop` / `cropBottom` 0.15, `cropLeft` / `cropRight` 0.08).

**Network.** `CameraMenu.Open` builds an `FfmpegVideoSource`, starts a process, and calls `ShowRemote(source, hfov, name)`. FFmpeg is launched with low-delay flags and writes raw RGBA to stdout (`-pix_fmt rgba -f rawvideo -fps_mode passthrough pipe:1`). Width and height are parsed from the stderr `Video:` line. `CameraMenu` warns when no new frame has arrived for `staleAfter` seconds (2). Returning to passthrough stops that process. `V`, `H`, the controller trigger, a trackpad click without grip, and a long blink all request that return. Trigger and pad also fall back to OpenVR button reads when Unity's XR input reports no controllers.

The remote picture is a head-locked panel (`followHead`, `distance` 3 m). `matchCameraFov` sizes it from the feed's horizontal field of view (`cameraHorizontalFov` for the headset camera, the entry's `hfov` for a network camera). `I` toggles `immersive`: the surroundings are black and the panel matches the camera field of view. `F` toggles `fisheye`, which is only for the SteamVR source: `FisheyeLens` maps the raw frame onto a dome (`fisheyeRadius` 8 m, `fisheyeMaxAngle` 95°, fallback FOV 150° when SteamVR does not provide lens parameters).

While the eyes are closing, `holdGazeDuringBlink` freezes the gaze point at the last clean sample (`preCloseLookback` 0.1 s) so the tracker does not jump to the screen center. `compensateHeadRotation` moves that frozen point with the head.

## QR codes

`QrGazeSender` (order 110) scans the current feed every `scanInterval` seconds (0.2). The default engine is WeChat (`WeChatQr` plus OpenCvSharp). `Init` loads `detect.prototxt`, `detect.caffemodel`, `sr.prototxt`, and `sr.caffemodel` from `Assets/StreamingAssets/wechat_qrcode/`. Missing models still construct a detector and log that reading will be weaker. If OpenCvSharp fails to load, or `OPENCVSHARP` is not defined, the engine switches to ZXing (`zxing.unity.dll`, QR only, `TryHarder`). Standalone builds define `OPENCVSHARP` in Player Settings.

A second crop around the gaze point (`zoomCropSize` 220, `zoomFactor` 3) is scanned for small codes. Tracks survive `forgetAfter` seconds (1.5) when a frame misses the code. The code under the gaze gets a yellow marker; every code can get a cyan outline.

On `DoubleBlink`, if the HUD does not own the gaze, the sender looks up the code held through the blink (`gazeHoldTime` 1.5 s) or the nearest code within `doubleBlinkSnap` box-sizes of the gaze pixel. `ObjectCommandSender.Send` then runs the action:

| `type` | Effect |
|---|---|
| `udp` | One datagram with `command` as UTF-8, to `host:port` or to the broadcast address when `host` is empty. A background receive waits 1 s for a reply. |
| `camera` | `CameraMenu.Open(command)` where `command` is a camera id. |
| `iot` | `IotMenu.OpenDevice(command)`. Pending devices open the approval view. |

An unknown code shows `Kayıtlı komut yok` and names `vr_command.json → objects`.

## Vehicle link

`VehicleLinkBehaviour` starts a `VehicleLink` on the configured address unless `vehicle.enabled` is false. The link sends a GCS heartbeat once a second. After a vehicle heartbeat, and again every 15 s, it requests streams at `TelemetryRateHz` (4 Hz): `GLOBAL_POSITION_INT`, `SYS_STATUS`, `GPS_RAW_INT`, `VFR_HUD`, `ATTITUDE`, and `EXTENDED_SYS_STATE`. Heartbeats whose type is a GCS, and extra component heartbeats after the first autopilot heartbeat, are ignored. `Connected` means a non-GCS heartbeat arrived within `HeartbeatTimeout` (3 s).

`DroneMenu` telemetry (`Tab`) shows link state, mode, arm flag, landed state, relative altitude, lat/lon, heading, ground speed, GPS fix and satellite count, and battery voltage. Mode names are the ArduCopter custom-mode table in `ArduCopterModes`.

Commands from the gaze menu, from the Editor keyboard, and from the intent UDP port all go through `VehicleLinkBehaviour.Submit`. That method rejects the command when the link exists but is not connected. Accepted words are:

| Word | Intent | Also accepted |
|---|---|---|
| `takeoff` | Takeoff, then GUIDED and arm | `grasp` |
| `land` | LAND mode | `release` |
| `hover` | Zero velocity | `stop` |
| `rtl` | RTL mode | |
| `arm` / `disarm` | Arm or disarm; arm also sets GUIDED | |
| `forward` `back` `left` `right` `up` `down` | Body velocity for `moveTime` seconds | |
| `yaw_left` `yaw_right` | Yaw rate for `moveTime` seconds | |

`IntentArbiter` then applies:

| Check | Result |
|---|---|
| Unknown word | Rejected |
| `now - tSource > MaxAge` (1 s) | Rejected as stale |
| Less than `MinInterval` (0.3 s) since the last accept | Rejected |
| Takeoff while `Airborne` | Rejected |
| Motion or land while not airborne | Rejected (`havada değil`) |
| Disarm while airborne | Rejected |

`VehicleLinkBehaviour.Submit` passes the current clock as both `tSource` and `now`, so the age check does not reject commands that enter through `Submit`. The UDP listener records `ReceivedAt` on each datagram and does not pass that timestamp into the arbiter. A datagram is either a bare word or a JSON object with a `"command"` string and an optional `"source"` string.

`Airborne` is set true on an accepted takeoff and false on an accepted land. `VehicleState` will not overwrite it for `Settle` seconds (3) after the last accept. After that, landed state `1` means on the ground and states `2`–`4` mean airborne; any other landed state falls back to the arm flag.

If the link has been seen, the vehicle is airborne, and no heartbeat arrives for `LinkTimeout` (1 s), the behaviour asks the executor to hover.

`IntentExecutor` takeoff waits until the mode is GUIDED (`ModeTimeout` 5 s, retrying `SetMode` once a second), then arms (`ArmTimeout` 120 s, retrying every 2 s), then sends a takeoff to `takeoffAlt`. It finishes when relative altitude exceeds 90% of that target, cancels if the vehicle disarms, and gives up if the altitude is still short after 30 s. Motion intents resend velocity every 0.1 s until `moveTime` elapses, then send zero velocity. Land, RTL, hover, arm, and disarm are single MAVLink commands. `Velocity` is `SET_POSITION_TARGET_LOCAL_NED` with arguments `(forward, right, down, yawRate)`; the up intent passes a negative down component.

## IoT hub

`IotHub` listens on `iot.port`. Each datagram is `VRC1 <hex hmac>\n<json>`. The HMAC is HMAC-SHA256 of the JSON body with `sharedKey`, written as lowercase hex. A signature of `-` means unsigned. With `requireKey` true, unsigned frames and bad signatures are dropped (`UnframeResult.Unsigned` / `BadSignature`).

Message `type` values defined on `IotProtocol` are `discover`, `hub`, `register`, `reg_ack`, `hb`, `hb_ack`, `unknown`, `cmd`, `ack`, `state`, and `bye`. A device's `register` payload supplies id, name, type, firmware, an optional `qr` string, a heartbeat period, and a `commands` array. Command types are `button`, `toggle`, `slider` (`min`, `max`, `step`), and `enum` (`options`). A slider with `max <= min`, an enum with no options, or a missing command id is rejected.

When `autoAccept` is false the device is stored as `Pending` and the HUD shows `Yeni cihaz`. **Kabul et** calls `IotHub.Accept`; **Reddet** calls `Reject`. Decisions are written to `devicesFile`. An accepted device can be opened from the list or by a QR whose text equals the device's `qr` field (that match wins over `objects`). The device panel builds one control per command and shows at most 7 commands. Outgoing commands use type `cmd`. The hub retries (`RetryMs` 300, `MaxAttempts` 4).

`MdnsResponder` joins `224.0.0.251:5353` and answers A queries for `<hubName>.local` with the machine's IPv4 addresses. The status string is shown on the hub after `Start`.

A device is marked offline when silence exceeds `offlineFactor` times its heartbeat interval (default heartbeat 2000 ms). After `removeAfterSec` of silence it leaves the live list; the approval record remains in the devices file.

## Ocular tasks

The three scenes under `Assets/Ocular Detect Test/` do not use `MainScene`'s HUD, cameras, or links. Each task script registers the same SRanipal v2 callback, holds its camera still, moves one sphere on a timer, and appends tab-separated eye samples while `start_printing` is true. They stop recording and leave Play mode at the end of the timeline. Columns are the header in each script's `Data_txt`: time, eye timestamp, frame, validity, openness, pupil diameter and position, and per-eye plus combined gaze origin and direction. Details and timings are in [Getting started](getting-started.md#eye-test-scenes).
