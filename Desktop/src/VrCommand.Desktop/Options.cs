using System;
using System.Globalization;

namespace VrCommand.Desktop
{
    public sealed class Options
    {
        public string ConfigPath, VideoDriver, RenderDriver, Camera, FontPath, Screenshot, Connection;
        public bool Fullscreen, NoVsync, NoIdle, Help;
        public bool View3D = true;
        public double ExitAfter;
        public int Width = 1280, Height = 720, VideoMaxWidth, MaxFps;
        public float FontSize = 17f, UiScale = 1f;
        public double SmokeSeconds;
        public bool Smoke => SmokeSeconds > 0;

        public const string Usage =
@"vrcommand-desktop: SDL3 + Dear ImGui desktop/Raspberry Pi version of the VR app's mouse fallback.
The mouse is the gaze point; left click on the picture = double blink (select the QR you look at).

  --config PATH        vr_command.json (default: ./, next to the binary, or Assets/StreamingAssets/ in the repo)
  --camera ID          open this camera at start (config id, or built-in: demo_qr, test_pattern)
  --view 3d|2d         start in the 3D room (default) or the flat picture view (F2 switches)
  --connection ADDR    override vehicle.connection (e.g. udp:0.0.0.0:14550)
  --fullscreen         start fullscreen (F11 toggles)
  --size WxH           window size (default 1280x720)
  --driver NAME        SDL video driver: kmsdrm (no desktop), wayland, x11, offscreen
  --renderer NAME      SDL renderer: opengles2, opengl, vulkan, software
  --no-vsync           do not wait for the display refresh
  --max-fps N          cap the frame rate (default: display refresh with vsync, else 60)
  --no-idle            render every frame even when nothing changes (default: only on change)
  --video-max-width N  let ffmpeg downscale wider video (costs CPU; prefer a lower camera resolution)
  --font PATH          TTF font (default: DejaVu Sans / Noto / Liberation if installed)
  --font-size PX       default 17
  --ui-scale F         scale all UI sizes (e.g. 1.5 on a small high-resolution screen)
  --smoke SECONDS      headless self-test: demo QR source, simulated look + click, prints stats, exits 0/1
  --screenshot FILE    save the final frame (.png needs ffmpeg, .bmp always works); with --smoke or --exit-after
  --exit-after SECONDS quit after this long (with --screenshot: save it first); for scripted checks
  -h, --help";

        public static Options Parse(string[] args, out string error)
        {
            var o = new Options();
            error = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Next()
                {
                    if (i + 1 >= args.Length) throw new ArgumentException(a + " needs a value");
                    return args[++i];
                }
                try
                {
                    switch (a)
                    {
                        case "-h": case "--help": o.Help = true; break;
                        case "--config": o.ConfigPath = Next(); break;
                        case "--camera": o.Camera = Next(); break;
                        case "--connection": o.Connection = Next(); break;
                        case "--fullscreen": o.Fullscreen = true; break;
                        case "--size":
                        {
                            var p = Next().ToLowerInvariant().Split('x');
                            o.Width = int.Parse(p[0], CultureInfo.InvariantCulture);
                            o.Height = int.Parse(p[1], CultureInfo.InvariantCulture);
                            break;
                        }
                        case "--driver": o.VideoDriver = Next(); break;
                        case "--renderer": o.RenderDriver = Next(); break;
                        case "--no-vsync": o.NoVsync = true; break;
                        case "--max-fps": o.MaxFps = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                        case "--no-idle": o.NoIdle = true; break;
                        case "--video-max-width": o.VideoMaxWidth = int.Parse(Next(), CultureInfo.InvariantCulture); break;
                        case "--font": o.FontPath = Next(); break;
                        case "--font-size": o.FontSize = float.Parse(Next(), CultureInfo.InvariantCulture); break;
                        case "--ui-scale": o.UiScale = float.Parse(Next(), CultureInfo.InvariantCulture); break;
                        case "--smoke": o.SmokeSeconds = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                        case "--screenshot": o.Screenshot = Next(); break;
                        case "--exit-after": o.ExitAfter = double.Parse(Next(), CultureInfo.InvariantCulture); break;
                        case "--view":
                        {
                            string v = Next().ToLowerInvariant();
                            if (v != "3d" && v != "2d") throw new FormatException("expected 3d or 2d");
                            o.View3D = v == "3d";
                            break;
                        }
                        default: error = "unknown option: " + a; return o;
                    }
                }
                catch (Exception e) when (e is FormatException || e is IndexOutOfRangeException || e is ArgumentException)
                {
                    error = $"bad value for {a}: {e.Message}";
                    return o;
                }
            }
            if (o.Smoke)
            {
                o.VideoDriver ??= "offscreen";
                o.RenderDriver ??= "software";
                o.Camera ??= Video.DemoSources.QrId;
            }
            return o;
        }
    }
}
