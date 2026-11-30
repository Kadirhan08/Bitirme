using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Threading;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Qr;
using VrCommand.Desktop.Services;
using VrCommand.Desktop.Video;
using Xunit;

namespace VrCommand.Desktop.Tests
{
    public class ConfigTests
    {
        static string RepoConfig()
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string f = Path.Combine(d.FullName, "Assets", "StreamingAssets", "vr_command.json");
                if (File.Exists(f)) return f;
            }
            throw new FileNotFoundException("repo vr_command.json not found");
        }

        [Fact]
        public void ReadsTheUnityAppsConfig()
        {
            var c = AppConfig.Parse(File.ReadAllText(RepoConfig()));
            Assert.NotEmpty(c.cameras);
            Assert.All(c.cameras, cam => Assert.False(string.IsNullOrEmpty(cam.url)));
            Assert.NotEmpty(c.objects);
            Assert.False(string.IsNullOrEmpty(c.vehicle.connection));
            Assert.True(c.iot.port > 0);
        }

        [Fact]
        public void MissingSectionsGetDefaults()
        {
            var c = AppConfig.Parse("{ \"ffmpegPath\": \"ffmpeg\", /* comment */ }");
            Assert.Empty(c.cameras);
            Assert.Equal(4200, c.iot.port);
            Assert.Equal("tcp:127.0.0.1:5760", c.vehicle.connection);
        }

        [Fact]
        public void WarnsAboutFilesUnityCannotRead()
        {
            Assert.Null(AppConfig.UnityProblems(File.ReadAllText(RepoConfig())));                 // the shipped file is fine
            Assert.NotNull(AppConfig.UnityProblems("{ \"ffmpegPath\": \"ffmpeg\", /* comment */ }"));
            Assert.NotNull(AppConfig.UnityProblems("{ \"cameras\": [], }"));                      // trailing comma
            string w = AppConfig.UnityProblems("{ \"Cameras\": [], \"objects\": [ { \"QR\": \"x\" } ], \"iot\": { \"port\": 1 } }");
            Assert.Contains("Cameras → cameras", w);
            Assert.Contains("objects[0].QR → qr", w);
            Assert.DoesNotContain("port", w);
        }
    }

    public class QrTrackerTests
    {
        static QrHit Hit(string text, float x, float y, float size = 100) =>
            new QrHit { Text = text, Min = new Vector2(x, y), Max = new Vector2(x + size, y + size), EdgePad = 0.18f };

        [Fact]
        public void GazeInsideBoxSelectsThatQr()
        {
            var t = new QrTracker();
            t.Update(0, new[] { Hit("a", 0, 0), Hit("b", 300, 0) }, 0, new Vector2(350, 50));
            Assert.Equal("b", t.Gazed);
            Assert.Equal("b", t.Select(0.1, new Vector2(350, 50), out bool snapped));
            Assert.False(snapped);
        }

        [Fact]
        public void MarginToleratesSmallGazeError()
        {
            var t = new QrTracker();
            t.Update(0, new[] { Hit("a", 0, 0) }, 0, new Vector2(130, 50));   // 30 px outside a 100 px box, margin 35 %
            Assert.Equal("a", t.Gazed);
        }

        [Fact]
        public void HeldAfterLookingAwayThenSnapsToNearest()
        {
            var t = new QrTracker();
            t.Update(0, new[] { Hit("a", 0, 0) }, 0, new Vector2(50, 50));
            t.Update(0.5, null, 0, null);                                     // eyes closed / gaze lost
            Assert.Null(t.Gazed);
            Assert.Equal("a", t.Select(1.0, null, out _));                    // within GazeHoldTime
            Assert.Null(t.Select(1.1, null, out _));                          // hold consumed
            Assert.Equal("a", t.Select(1.2, new Vector2(180, 50), out bool snapped));   // 80 px away from a 100 px QR
            Assert.True(snapped);
            Assert.Null(t.Select(1.3, new Vector2(400, 50), out _));          // too far for the snap
        }

        [Fact]
        public void QrIsForgottenAfterTimeout()
        {
            var t = new QrTracker { ForgetAfter = 1.5f };
            t.Update(0, new[] { Hit("a", 0, 0) }, 0, null);
            t.Update(1.0, null, 0, null);
            Assert.Equal(1, t.Count);
            t.Update(2.0, null, 0, null);
            Assert.Equal(0, t.Count);
        }

        [Fact]
        public void SlowRoomScanDeliversLiveCodesCameraKeepsUnitysTiming()
        {
            var room = new QrTracker { ForgetAfter = 1.5f, ReplaceOnScan = true };
            room.Update(2.0, new[] { Hit("a", 0, 0) }, 0.0, null);           // a scan started at 0 arrives at 2 s
            Assert.Equal(1, room.Count);
            var cam = new QrTracker { ForgetAfter = 1.5f };
            cam.Update(1.0, new[] { Hit("a", 0, 0) }, 0.0, null);
            cam.Update(1.6, null, 0.0, null);                                 // QrGazeSender: aged from the scan's start
            Assert.Equal(0, cam.Count);
        }

        [Fact]
        public void KeepAliveKeepsOnlyTheLatestScansCodes()
        {
            var t = new QrTracker { ForgetAfter = 1.5f, ReplaceOnScan = false };
            t.Update(0, new[] { Hit("old", 0, 0) }, 0, null);
            t.Update(1.0, new[] { Hit("new", 300, 0) }, 1.0, null);
            for (double now = 1.2; now < 5; now += 0.2) { t.KeepAlive(now); t.Update(now, null, 1.0, null); }
            Assert.True(t.TryGet("new", out _));                              // still in the unchanged picture
            Assert.False(t.TryGet("old", out _));                             // not in the latest scan: expires
        }

        [Fact]
        public void ReplaceOnScanDropsCodesTheNewScanDidNotSee()
        {
            var t = new QrTracker { ReplaceOnScan = true };
            t.Update(0, new[] { Hit("a", 0, 0), Hit("b", 300, 0) }, 0, null);
            t.Update(0.2, new[] { Hit("b", 320, 0) }, 0.2, null);
            Assert.False(t.TryGet("a", out _));
            Assert.True(t.TryGet("b", out var b));
            Assert.Equal(320, b.Min.X);
            t.ReplaceOnScan = false;
            t.Update(0.4, new[] { Hit("c", 600, 0) }, 0.4, null);             // camera mode: merge
            Assert.True(t.TryGet("b", out _) && t.TryGet("c", out _));
        }
    }

    public class HeadsetViewTests
    {
        [Fact]
        public void NoImmersiveOptionParses()
        {
            Assert.True(Options.Parse(new[] { "--no-immersive" }, out var err).NoImmersive);
            Assert.Null(err);
            Assert.False(Options.Parse(new string[0], out _).NoImmersive);
            Options.Parse(new[] { "--view", "2d" }, out err);
            Assert.NotNull(err);                                              // removed option
        }

        [Fact]
        public void PassthroughRoomIsTheDefaultAndClosingACameraReturnsToIt()
        {
            var cams = new CameraService();
            cams.Load(new AppConfigData { cameras = new[] { new CameraEntry { id = "uzak", url = "tcp://127.0.0.1:1", hfov = 50 } } });
            Assert.True(cams.ShowingRoom);
            Assert.Equal(DemoSources.QrId, cams.Active.id);
            Assert.True(cams.Open(DemoSources.QrId));                        // opening the room needs no ffmpeg
            Assert.True(cams.ShowingRoom);
            Assert.Null(cams.Source);
            Assert.False(cams.Open("yok"));                                   // unknown id: stays in the room
            Assert.True(cams.ShowingRoom);
        }

        [Fact]
        public unsafe void CameraPanelIsAsWideAsTheCamerasFieldOfView()
        {
            var cam = new VrCommand.Desktop.Scene.Camera3D();                 // 60° vertical field of view
            Assert.Equal(690f, cam.PanelWidth(60f, 690f), 1);                // 60° wide → as wide as the view is tall
            float w62 = cam.PanelWidth(62f, 690f);
            Assert.InRange(w62, 718f, 719f);                                  // 690 · tan 31° / tan 30°
            Assert.Equal(w62, cam.PanelWidth(0f, 690f));                      // no hfov: Unity's 62°
            var view = new VideoView(null);
            view.LayoutCentered(new Vector2(640, 375), w62);
            Assert.Equal(new Vector2(640, 375), view.DestMin + view.DestSize * 0.5f);
            Assert.Equal(w62 * 9f / 16f, view.DestSize.Y, 2);                 // no frame yet: 16:9
        }
    }

    public class QrScannerTests
    {
        static (byte[] luma, int w, int h) ReadPgm(string path)
        {
            // Header: "P5" width height maxval, each followed by one whitespace byte, then raw pixels.
            var bytes = File.ReadAllBytes(path);
            var tokens = new System.Collections.Generic.List<string>();
            int pos = 0;
            var sb = new StringBuilder();
            while (tokens.Count < 4)
            {
                char c = (char)bytes[pos++];
                if (!char.IsWhiteSpace(c)) { sb.Append(c); continue; }
                if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); }
            }
            Assert.Equal("P5", tokens[0]);
            int w = int.Parse(tokens[1]), h = int.Parse(tokens[2]);
            return (bytes.Skip(pos).Take(w * h).ToArray(), w, h);
        }

        [Fact]
        public void DemoImageDecodesEveryCode()
        {
            var cfg = new AppConfigData { objects = new[] { new ObjectEntry { qr = "masa_lambasi" }, new ObjectEntry { qr = "rpi_kamera" } } };
            string path = DemoSources.WriteQrImage(cfg, Path.Combine(Path.GetTempPath(), "vrcommand-tests", "demo.pgm"));
            var (luma, w, h) = ReadPgm(path);
            var hits = new QrScanner().ScanNow(luma, w, h, null);
            Assert.Equal(DemoSources.QrTexts(cfg).OrderBy(s => s), hits.Select(x => x.Text).OrderBy(s => s));
            Assert.All(hits, x => Assert.True(x.Size > 50 && x.Min.X >= 0 && x.Max.X <= w));
        }

        [Fact]
        public void TilePassReadsCodesStandingSideBySide()
        {
            // Devices in a row seen from above, as in the passthrough room: each code a keystoned quad (top edge
            // narrower, sides leaning). ZXing's multi-code pass alone misses some of these.
            const int w = 1280, h = 400, size = 120, gap = 110;
            var luma = Enumerable.Repeat((byte)90, w * h).ToArray();
            var texts = new[] { "masa_lambasi", "rpi_kamera", "kpi5_kamera", "kayitsiz_ornek" };
            for (int i = 0; i < texts.Length; i++)
            {
                var m = VrCommand.Desktop.Scene.World3D.QrModules(texts[i]);
                int n = m.GetLength(0);
                float left = 60 + i * (size + gap), lean = (i - 1.5f) * 8f, top = 130;
                for (int y = 0; y < size; y++)
                    for (int x = -20; x < size + 20; x++)
                    {
                        float v = (float)y / size;
                        float rowW = size * (0.9f + 0.1f * v);                   // keystone: narrower at the top
                        float rowX = left + (size - rowW) / 2 + lean * (1 - v);  // and leaning
                        float u = (x + left - rowX) / rowW;
                        if (u < 0 || u >= 1) continue;
                        int px = (int)(left + x), py = (int)(top + y);
                        luma[py * w + px] = m[(int)(u * n), (int)(v * n)] ? (byte)20 : (byte)244;
                    }
            }
            var withTiles = new QrScanner { TileEvery = 1 }.ScanNow(luma, w, h, null);
            // (ZXing 0.16's multi-code pass alone reads only some of these; not asserted, so a better ZXing passes too.)
            Assert.Equal(texts.OrderBy(s => s), withTiles.Select(x => x.Text).OrderBy(s => s));
        }

        [Fact]
        public void ZoomAroundGazeFindsCodeTooSmallForFullFrame()
        {
            // ~1.8 px per module: below what ZXing reads in the full frame, readable after the 3x zoom pass.
            const int w = 1280, h = 720, x0 = 900, y0 = 400;
            var luma = Enumerable.Repeat((byte)200, w * h).ToArray();
            var m = new ZXing.QrCode.QRCodeWriter().encode("kucuk", ZXing.BarcodeFormat.QR_CODE, 46, 46,
                new System.Collections.Generic.Dictionary<ZXing.EncodeHintType, object> { [ZXing.EncodeHintType.MARGIN] = 2 });
            for (int y = 0; y < m.Height; y++)
                for (int x = 0; x < m.Width; x++) luma[(y0 + y) * w + x0 + x] = m[x, y] ? (byte)20 : (byte)250;

            Assert.Empty(new QrScanner().ScanNow((byte[])luma.Clone(), w, h, null));
            var hit = Assert.Single(new QrScanner().ScanNow((byte[])luma.Clone(), w, h, new Vector2(x0 + 23, y0 + 23)));
            Assert.Equal("kucuk", hit.Text);
            Assert.InRange(hit.Center.X, x0, x0 + m.Width);   // mapped back from zoom space to image pixels
            Assert.InRange(hit.Center.Y, y0, y0 + m.Height);
        }
    }

    public class FfmpegVideoSourceTests
    {
        [Theory]
        [InlineData("  Stream #0:0: Video: h264 (High), yuv420p(progressive), 1280x720, 30 fps", 1280, 720)]
        [InlineData("  Stream #0:0: Video: rawvideo (I420 / 0x30323449), yuv420p(progressive), 640x360, q=2-31", 640, 360)]
        public void ParsesStreamSize(string line, int w, int h)
        {
            Assert.True(FfmpegVideoSource.TryParseSize(line, out int pw, out int ph));
            Assert.Equal((w, h), (pw, ph));
        }

        [Fact]
        public void FrameSizeHandlesOddDimensions()
        {
            Assert.Equal(1280 * 720 * 3 / 2, VideoFrame.Size(1280, 720));
            Assert.Equal(5 * 3 + 2 * 3 * 2, VideoFrame.Size(5, 3));
        }

        [Fact]
        public void ArgumentsRequestPlanarYuvAndOptionalScale()
        {
            var s = new FfmpegVideoSource("x", "udp://0.0.0.0:5000", "h264") { MaxWidth = 640 };
            string a = s.BuildArguments();
            Assert.Contains("-pix_fmt yuv420p -f rawvideo", a);
            Assert.Contains("-f h264 -i \"udp://0.0.0.0:5000\"", a);
            Assert.Contains("scale='min(640,iw)'", a);
        }

        [Fact]
        public void LiveDecodeFromFfmpeg()
        {
            if (FfmpegVideoSource.ResolveFfmpeg("ffmpeg") == null) return;   // ffmpeg not installed: nothing to test
            using var src = new FfmpegVideoSource("pattern", "testsrc2=size=320x240:rate=30", "lavfi") { ExtraInputArgs = "-re" };
            Assert.Null(src.Start());
            VideoFrame front = null;
            var until = DateTime.UtcNow.AddSeconds(10);
            int got = 0;
            while (got < 3 && DateTime.UtcNow < until) { if (src.TryTakeFrame(ref front)) got++; else Thread.Sleep(10); }
            Assert.Equal(3, got);
            Assert.Equal((320, 240), (front.Width, front.Height));
            Assert.True(front.Data.Take(front.YSize).Distinct().Count() > 10);   // a real picture, not a blank buffer
        }

        [Fact]
        public void WindowsFfmpegPathFromSharedConfigFallsBackToPath()
        {
            if (OperatingSystem.IsWindows()) return;
            Assert.Equal(FfmpegVideoSource.ResolveFfmpeg("ffmpeg"), FfmpegVideoSource.ResolveFfmpeg(@"C:\ffmpeg\bin\ffmpeg.exe"));
        }
    }

    public class ObjectActionsTests
    {
        [Fact]
        public void UdpObjectSendsCommandAndCollectsReply()
        {
            using var device = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            int port = ((IPEndPoint)device.Client.LocalEndPoint).Port;
            var actions = new ObjectActions(null, _ => false, _ => false)
            {
                ConfigObjects = () => new[] { new ObjectEntry { qr = "lamba", name = "Lamba", type = "udp", host = "127.0.0.1", port = port, command = "toggle" } },
            };
            var obj = actions.Find("lamba");
            Assert.NotNull(obj);
            Assert.True(actions.Send(obj, out string info), info);

            device.Client.ReceiveTimeout = 2000;
            var from = new IPEndPoint(IPAddress.Any, 0);
            Assert.Equal("toggle", Encoding.UTF8.GetString(device.Receive(ref from)));
            var reply = Encoding.UTF8.GetBytes("ok on");
            device.Send(reply, reply.Length, from);

            string got = null;
            var until = DateTime.UtcNow.AddSeconds(3);
            while (got == null && DateTime.UtcNow < until) { actions.Replies.TryDequeue(out got); Thread.Sleep(10); }
            Assert.Contains("ok on", got);
        }

        [Fact]
        public void IotDeviceAnnouncingTheQrWinsOverConfig()
        {
            string opened = null;
            var actions = new ObjectActions(qr => qr == "masa" ? new ObjectEntry { qr = qr, type = "iot", command = "lamp1" } : null,
                                            _ => false, id => { opened = id; return true; })
            {
                ConfigObjects = () => new[] { new ObjectEntry { qr = "masa", type = "udp" } },
            };
            var obj = actions.Find("masa");
            Assert.Equal("iot", obj.type);
            Assert.True(actions.Send(obj, out _));
            Assert.Equal("lamp1", opened);
        }

        [Fact]
        public void CameraObjectOpensCamera()
        {
            string opened = null;
            var actions = new ObjectActions(null, id => { opened = id; return true; }, _ => false)
            {
                ConfigObjects = () => new[] { new ObjectEntry { qr = "kam", type = "camera", command = "rpi_kamera" } },
            };
            Assert.True(actions.Send(actions.Find("kam"), out _));
            Assert.Equal("rpi_kamera", opened);
        }

        [Fact]
        public void IotObjectWithHubOffSaysSoLikeUnity()
        {
            bool tried = false;
            var actions = new ObjectActions(null, _ => false, _ => { tried = true; return true; }) { IotEnabled = () => false };
            Assert.False(actions.Send(new ObjectEntry { qr = "l", type = "iot", command = "lamba1" }, out string info));
            Assert.Equal("IoT menüsü yok (vr_command.json → iot.enabled?)", info);
            Assert.False(tried);
        }
    }
}

namespace VrCommand.Desktop.Tests
{
    public class TxtTests
    {
        [Fact]
        public void PercentSignsAreShownLiterally()
        {
            var ctx = ImGuiNET.ImGui.CreateContext();
            try
            {
                var io = ImGuiNET.ImGui.GetIO();
                io.DisplaySize = new Vector2(800, 600);
                io.Fonts.GetTexDataAsRGBA32(out IntPtr _, out int _, out int _);
                const string s = "batarya %87 · 50 %d%d%s";
                float[] w = new float[5];
                for (int frame = 0; frame < 2; frame++)
                {
                    ImGuiNET.ImGui.NewFrame();
                    ImGuiNET.ImGui.Begin("t");
                    ImGuiNET.ImGui.TextUnformatted(s); w[0] = ImGuiNET.ImGui.GetItemRectSize().X;
                    Ui.Txt.Plain(s); w[1] = ImGuiNET.ImGui.GetItemRectSize().X;
                    Ui.Txt.Colored(Vector4.One, s); w[2] = ImGuiNET.ImGui.GetItemRectSize().X;
                    Ui.Txt.Disabled(s); w[3] = ImGuiNET.ImGui.GetItemRectSize().X;
                    Ui.Txt.Wrapped(s); w[4] = ImGuiNET.ImGui.GetItemRectSize().X;
                    ImGuiNET.ImGui.End();
                    ImGuiNET.ImGui.EndFrame();
                }
                Assert.All(w, x => Assert.Equal(w[0], x));
            }
            finally { ImGuiNET.ImGui.DestroyContext(ctx); }
        }
    }
}
