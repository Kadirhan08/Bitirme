using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading;
using ImGuiNET;
using SDL;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Platform;
using VrCommand.Desktop.Qr;
using VrCommand.Desktop.Scene;
using VrCommand.Desktop.Services;
using VrCommand.Desktop.Ui;
using VrCommand.Desktop.Util;
using VrCommand.Desktop.Video;
using static SDL.SDL3;

namespace VrCommand.Desktop
{
    /// <summary>
    /// Main loop. Renders only when something changed (input, a new video frame, a QR result, telemetry tick),
    /// otherwise sleeps in SDL_WaitEventTimeout — on a weak machine the CPU goes to video decode and QR scanning.
    /// </summary>
    public sealed unsafe class App : IDisposable
    {
        readonly Options opt;
        SDL_Window* window;
        SDL_Renderer* renderer;
        ImGuiSdl ui;
        VideoView video;
        readonly World3D world = new World3D();
        Renderer3D r3d;
        bool immersive = true;       // Unity GazeOnCameraFeed.immersive: black around the camera panel (I toggles)
        bool looking;                // right mouse button held: mouse look (turning the "head")
        double lastLoop;
        /// <summary>The picture the QR scanner reads and the gaze lands on: the passthrough room, or the camera panel.</summary>
        IPictureView Picture => cams.ShowingRoom ? world : video;

        // Passthrough room scanning: the rendered room is read back and scanned like a camera frame.
        byte[] roomLuma;
        // The room changes only when the view does (head pose, viewport, devices), so it is scanned once per view.
        // roomScanView/GazeCell: what the newest scan attempt was of. roomScanStamp: that scan (NaN if it failed).
        // roomViewScanStamp: the first scan of that view; until it is back, the tracked boxes belong to an older
        // view (the head moved) and are not used (+inf after a failure: stale until a scan succeeds).
        (Vector3, float, float, float, float, float, float, int) roomScanView;
        int roomScanGazeCell = -1;
        double roomScanStamp = double.NaN, roomViewScanStamp = double.NaN;
        double roomRetryAt = double.PositiveInfinity;   // a failed scan is tried again a second later
        bool roomStale;
        bool roomScanRequested;

        // Blinks. A press of the left button (or B) is the eyes closing, the release is them reopening; Unity's
        // BlinkDetector also fires on reopening. Short press = double blink; 1.5–2.5 s = long blink (MainScene
        // longMin/longMax), which closes a camera like GazeOnCameraFeed.toggleWithLongBlink. A real double blink
        // cannot repeat within about half a second, so neither can a click (a double-click must not toggle twice).
        const double LongBlinkMin = 1.5, LongBlinkMax = 2.5, DoubleBlinkCooldown = 0.5, FlashTime = 0.5;
        double eyesClosedAt = double.NaN, lastDoubleBlink = double.NegativeInfinity;
        int actionsSent;
        readonly System.Collections.Generic.HashSet<string> seenQrs = new System.Collections.Generic.HashSet<string>(), nowQrs = new System.Collections.Generic.HashSet<string>();
        FfmpegVideoSource lastSource;
        double modeSince = double.NegativeInfinity;   // scans older than this belong to the previous picture
        readonly System.Collections.Generic.List<(string, string)> roomQrs = new System.Collections.Generic.List<(string, string)>();

        readonly CameraService cams = new CameraService();
        readonly DroneService drone = new DroneService();
        readonly IotService iot = new IotService();
        readonly QrScanner scanner = new QrScanner();
        readonly QrTracker tracker = new QrTracker();
        ObjectActions actions;

        readonly CameraPanel cameraPanel = new CameraPanel();
        readonly DronePanel dronePanel = new DronePanel();
        IotPanel iotPanel;
        readonly LogPanel logPanel = new LogPanel();
        bool showPerf = true;

        uint wakeEventType;
        int wakePending;
        bool running = true;
        int busyFrames = 2;
        double lastRender = double.NegativeInfinity, flashUntil;
        Vector2 mouse;              // render pixels
        bool mouseInWindow;
        Vector2? gazePx;            // image pixels
        double lastScanStamp = double.NegativeInfinity;
        string lastGazed;
        string pendingScreenshot;

        // Stats (also printed by --smoke)
        long framesRendered;
        double renderCpuMs, statsT0;
        long statFrames, statVideo0;
        string perfText = "";
        public string LastSelectedQr { get; private set; }
        public string LastActionInfo { get; private set; }

        public App(Options opt) { this.opt = opt; }

        // ---------------------------------------------------------------- setup

        void Init()
        {
            if (!string.IsNullOrEmpty(opt.VideoDriver)) SDL_SetHint("SDL_VIDEO_DRIVER", opt.VideoDriver);
            if (!string.IsNullOrEmpty(opt.RenderDriver)) SDL_SetHint("SDL_RENDER_DRIVER", opt.RenderDriver);
            if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO | SDL_InitFlags.SDL_INIT_EVENTS))
                throw new InvalidOperationException("SDL başlatılamadı: " + SDL_GetError());

            var flags = SDL_WindowFlags.SDL_WINDOW_RESIZABLE;
            if (opt.Fullscreen) flags |= SDL_WindowFlags.SDL_WINDOW_FULLSCREEN;
            window = SDL_CreateWindow("VR Command (masaüstü)", opt.Width, opt.Height, flags);
            if (window == null) throw new InvalidOperationException("pencere açılamadı: " + SDL_GetError());
            renderer = SDL_CreateRenderer(window, (byte*)null);
            if (renderer == null) throw new InvalidOperationException("renderer oluşturulamadı: " + SDL_GetError());
            if (!opt.NoVsync) SDL_SetRenderVSync(renderer, 1);
            SDL_StartTextInput(window);
            wakeEventType = SDL_RegisterEvents(1);
            Log.Info($"[SDL] video: {SDL_GetCurrentVideoDriver()}, renderer: {SDL_GetRendererName(renderer)}, vsync: {!opt.NoVsync}");

            immersive = !opt.NoImmersive;
            ui = new ImGuiSdl(window, renderer, opt.FontPath, opt.FontSize, opt.UiScale);
            Log.Info("[UI] yazı tipi: " + ui.FontSource);
            video = new VideoView(renderer);
            r3d = new Renderer3D(renderer);

            var cfg = AppConfig.Data;
            iotPanel = new IotPanel(iot);
            drone.Message += (m, warn) => Toasts.Show(m, warn ? Colors.Orange : Colors.Cyan);
            iot.Message += (m, warn) => Toasts.Show(m, warn ? Colors.Yellow : Colors.Cyan);
            cams.Message += (m, warn) => Toasts.Show(m, warn ? Colors.Red : Colors.Cyan);
            cams.MaxWidth = opt.VideoMaxWidth;
            cams.FrameArrived = Wake;
            cams.Load(cfg);
            drone.Start(cfg.vehicle, opt.Connection);
            iot.Start(cfg.iot);
            actions = new ObjectActions(
                qr =>
                {
                    var dev = iot.Hub?.FindByQr(qr);
                    return dev == null ? null : new ObjectEntry { qr = qr, name = dev.DisplayName, type = "iot", command = dev.Id };
                },
                id => cams.Open(id),
                id => iotPanel.OpenDevice(id))
            { IotEnabled = () => iot.Hub != null };

            RefreshRoomQrs();
            world.Camera.Reset();   // the start position depends on how many devices are on the table

            if (AppConfig.LoadError != null) Toasts.Show(AppConfig.LoadError, Colors.Yellow, 6);
            if (AppConfig.UnityWarning != null) Toasts.Show(AppConfig.UnityWarning, Colors.Yellow, 10);
            cams.Open(string.IsNullOrEmpty(opt.Camera) ? DemoSources.QrId : opt.Camera);   // default: passthrough room
            statsT0 = AppClock.Now;
        }

        /// <summary>Any thread: wake the render loop (new video frame). Coalesced to one pending event.</summary>
        void Wake()
        {
            if (Interlocked.Exchange(ref wakePending, 1) == 1) return;
            var ev = new SDL_Event();
            ev.type = wakeEventType;
            SDL_PushEvent(&ev);
        }

        // ---------------------------------------------------------------- loop

        public int Run()
        {
            Init();
            // Cap the frame rate whenever the display cannot pace it (no vsync, or the offscreen driver, which has none).
            bool paced = !opt.NoVsync && SDL_GetCurrentVideoDriver() != "offscreen";
            int maxFps = opt.MaxFps > 0 ? opt.MaxFps : (paced && !opt.Smoke ? 0 : 60);
            var frameTimer = Stopwatch.StartNew();
            while (running)
            {
                double now = AppClock.Now;
                bool activity = false;
                bool idle = !opt.NoIdle && busyFrames <= 0;
                // A toast or the click flash only needs a redraw when it ends, not continuous frames.
                double redrawAt = Math.Min(Toasts.NextExpiry, flashUntil > lastRender ? flashUntil : double.PositiveInfinity);
                int waitMs = (int)Math.Clamp((Math.Min(redrawAt, lastRender + 0.25) - now) * 1000.0, 1, 100);
                SDL_Event e;
                if (idle && SDL_WaitEventTimeout(&e, waitMs)) { Handle(e); activity = true; }
                while (SDL_PollEvent(&e)) { Handle(e); activity = true; }
                Interlocked.Exchange(ref wakePending, 0);

                now = AppClock.Now;
                float dt = (float)Math.Min(0.1, now - lastLoop);
                lastLoop = now;
                // After an idle wait the previous pass can be up to 100 ms old: the first moving frame gets one
                // frame's worth instead, so pressing a key never makes the view jump.
                if (!wasMoving) dt = Math.Min(dt, 1f / 60f);
                wasMoving = MoveCamera(dt);
                if (wasMoving) activity = true;
                if (drone.Update()) activity = true;
                if (iot.Update()) { activity = true; RefreshRoomQrs(); }
                while (actions.Replies.TryDequeue(out var reply)) { Toasts.Show(reply, Colors.Cyan); activity = true; }
                if (!ReferenceEquals(cams.Source, lastSource))   // another camera, or back to the room
                {
                    lastSource = cams.Source;
                    video.Clear(); tracker.Clear();
                    modeSince = now;
                    roomScanView = default; roomScanGazeCell = -1;
                    roomScanStamp = roomViewScanStamp = double.NaN; roomRetryAt = double.PositiveInfinity;
                    activity = true;
                }
                if (video.Update(cams.Source)) activity = true;

                UpdateGaze();
                bool room = cams.ShowingRoom;
                scanner.TileEvery = room ? 1 : 3;
                double failed = scanner.LastFailedStamp;
                if (room)
                {
                    var view = RoomViewKey();
                    if (now >= roomRetryAt) { roomRetryAt = double.PositiveInfinity; roomScanView = default; }
                    if (failed == roomScanStamp)   // the scan of this view threw: no result, try again in a second
                    {
                        if (roomViewScanStamp == roomScanStamp) roomViewScanStamp = double.PositiveInfinity;
                        roomScanStamp = double.NaN;
                        roomRetryAt = now + 1.0;
                    }
                    // The view has not changed since a scan that came back: its codes are still exactly there.
                    if (view == roomScanView && scanner.LastStamp == roomScanStamp) tracker.KeepAlive(now);
                    int cell = RoomGazeCell();
                    roomScanRequested = scanner.Ready(now) && (view != roomScanView || (cell >= 0 && cell != roomScanGazeCell));
                    roomStale = view != roomScanView || !(scanner.LastStamp >= roomViewScanStamp);
                }
                else { scanner.Update(now, video.Frame, gazePx); roomStale = false; }
                double stamp = scanner.LastStamp;
                if (stamp != lastScanStamp) { lastScanStamp = stamp; activity = true; }
                tracker.ReplaceOnScan = room;   // a room scan is exact: what it did not find is not in view
                // While the room picture is out of date the boxes are in the wrong place: no new gaze match (a held
                // QR stays selectable, as during a blink). A failed scan delivers nothing.
                var hits = stamp >= modeSince && stamp != failed ? scanner.LastHits : null;
                tracker.Update(now, hits, stamp, roomStale ? null : gazePx);
                if (tracker.Gazed != lastGazed) { lastGazed = tracker.Gazed; activity = true; }
                if (AnnounceNewQrs()) activity = true;

                if (activity) busyFrames = 3;   // ImGui needs a couple of frames to settle hover/animation state
                bool tick = now - lastRender > 0.25;   // telemetry / status text refresh while idle
                bool due = redrawAt > lastRender && redrawAt <= now;   // a toast expired / the flash ended
                if (busyFrames > 0 || !idle || tick || due || roomScanRequested)
                {
                    if (maxFps > 0)
                    {
                        double minFrame = 1.0 / maxFps, elapsed = frameTimer.Elapsed.TotalSeconds;
                        if (elapsed < minFrame) Thread.Sleep(TimeSpan.FromSeconds(minFrame - elapsed));
                        frameTimer.Restart();
                    }
                    RenderFrame();
                    busyFrames--;
                }
                if (opt.Smoke) SmokeStep();
                else if (opt.ExitAfter > 0 && now > opt.ExitAfter && !exitRequested)
                {
                    exitRequested = true;
                    if (!string.IsNullOrEmpty(opt.Screenshot)) pendingScreenshot = opt.Screenshot;
                    busyFrames = 2;
                }
                else if (exitRequested && pendingScreenshot == null) { PrintStats("RUN"); running = false; }
            }
            return smokeExit;
        }

        bool exitRequested;
        bool wasMoving;

        /// <summary>Walk/turn/look from the keys held right now (W A S D, Q E, R F, Shift). True if the view moved.</summary>
        bool MoveCamera(float dt)
        {
            var io = ImGui.GetIO();
            if (io.WantCaptureKeyboard || io.WantTextInput) return false;
            var keys = SDL_GetKeyboardState(null);
            if (keys == null) return false;
            float K(SDL_Scancode sc) => keys[(int)sc] ? 1f : 0f;
            bool ctrl = keys[(int)SDL_Scancode.SDL_SCANCODE_LCTRL] || keys[(int)SDL_Scancode.SDL_SCANCODE_RCTRL];
            if (ctrl) return false;   // Ctrl+Q quits; do not walk while holding Ctrl
            bool run = keys[(int)SDL_Scancode.SDL_SCANCODE_LSHIFT] || keys[(int)SDL_Scancode.SDL_SCANCODE_RSHIFT];
            return world.Camera.Move(dt,
                K(SDL_Scancode.SDL_SCANCODE_W) - K(SDL_Scancode.SDL_SCANCODE_S),
                K(SDL_Scancode.SDL_SCANCODE_D) - K(SDL_Scancode.SDL_SCANCODE_A),
                K(SDL_Scancode.SDL_SCANCODE_Q) - K(SDL_Scancode.SDL_SCANCODE_E),
                K(SDL_Scancode.SDL_SCANCODE_R) - K(SDL_Scancode.SDL_SCANCODE_F),
                run);
        }

        /// <summary>
        /// The area (96 px cells) the gaze is in while it is not on a code the scanner found, else -1. Moving the
        /// gaze to a new area rescans the same view, because the scanner's zoom-around-gaze pass can read a code
        /// too small for the full-frame pass (a device far away). Uses the scanner's latest result directly, so a
        /// result that has just arrived counts (no second, identical scan after the head stops).
        /// </summary>
        int RoomGazeCell()
        {
            if (!gazePx.HasValue) return -1;
            var g = gazePx.Value;
            if (scanner.LastStamp >= modeSince)
                foreach (var q in scanner.LastHits)
                {
                    float pad = q.Size * tracker.BoxMargin;
                    if (g.X >= q.Min.X - pad && g.X <= q.Max.X + pad && g.Y >= q.Min.Y - pad && g.Y <= q.Max.Y + pad) return -1;
                }
            return (int)(g.X / 96) * 4096 + (int)(g.Y / 96);
        }

        /// <summary>What the room picture depends on: head pose, viewport, devices.</summary>
        (Vector3, float, float, float, float, float, float, int) RoomViewKey()
        {
            var c = world.Camera; var vp = world.Viewport;
            return (c.Position, c.Yaw, c.Pitch, vp.X, vp.Y, vp.W, vp.H, world.Version);
        }

        /// <summary>One device per QR code in the room: config objects, approved IoT devices' QR codes, one unregistered sample.</summary>
        void RefreshRoomQrs()
        {
            roomQrs.Clear();
            void Add(string qr, string label)
            {
                if (string.IsNullOrWhiteSpace(qr)) return;
                foreach (var x in roomQrs) if (x.Item1 == qr) return;
                roomQrs.Add((qr, label));
            }
            foreach (var o in AppConfig.Data.objects) Add(o.qr, o.DisplayName);
            if (iot.Hub != null) foreach (var d in iot.Hub.GetDevices()) Add(d.Qr, d.DisplayName);
            Add(DemoSources.UnregisteredQr, "");
            int before = world.Version;
            world.SetQrCodes(roomQrs);   // moves the viewer to the new start position if they had not moved yet
            if (world.Version != before && before != 0 && !world.Camera.AtHome)
                Toasts.Show("Masadaki cihazlar değişti · C: başa dön (hepsini görmek için)", Colors.Cyan);
        }

        /// <summary>Reads the freshly drawn room back (before the UI is drawn over it) and starts a QR scan of it.</summary>
        void ScanRoom()
        {
            var view = RoomViewKey();
            int cell = RoomGazeCell();
            var vp = world.Viewport;
            var rect = new SDL_Rect { x = (int)vp.X, y = (int)vp.Y, w = (int)vp.W, h = (int)vp.H };
            var surf = SDL_RenderReadPixels(renderer, &rect);
            var rgb = surf == null ? null : SDL_ConvertSurface(surf, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888);
            if (surf != null) SDL_DestroySurface(surf);
            if (rgb == null)
            {
                // Not every frame: again a second later (or when the view changes). Until a scan succeeds the
                // old boxes are stale and, with no KeepAlive, expire.
                Log.Warn("[QR] oda görüntüsü okunamadı: " + SDL_GetError());
                if (view != roomScanView) roomViewScanStamp = double.PositiveInfinity;
                roomScanView = view; roomScanGazeCell = cell;
                roomScanStamp = double.NaN;
                roomRetryAt = AppClock.Now + 1.0;
                return;
            }
            int w = rgb->w, h = rgb->h, pitch = rgb->pitch;
            if (roomLuma == null || roomLuma.Length < w * h) roomLuma = new byte[w * h];
            byte* pixels = (byte*)rgb->pixels;
            for (int y = 0; y < h; y++)
            {
                uint* row = (uint*)(pixels + y * pitch);
                int o = y * w;
                for (int x = 0; x < w; x++)
                {
                    uint v = row[x];
                    roomLuma[o + x] = (byte)((((v >> 16) & 255) * 77 + ((v >> 8) & 255) * 150 + (v & 255) * 29) >> 8);
                }
            }
            SDL_DestroySurface(rgb);
            double stamp = scanner.Submit(roomLuma, w, h, AppClock.Now, gazePx);
            if (view != roomScanView || !double.IsFinite(roomViewScanStamp)) roomViewScanStamp = stamp;
            roomScanView = view; roomScanGazeCell = cell;
            roomScanStamp = stamp;
        }

        /// <summary>
        /// Width of the head-locked camera panel: as wide as the camera's own field of view (Unity matchCameraFov),
        /// so things look their real size. It depends only on the viewport height, like the headset's view.
        /// </summary>
        float PanelWidth(Viewport vp) => world.Camera.PanelWidth(cams.Active.hfov, vp.H);

        void Handle(in SDL_Event e)
        {
            var io = ImGui.GetIO();
            bool uiMouse = io.WantCaptureMouse, uiKeys = io.WantCaptureKeyboard || io.WantTextInput;
            ui.ProcessEvent(e);
            switch ((SDL_EventType)e.type)
            {
                case SDL_EventType.SDL_EVENT_QUIT:
                    running = false;
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                    mouse = new Vector2(e.motion.x, e.motion.y) * ui.PixelScale;
                    mouseInWindow = true;
                    if (looking) { world.Camera.Look(e.motion.xrel, e.motion.yrel); busyFrames = 3; }
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE:
                    mouseInWindow = false;
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                    mouse = new Vector2(e.button.x, e.button.y) * ui.PixelScale;
                    mouseInWindow = true;
                    if (e.button.button == 1 && !uiMouse) EyesClosed();
                    if (e.button.button == 3 && !uiMouse) looking = true;
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                    if (e.button.button == 1) EyesReopened();
                    if (e.button.button == 3) looking = false;
                    break;
                case SDL_EventType.SDL_EVENT_KEY_DOWN:
                    if (!e.key.repeat && !uiKeys) Shortcut(e.key.scancode, e.key.mod);
                    break;
                case SDL_EventType.SDL_EVENT_KEY_UP:
                    if (e.key.scancode == SDL_Scancode.SDL_SCANCODE_B) EyesReopened();
                    break;
            }
        }

        void Shortcut(SDL_Scancode sc, SDL_Keymod mod)
        {
            bool ctrl = (mod & SDL_Keymod.SDL_KMOD_CTRL) != 0;
            switch (sc)
            {
                case SDL_Scancode.SDL_SCANCODE_Q when ctrl: running = false; return;
                case SDL_Scancode.SDL_SCANCODE_TAB: dronePanel.ShowTelemetry = !dronePanel.ShowTelemetry; return;
                case SDL_Scancode.SDL_SCANCODE_V:
                case SDL_Scancode.SDL_SCANCODE_H: cams.Close(); return;      // Unity: back to passthrough
                case SDL_Scancode.SDL_SCANCODE_B: EyesClosed(); return;       // keyboard "blink" at the cursor (on release)
                case SDL_Scancode.SDL_SCANCODE_F11: ToggleFullscreen(); return;
                case SDL_Scancode.SDL_SCANCODE_F12: pendingScreenshot = $"vrcommand-{DateTime.Now:yyyyMMdd-HHmmss}.png"; return;
                case SDL_Scancode.SDL_SCANCODE_I: immersive = !immersive; return;   // Unity immersiveKey
                case SDL_Scancode.SDL_SCANCODE_C: world.Camera.Reset(); return;
            }
            if (!dronePanel.KeyboardShortcuts) return;
            string word = sc switch   // same keys as VehicleLinkBehaviour.Keyboard() (which Unity enables only in the Editor)
            {
                SDL_Scancode.SDL_SCANCODE_T => "takeoff",
                SDL_Scancode.SDL_SCANCODE_L => "land",
                SDL_Scancode.SDL_SCANCODE_SPACE => "hover",
                SDL_Scancode.SDL_SCANCODE_UP => "forward",
                SDL_Scancode.SDL_SCANCODE_DOWN => "back",
                SDL_Scancode.SDL_SCANCODE_LEFT => "left",
                SDL_Scancode.SDL_SCANCODE_RIGHT => "right",
                SDL_Scancode.SDL_SCANCODE_PAGEUP => "up",
                SDL_Scancode.SDL_SCANCODE_PAGEDOWN => "down",
                SDL_Scancode.SDL_SCANCODE_Z => "yaw_left",
                SDL_Scancode.SDL_SCANCODE_X => "yaw_right",
                _ => null,
            };
            if (word != null) drone.Submit(word, "klavye");
        }

        void ToggleFullscreen()
        {
            bool fs = (SDL_GetWindowFlags(window) & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0;
            SDL_SetWindowFullscreen(window, !fs);
        }

        void UpdateGaze()
        {
            gazePx = null;
            bool free = mouseInWindow && !ImGui.GetIO().WantCaptureMouse;
            if (free && Picture.WindowToImage(mouse, out var img)) gazePx = img;
        }

        void EyesClosed()
        {
            if (!double.IsNaN(eyesClosedAt)) return;
            UpdateGaze();
            eyesClosedAt = AppClock.Now;
        }

        /// <summary>The eyes reopen after <paramref name="closedFor"/> seconds (default: since the press).</summary>
        void EyesReopened(double closedFor = double.NaN)
        {
            if (double.IsNaN(closedFor))
            {
                if (double.IsNaN(eyesClosedAt)) return;   // the press was on a panel, not on the picture
                closedFor = AppClock.Now - eyesClosedAt;
            }
            eyesClosedAt = double.NaN;
            double now = AppClock.Now;
            if (closedFor >= LongBlinkMin && closedFor <= LongBlinkMax) { LongBlink(); return; }
            if (closedFor > LongBlinkMax) return;          // too long for either (BlinkDetector ignores it too)
            if (now - lastDoubleBlink < DoubleBlinkCooldown) { Log.Info("[QR] çift kırpma çok erken, yok sayıldı"); return; }
            lastDoubleBlink = now;
            UpdateGaze();
            DoubleBlink();
        }

        /// <summary>GazeOnCameraFeed.OnLongBlink: back from a camera to the passthrough (nothing in the passthrough).</summary>
        void LongBlink()
        {
            busyFrames = 3;
            if (cams.ShowingRoom) return;
            Log.Info("[Kamera] uzun kırpma → passthrough");
            cams.Close();
        }

        /// <summary>QrGazeSender: a cyan "QR algılandı" notice whenever a code appears that was not there a moment ago.</summary>
        bool AnnounceNewQrs()
        {
            nowQrs.Clear();
            string fresh = null;
            foreach (var q in tracker.Visible)
            {
                nowQrs.Add(q.Text);
                if (!seenQrs.Contains(q.Text)) fresh = fresh == null ? Short(q.Text) : fresh + ", " + Short(q.Text);
            }
            seenQrs.Clear();
            seenQrs.UnionWith(nowQrs);
            // Unity shows one notification line at a time: codes that appear together share one notice.
            if (fresh != null) Toasts.Show("QR algılandı: " + fresh, Colors.Cyan, 2.5);
            return fresh != null;
        }

        /// <summary>QrGazeSender.OnDoubleBlink: select the gazed (or held, or nearest) QR and run its action.</summary>
        void DoubleBlink()
        {
            double now = AppClock.Now;
            busyFrames = 3;
            // Stale room boxes are not where the codes are now: only a held QR can be selected then.
            string qr = tracker.Select(now, roomStale ? null : gazePx, out bool snapped);
            if (qr == null)
            {
                Log.Info("[QR] çift kırpma (tık) var ama bakılan QR yok");
                Toasts.Show("Bakılan QR yok", Colors.Orange);
                return;
            }
            if (snapped) Log.Info("[QR] bakılan QR bulunamadı, en yakın QR seçildi: " + Short(qr));
            LastSelectedQr = qr;
            var obj = actions.Find(qr);
            if (obj == null)
            {
                LastActionInfo = "kayıtlı komut yok";
                Toasts.Show("Kayıtlı komut yok: " + Short(qr) + "  (vr_command.json → objects)", Colors.Orange);
                Log.Info("[QR] QR için kayıtlı nesne yok: " + qr);
                return;
            }
            flashUntil = now + FlashTime;   // Unity flashes the gaze marker only when the QR has an action
            actionsSent++;
            bool ok = actions.Send(obj, out string info);
            LastActionInfo = info;
            Toasts.Show(info, ok ? Colors.Green : Colors.Red);
            Log.Info("[QR] " + info);
        }

        static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\n", " ").Replace("\r", " ");
            return s.Length > 40 ? s.Substring(0, 37) + "..." : s;
        }

        // ---------------------------------------------------------------- drawing

        void RenderFrame()
        {
            var cpu = Stopwatch.StartNew();
            ui.NewFrame();
            var io = ImGui.GetIO();
            float top = DrawMenuBar();
            var vp = new Viewport(0, top, io.DisplaySize.X, io.DisplaySize.Y - top);
            world.Layout(vp);
            bool room = cams.ShowingRoom;
            if (!room) video.LayoutCentered(new Vector2(vp.X + vp.W * 0.5f, vp.Y + vp.H * 0.5f), PanelWidth(vp));
            DrawOverlay(top);
            cameraPanel.Draw(cams);
            dronePanel.Draw(drone);
            iotPanel.Draw();
            logPanel.Draw();
            dronePanel.DrawTelemetry(drone, top + 8);
            Toasts.Draw(top + 8);
            DrawStatusLine();

            if (!room && immersive) SDL_SetRenderDrawColor(renderer, 0, 0, 0, 255);
            else SDL_SetRenderDrawColor(renderer, 14, 14, 18, 255);
            SDL_RenderClear(renderer);
            if (room) world.Draw(r3d);
            else if (!immersive) world.DrawSkybox(r3d);   // Unity: the scene's skybox around the panel, never the passthrough
            if (room && roomScanRequested) { ScanRoom(); roomScanRequested = false; }
            if (!room)
            {
                // Head-locked camera panel (Unity followHead): always straight ahead, whatever the head does.
                var clip = new SDL_Rect { x = (int)vp.X, y = (int)vp.Y, w = (int)vp.W, h = (int)vp.H };
                SDL_SetRenderClipRect(renderer, &clip);
                video.Draw();
                SDL_SetRenderClipRect(renderer, null);
            }
            ui.Render();
            if (pendingScreenshot != null)
            {
                string path = Path.GetFullPath(pendingScreenshot);
                pendingScreenshot = null;
                if (ImGuiSdl.SaveScreenshot(renderer, path, FfmpegVideoSource.ResolveFfmpeg(AppConfig.Data.ffmpegPath)))
                { Log.Info("[UI] ekran görüntüsü: " + path); Toasts.Show("Ekran görüntüsü: " + path, Colors.Cyan); }
            }
            renderCpuMs += cpu.Elapsed.TotalMilliseconds;
            SDL_RenderPresent(renderer);
            framesRendered++;
            statFrames++;
            lastRender = AppClock.Now;
            UpdatePerf();
        }

        void UpdatePerf()
        {
            double now = AppClock.Now, dt = now - statsT0;
            if (dt < 1.0) return;
            long vframes = cams.Source?.FrameCount ?? 0;
            long dv = Math.Max(0, vframes - statVideo0);
            perfText = $"{statFrames / dt:F0} kare/s · video {dv / dt:F0} kare/s · QR {scanner.AverageScanMs:F0} ms";
            statFrames = 0; statVideo0 = vframes; statsT0 = now;
        }

        float DrawMenuBar()
        {
            float h = 0;
            if (ImGui.BeginMainMenuBar())
            {
                ImGui.MenuItem("Kameralar", "", ref cameraPanel.Open);
                ImGui.MenuItem("Drone", "", ref dronePanel.Open);
                ImGui.MenuItem(iotPanel.MenuLabel + "###iot", "", ref iotPanel.Open);
                ImGui.MenuItem("Günlük", "", ref logPanel.Open);
                if (ImGui.BeginMenu("Görünüm"))
                {
                    ImGui.MenuItem("Sürükleyici (kamera paneli çevresi siyah, kapalıyken gökyüzü)", "I", ref immersive);
                    if (ImGui.MenuItem("Görünümü sıfırla", "C")) world.Camera.Reset();
                    ImGui.MenuItem("Telemetri", "Tab", ref dronePanel.ShowTelemetry);
                    ImGui.MenuItem("Performans", "", ref showPerf);
                    if (ImGui.MenuItem("Tam ekran", "F11")) ToggleFullscreen();
                    if (ImGui.MenuItem("Ekran görüntüsü", "F12")) pendingScreenshot = $"vrcommand-{DateTime.Now:yyyyMMdd-HHmmss}.png";
                    ImGui.Separator();
                    if (ImGui.MenuItem("Çıkış", "Ctrl+Q")) running = false;
                    ImGui.EndMenu();
                }
                string right = (showPerf ? perfText + "   " : "") + cams.Active.DisplayName;
                float w = ImGui.CalcTextSize(right).X;
                ImGui.SameLine(ImGui.GetWindowWidth() - w - ImGui.GetStyle().ItemSpacing.X * 2);
                Txt.Disabled(right);
                h = ImGui.GetWindowSize().Y;
                ImGui.EndMainMenuBar();
            }
            return h;
        }

        void DrawOverlay(float top)
        {
            var dl = ImGui.GetBackgroundDrawList();
            var io = ImGui.GetIO();
            string gazed = tracker.Gazed;
            float thin = Math.Max(1.5f, 2f * ui.PixelScale);
            if (!cams.ShowingRoom && !video.HasFrame)
            {
                string msg = cams.Source.Name + "\n" + cams.Source.Status + "\n(V: passthrough'a dön)";
                var size = ImGui.CalcTextSize(msg);
                dl.AddText((io.DisplaySize - size) * 0.5f + new Vector2(0, top * 0.5f), Colors.U32(Colors.Gray), msg);
            }
            else if (!roomStale)   // stale room boxes would float where the codes were before the head moved
            {
                var vp = world.Viewport;
                dl.PushClipRect(new Vector2(vp.X, vp.Y), new Vector2(vp.X + vp.W, vp.Y + vp.H), true);
                foreach (var q in tracker.Visible)
                {
                    float pad = q.Size * q.EdgePad;
                    Vector2 a = q.Min - new Vector2(pad), b = q.Max + new Vector2(pad);
                    if (!Picture.ImageToWindow(a, out var p0) || !Picture.ImageToWindow(new Vector2(b.X, a.Y), out var p1) ||
                        !Picture.ImageToWindow(b, out var p2) || !Picture.ImageToWindow(new Vector2(a.X, b.Y), out var p3)) continue;
                    bool isGazed = q.Text == gazed;
                    dl.AddQuad(p0, p1, p2, p3, Colors.U32(isGazed ? Colors.Yellow : Colors.Cyan), isGazed ? thin * 2 : thin);
                }
                dl.PopClipRect();
            }
            if (gazePx.HasValue)
            {
                var col = AppClock.Now < flashUntil ? Colors.Green : gazed != null ? Colors.Yellow : Colors.Red;
                float r = 9f * ui.PixelScale;
                dl.AddCircle(mouse, r, Colors.U32(col), 0, thin);
                dl.AddCircleFilled(mouse, 2.5f * ui.PixelScale, Colors.U32(col));
            }
        }

        void DrawStatusLine()
        {
            var vp = ImGui.GetMainViewport();
            string view = cams.Active.DisplayName;
            string gazed = tracker.Gazed;
            string status = view + "  ·  " + (gazed != null
                ? $"Bakılıyor: {Short(gazed)}  (seçmek için sol tık = çift kırpma)"
                : $"Görülen QR: {tracker.Count}   ·   fare = bakış, sol tık = çift kırpma");
            bool stale = cams.Source != null && cams.FrameAge > 1.5 && cams.Source.FrameCount > 0;
            ImGui.SetNextWindowPos(new Vector2(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + vp.WorkSize.Y - 10), ImGuiCond.Always, new Vector2(0.5f, 1f));
            ImGui.SetNextWindowBgAlpha(0.55f);
            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize |
                                           ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings;
            if (ImGui.Begin("##status", flags))
            {
                Txt.Colored(gazed != null ? Colors.Yellow : Colors.White, status);
                if (stale) Txt.Colored(Colors.Orange, $"Görüntü gelmiyor ({cams.Source.Status})");
                if (cams.ShowingRoom)
                    Txt.Disabled("W A S D yürü · Q/E dön · R/F yukarı/aşağı bak · Shift koş · sağ tık sürükle = bak · C sıfırla");
                else
                    Txt.Disabled($"Kamera paneli kafaya sabit, gerçek açısıyla ({cams.Active.hfov:F0}°) · I çevre: {(immersive ? "siyah" : "gökyüzü")} · V passthrough");
            }
            ImGui.End();
        }

        // ---------------------------------------------------------------- headless self-test

        int smokePhase, smokeExit = 0, smokeActions;
        long smokeScans;
        double smokeT;
        string smokeTarget;
        Vector2 smokePoint;

        void PushMouse(SDL_EventType type, Vector2 renderPx)
        {
            var winPt = renderPx / ui.PixelScale;
            var ev = new SDL_Event();
            if (type == SDL_EventType.SDL_EVENT_MOUSE_MOTION)
            {
                ev.motion.type = type; ev.motion.windowID = SDL_GetWindowID(window);
                ev.motion.x = winPt.X; ev.motion.y = winPt.Y;
            }
            else
            {
                ev.button.type = type; ev.button.windowID = SDL_GetWindowID(window);
                ev.button.button = 1; ev.button.down = type == SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN; ev.button.clicks = 1;
                ev.button.x = winPt.X; ev.button.y = winPt.Y;
            }
            SDL_PushEvent(&ev);
        }

        void SmokeStep()
        {
            double now = AppClock.Now;
            if (smokePhase != 4 && now > opt.SmokeSeconds) { SmokeFinish(false, $"zaman aşımı (aşama {smokePhase})"); return; }
            switch (smokePhase)
            {
                case 0:   // wait for the picture (the room by default) and the target QR
                    smokeTarget ??= SmokeTarget();
                    if (tracker.TryGet(smokeTarget, out var hit))
                    {
                        if (!Picture.ImageToWindow(hit.Center, out smokePoint)) break;   // not in view yet
                        if (!SmokeWhereDrawn(smokePoint, out string off)) { SmokeFinish(false, off); return; }
                        Log.Info($"[smoke] '{smokeTarget}' görüldü, fare {smokePoint} noktasına");
                        PushMouse(SDL_EventType.SDL_EVENT_MOUSE_MOTION, smokePoint);
                        smokePhase = 1; smokeT = now;
                    }
                    break;
                case 1:   // look at it, then "double blink"
                    if (now - smokeT < 0.4) break;
                    if (tracker.Gazed != smokeTarget) { SmokeFinish(false, $"bakış eşleşmedi (bakılan: {tracker.Gazed ?? "yok"})"); return; }
                    // A double-click (two quick clicks): one double blink, so the action must run once.
                    for (int i = 0; i < 2; i++)
                    {
                        PushMouse(SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN, smokePoint);
                        PushMouse(SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP, smokePoint);
                    }
                    smokeActions = actionsSent;
                    smokePhase = 2; smokeT = now;
                    break;
                case 2:   // the click must have selected the target
                    if (now - smokeT < 0.3) break;
                    if (LastSelectedQr != smokeTarget) { SmokeFinish(false, "tık QR seçmedi"); return; }
                    if (actionsSent - smokeActions != 1) { SmokeFinish(false, $"çift tık {actionsSent - smokeActions} eylem çalıştırdı (1 olmalı)"); return; }
                    smokeScans = scanner.ScanCount;
                    smokePhase = cams.ShowingRoom ? 10 : 20; smokeT = now;
                    break;
                case 10:  // room: walk towards the table and turn a little, as with W and Q held for a quarter second
                    for (int i = 0; i < 15; i++) world.Camera.Move(1f / 60f, forward: 1, strafe: 0, turn: 0.3f, look: 0, run: false);
                    busyFrames = 3;
                    smokePhase = 11; smokeT = now;
                    break;
                case 11:  // the room must have been rescanned from the new place and the target found there
                    if (scanner.ScanCount > smokeScans && scanner.LastStamp == roomScanStamp && tracker.TryGet(smokeTarget, out var moved)
                        && Picture.ImageToWindow(moved.Center, out var at) && Vector2.Distance(at, smokePoint) > 20f)
                    {
                        if (!SmokeWhereDrawn(at, out string off)) { SmokeFinish(false, off); return; }
                        Log.Info($"[smoke] yürüdükten sonra '{smokeTarget}' yeni yerinde: {at}");
                        // Gaze off the picture (onto the menu bar): codes expiring would otherwise change the gaze and
                        // trigger a rescan, hiding a broken KeepAlive.
                        PushMouse(SDL_EventType.SDL_EVENT_MOUSE_MOTION, new Vector2(4, 4));
                        smokePhase = 12; smokeT = now; smokeScans = scanner.ScanCount;
                    }
                    else if (now - smokeT > 5) { SmokeFinish(false, "yürüdükten sonra oda yeniden taranmadı"); return; }
                    break;
                case 12:  // stand still for longer than the tracker forgets unseen codes: the room's codes must stay
                    // Timed from the last scan result (moving the gaze triggers one), so a slow scan cannot hide it.
                    if (scanner.ScanCount != smokeScans) { smokeScans = scanner.ScanCount; smokeT = now; }
                    if (scanner.Busy || now - smokeT < tracker.ForgetAfter + 0.5) { busyFrames = Math.Max(busyFrames, 1); break; }
                    if (!tracker.TryGet(smokeTarget, out var still)) { SmokeFinish(false, "dururken QR kayboldu (KeepAlive)"); return; }
                    if (Picture.ImageToWindow(still.Center, out var back)) PushMouse(SDL_EventType.SDL_EVENT_MOUSE_MOTION, back);   // gaze marker in the screenshot
                    smokePhase = 20; smokeT = now;
                    break;
                case 20:  // open the panels for the screenshot
                    cameraPanel.Open = dronePanel.Open = iotPanel.Open = true;
                    smokePhase = 3; smokeT = now; busyFrames = 10;
                    break;
                case 3:
                    if (now - smokeT < 0.6) { busyFrames = Math.Max(busyFrames, 2); break; }
                    if (!string.IsNullOrEmpty(opt.Screenshot)) pendingScreenshot = opt.Screenshot;
                    busyFrames = 2; smokePhase = 4; smokeT = now;
                    break;
                case 4:
                    if (pendingScreenshot != null) break;
                    if (!cams.ShowingRoom)   // camera: a long blink goes back to the passthrough
                    {
                        EyesReopened(2.0);
                        if (!cams.ShowingRoom) { SmokeFinish(false, "uzun kırpma passthrough'a dönmedi"); return; }
                    }
                    SmokeFinish(true, "tamam");
                    break;
            }
        }

        /// <summary>
        /// The QR to look at: a configured non-camera object (a camera's QR would switch to that camera, possibly a
        /// live device): in the room the one nearest the view centre, otherwise the first. Else the unregistered sample.
        /// </summary>
        string SmokeTarget()
        {
            static bool IsCamera(ObjectEntry o) => string.Equals(o.type, "camera", StringComparison.OrdinalIgnoreCase);
            var objects = AppConfig.Data.objects;
            if (!cams.ShowingRoom)
            {
                foreach (var o in objects) if (!IsCamera(o) && !string.IsNullOrWhiteSpace(o.qr)) return o.qr;
                return DemoSources.UnregisteredQr;
            }
            string best = DemoSources.UnregisteredQr;
            float bestD = float.MaxValue;
            var vp = world.Viewport;
            var centre = new Vector2(vp.X + vp.W * 0.5f, vp.Y + vp.H * 0.5f);
            foreach (var o in objects)
            {
                if (IsCamera(o)) continue;
                var d = world.Devices.Find(x => x.Qr == o.qr);
                if (d == null || !world.ProjectQr(d, out var a, out _, out var c, out _)) continue;
                float dist = Vector2.Distance((a + c) * 0.5f, centre);
                if (dist < bestD) { bestD = dist; best = o.qr; }
            }
            return best;
        }

        /// <summary>Room only: the scanner's position for the target must be where the room drew that code.</summary>
        bool SmokeWhereDrawn(Vector2 found, out string why)
        {
            why = null;
            if (!cams.ShowingRoom) return true;
            var d = world.Devices.Find(x => x.Qr == smokeTarget);
            if (d == null || !world.ProjectQr(d, out var tl, out var tr, out var br, out var bl)) { why = "hedef cihaz görünmüyor"; return false; }
            var drawn = (tl + tr + br + bl) * 0.25f;
            // Tight enough to catch a missing viewport offset (the menu bar, ~23 px); a correct mapping is within ~7 px
            // (ZXing reports finder-pattern centres, not the code's centre).
            float tolerance = Math.Max(8f, 0.08f * Vector2.Distance(tl, tr));
            if (Vector2.Distance(found, drawn) <= tolerance) return true;
            why = $"QR'ın bulunduğu yer {found}, çizildiği yer {drawn}: oda görüntüsü yanlış okunuyor";
            return false;
        }

        void SmokeFinish(bool ok, string why)
        {
            smokeExit = ok ? 0 : 1;
            running = false;
            Console.WriteLine($"SMOKE {(ok ? "PASS" : "FAIL")}: {why}");
            PrintStats();
        }

        /// <summary>Run statistics for --smoke and --exit-after (one optional title line, then the figures).</summary>
        void PrintStats(string title = null)
        {
            double t = AppClock.Now;
            if (title != null) Console.WriteLine(title);
            Console.WriteLine($"  mode={(cams.ShowingRoom ? "room" : immersive ? "camera-immersive" : "camera")} arch={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} video={SDL_GetCurrentVideoDriver()} renderer={SDL_GetRendererName(renderer)} font={ui.FontSource}");
            Console.WriteLine($"  frames rendered={framesRendered}  avg UI CPU per frame={(framesRendered > 0 ? renderCpuMs / framesRendered : 0):F2} ms  run={t:F1} s");
            Console.WriteLine($"  video frames={cams.Source?.FrameCount ?? 0} ({video.Frame?.Width}x{video.Frame?.Height})  QR scans={scanner.ScanCount}  avg scan={scanner.AverageScanMs:F1} ms  QR seen={tracker.Count}");
            Console.WriteLine($"  selected QR='{LastSelectedQr}'  action='{LastActionInfo}'");
        }

        // ---------------------------------------------------------------- teardown

        public void Dispose()
        {
            cams.Dispose();
            drone.Dispose();
            iot.Dispose();
            video?.Dispose();
            world.Dispose();
            ui?.Dispose();
            if (renderer != null) SDL_DestroyRenderer(renderer);
            if (window != null) SDL_DestroyWindow(window);
            SDL_Quit();
        }
    }
}
