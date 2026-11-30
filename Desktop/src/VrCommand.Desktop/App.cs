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

            ui = new ImGuiSdl(window, renderer, opt.FontPath, opt.FontSize, opt.UiScale);
            Log.Info("[UI] yazı tipi: " + ui.FontSource);
            video = new VideoView(renderer);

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
                id => iotPanel.OpenDevice(id));

            if (AppConfig.LoadError != null) Toasts.Show(AppConfig.LoadError, Colors.Yellow, 6);
            if (!string.IsNullOrEmpty(opt.Camera)) cams.Open(opt.Camera);
            else cameraPanel.Open = true;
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
            int maxFps = opt.MaxFps > 0 ? opt.MaxFps : (opt.NoVsync || opt.Smoke ? 60 : 0);
            var frameTimer = Stopwatch.StartNew();
            while (running)
            {
                double now = AppClock.Now;
                bool activity = false;
                bool idle = !opt.NoIdle && busyFrames <= 0 && !Toasts.Active && now > flashUntil;
                SDL_Event e;
                if (idle && SDL_WaitEventTimeout(&e, 100)) { Handle(e); activity = true; }
                while (SDL_PollEvent(&e)) { Handle(e); activity = true; }
                Interlocked.Exchange(ref wakePending, 0);

                now = AppClock.Now;
                if (drone.Update()) activity = true;
                if (iot.Update()) activity = true;
                while (actions.Replies.TryDequeue(out var reply)) { Toasts.Show(reply, Colors.Cyan); activity = true; }
                if (cams.Source == null && video.HasFrame) { video.Clear(); tracker.Clear(); activity = true; }
                if (video.Update(cams.Source)) activity = true;

                UpdateGaze();
                scanner.Update(now, video.Frame, gazePx);
                double stamp = scanner.LastStamp;
                if (stamp != lastScanStamp) { lastScanStamp = stamp; activity = true; }
                tracker.Update(now, scanner.LastHits, stamp, gazePx);
                if (tracker.Gazed != lastGazed) { lastGazed = tracker.Gazed; activity = true; }

                if (activity) busyFrames = 3;   // ImGui needs a couple of frames to settle hover/animation state
                bool tick = now - lastRender > 0.25;   // telemetry / status text refresh while idle
                if (busyFrames > 0 || !idle || tick || opt.NoIdle)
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
            }
            return smokeExit;
        }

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
                    break;
                case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE:
                    mouseInWindow = false;
                    break;
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                    mouse = new Vector2(e.button.x, e.button.y) * ui.PixelScale;
                    mouseInWindow = true;
                    if (e.button.button == 1 && !uiMouse) { UpdateGaze(); DoubleBlink(); }
                    break;
                case SDL_EventType.SDL_EVENT_KEY_DOWN:
                    if (!e.key.repeat && !uiKeys) Shortcut(e.key.scancode, e.key.mod);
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
                case SDL_Scancode.SDL_SCANCODE_B: DoubleBlink(); return;      // keyboard "double blink" at the cursor
                case SDL_Scancode.SDL_SCANCODE_F11: ToggleFullscreen(); return;
                case SDL_Scancode.SDL_SCANCODE_F12: pendingScreenshot = $"vrcommand-{DateTime.Now:yyyyMMdd-HHmmss}.png"; return;
            }
            if (!dronePanel.KeyboardShortcuts) return;
            string word = sc switch   // same keys as VehicleLinkBehaviour.Keyboard()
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
            if (mouseInWindow && !ImGui.GetIO().WantCaptureMouse && video.WindowToImage(mouse, out var img)) gazePx = img;
        }

        /// <summary>QrGazeSender.OnDoubleBlink: select the gazed (or held, or nearest) QR and run its action.</summary>
        void DoubleBlink()
        {
            double now = AppClock.Now;
            flashUntil = now + 0.25;
            busyFrames = 3;
            string qr = tracker.Select(now, gazePx, out bool snapped);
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
            video.Layout(new Vector2(0, top), new Vector2(io.DisplaySize.X, io.DisplaySize.Y - top));
            DrawOverlay(top);
            cameraPanel.Draw(cams);
            dronePanel.Draw(drone);
            iotPanel.Draw();
            logPanel.Draw();
            dronePanel.DrawTelemetry(drone, top + 8);
            Toasts.Draw(top + 8);
            DrawStatusLine();

            SDL_SetRenderDrawColor(renderer, 14, 14, 18, 255);
            SDL_RenderClear(renderer);
            video.Draw();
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
                    ImGui.MenuItem("Telemetri", "Tab", ref dronePanel.ShowTelemetry);
                    ImGui.MenuItem("Performans", "", ref showPerf);
                    if (ImGui.MenuItem("Tam ekran", "F11")) ToggleFullscreen();
                    if (ImGui.MenuItem("Ekran görüntüsü", "F12")) pendingScreenshot = $"vrcommand-{DateTime.Now:yyyyMMdd-HHmmss}.png";
                    ImGui.Separator();
                    if (ImGui.MenuItem("Çıkış", "Ctrl+Q")) running = false;
                    ImGui.EndMenu();
                }
                string right = (showPerf ? perfText + "   " : "") + (cams.Active?.DisplayName ?? "Görüntü yok");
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
            if (!video.HasFrame)
            {
                string msg = cams.Source == null
                    ? "Kamera seçilmedi.\nKameralar menüsünden bir kaynak seçin (kamerasız deneme: \"Demo: QR kodları\")."
                    : cams.Source.Name + "\n" + cams.Source.Status;
                var size = ImGui.CalcTextSize(msg);
                dl.AddText((io.DisplaySize - size) * 0.5f + new Vector2(0, top * 0.5f), Colors.U32(Colors.Gray), msg);
                return;
            }
            string gazed = tracker.Gazed;
            float thin = Math.Max(1.5f, 2f * ui.PixelScale);
            foreach (var q in tracker.Visible)
            {
                float pad = q.Size * q.EdgePad;
                var a = video.ImageToWindow(q.Min - new Vector2(pad));
                var b = video.ImageToWindow(q.Max + new Vector2(pad));
                bool isGazed = q.Text == gazed;
                dl.AddRect(a, b, Colors.U32(isGazed ? Colors.Yellow : Colors.Cyan), 3f, ImDrawFlags.None, isGazed ? thin * 2 : thin);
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
            string view = cams.Active?.DisplayName ?? "Görüntü yok";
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
            }
            ImGui.End();
        }

        // ---------------------------------------------------------------- headless self-test

        int smokePhase, smokeExit = 0;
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
            if (smokePhase < 4 && now > opt.SmokeSeconds) { SmokeFinish(false, $"zaman aşımı (aşama {smokePhase})"); return; }
            switch (smokePhase)
            {
                case 0:   // wait for the demo picture and its first registered QR
                    smokeTarget ??= AppConfig.Data.objects.Length > 0 ? AppConfig.Data.objects[0].qr : DemoSources.UnregisteredQr;
                    if (tracker.TryGet(smokeTarget, out var hit))
                    {
                        smokePoint = video.ImageToWindow(hit.Center);
                        Log.Info($"[smoke] '{smokeTarget}' görüldü, fare {smokePoint} noktasına");
                        PushMouse(SDL_EventType.SDL_EVENT_MOUSE_MOTION, smokePoint);
                        smokePhase = 1; smokeT = now;
                    }
                    break;
                case 1:   // look at it, then "double blink"
                    if (now - smokeT < 0.4) break;
                    if (tracker.Gazed != smokeTarget) { SmokeFinish(false, $"bakış eşleşmedi (bakılan: {tracker.Gazed ?? "yok"})"); return; }
                    PushMouse(SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN, smokePoint);
                    PushMouse(SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP, smokePoint);
                    smokePhase = 2; smokeT = now;
                    break;
                case 2:   // the click must have selected the target; then open the panels for the screenshot
                    if (now - smokeT < 0.3) break;
                    if (LastSelectedQr != smokeTarget) { SmokeFinish(false, "tık QR seçmedi"); return; }
                    cameraPanel.Open = dronePanel.Open = iotPanel.Open = true;
                    smokePhase = 3; smokeT = now; busyFrames = 10;
                    break;
                case 3:
                    if (now - smokeT < 0.6) { busyFrames = Math.Max(busyFrames, 2); break; }
                    if (!string.IsNullOrEmpty(opt.Screenshot)) pendingScreenshot = opt.Screenshot;
                    busyFrames = 2; smokePhase = 4; smokeT = now;
                    break;
                case 4:
                    if (pendingScreenshot == null) SmokeFinish(true, "tamam");
                    break;
            }
        }

        void SmokeFinish(bool ok, string why)
        {
            smokeExit = ok ? 0 : 1;
            running = false;
            double t = AppClock.Now;
            Console.WriteLine($"SMOKE {(ok ? "PASS" : "FAIL")}: {why}");
            Console.WriteLine($"  arch={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture} video={SDL_GetCurrentVideoDriver()} renderer={SDL_GetRendererName(renderer)} font={ui.FontSource}");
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
            ui?.Dispose();
            if (renderer != null) SDL_DestroyRenderer(renderer);
            if (window != null) SDL_DestroyWindow(window);
            SDL_Quit();
        }
    }
}
