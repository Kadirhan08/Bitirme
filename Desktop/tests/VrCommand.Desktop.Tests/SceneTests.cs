using System;
using System.Numerics;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Scene;
using Xunit;

namespace VrCommand.Desktop.Tests
{
    public class Camera3DTests
    {
        static readonly Viewport Vp = new Viewport(0, 30, 1280, 690);

        [Fact]
        public void CentreOfViewportLooksStraightAhead()
        {
            var cam = new Camera3D { Pitch = 0f };
            var ray = cam.RayThrough(new Vector2(640, 30 + 345), Vp);
            Assert.True(Vector3.Distance(ray.Dir, new Vector3(0, 0, -1)) < 1e-4f);
            Assert.True(cam.Project(cam.Position + new Vector3(0, 0, -5), Vp, out var s));
            Assert.InRange(s.X, 639.9f, 640.1f);
            Assert.InRange(s.Y, 374.9f, 375.1f);
        }

        [Fact]
        public void RayAndProjectionAreInverse()
        {
            var cam = new Camera3D { Yaw = 0.4f, Pitch = -0.2f, Position = new Vector3(1, 1.6f, 2) };
            var screen = new Vector2(300, 500);
            var ray = cam.RayThrough(screen, Vp);
            Assert.True(cam.Project(ray.Origin + ray.Dir * 7f, Vp, out var back));
            Assert.True(Vector2.Distance(screen, back) < 0.05f, $"{screen} vs {back}");
            Assert.False(cam.Project(cam.Position - cam.Forward * 2f, Vp, out _));   // behind the viewer
        }

        [Fact]
        public void KeysWalkTurnAndStayOnTheFloor()
        {
            var cam = new Camera3D();
            for (int i = 0; i < 5; i++) cam.Move(0.1f, forward: 1, strafe: 0, turn: 0, look: 0, run: false);   // 0.5 s of frames
            Assert.True(cam.Position.Z < Camera3D.StartPosition.Z - 1f);           // W walks towards -Z at yaw 0
            Assert.InRange(cam.Position.X, -1e-4f, 1e-4f);
            Assert.Equal(Camera3D.EyeHeight, cam.Position.Y);
            for (int i = 0; i < 5; i++) cam.Move(0.1f, 0, 0, turn: 1, look: 0, run: false);                  // Q turns left
            Assert.True(cam.Forward.X < -0.5f);
            cam.Move(10f, 0, 0, 0, look: 1, run: false);                              // huge dt is clamped to 0.1 s
            float pitch = Camera3D.StartPitch + 0.1f * Camera3D.LookRate;
            Assert.InRange(cam.Pitch, pitch - 1e-4f, pitch + 1e-4f);
            for (int i = 0; i < 200; i++) cam.Move(0.1f, 1, 0, 0, 0, run: true);
            Assert.InRange(cam.Position.X, -Camera3D.Bounds, Camera3D.Bounds);       // cannot leave the room
            Assert.False(cam.Move(0.1f, 0, 0, 0, 0, false));
        }

        [Fact]
        public void NearPlaneClippingCutsAtTheRightPoint()
        {
            var tri = new[]
            {
                new Vert(new Vector3(0, 0, -2), new Vector2(0, 0), Vector4.One),
                new Vert(new Vector3(1, 0, 1), new Vector2(1, 0), Vector4.One),      // behind the camera
                new Vert(new Vector3(-1, 0, -2), new Vector2(0, 1), Vector4.One),
            };
            var outBuf = new Vert[8];
            int n = Renderer3D.ClipNear(tri, outBuf, 0.05f);
            Assert.Equal(4, n);                                                        // one corner cut off → quad
            for (int i = 0; i < n; i++) Assert.True(outBuf[i].P.Z <= -0.05f + 1e-5f);
            var allBehind = new[] { tri[1], tri[1], tri[1] };
            Assert.Equal(0, Renderer3D.ClipNear(allBehind, outBuf, 0.05f));
        }
    }

    public class World3DTests
    {
        static readonly Viewport Vp = new Viewport(0, 30, 1280, 690);

        static World3D MakeWorld()
        {
            var w = new World3D();
            w.SetQrCodes(new[] { ("masa_lambasi", "Masa lambası"), ("kpi5_kamera", "Pi 5"), ("rpi_kamera", "RPi"), ("kayitsiz_ornek", "") });
            w.Layout(Vp);
            w.Camera.Reset();
            return w;
        }

        [Fact]
        public void PictureIsTheRenderedViewport()
        {
            var w = MakeWorld();
            Assert.True(w.WindowToImage(new Vector2(100, 130), out var img));
            Assert.Equal(new Vector2(100, 100), img);
            Assert.True(w.ImageToWindow(img, out var back));
            Assert.Equal(new Vector2(100, 130), back);
            Assert.False(w.WindowToImage(new Vector2(100, 10), out _));                // menu bar, above the view
        }

        [Fact]
        public void EveryQrIsInViewAndLargeEnoughToReadFromTheStart()
        {
            var w = MakeWorld();
            foreach (var d in w.Devices)
            {
                Assert.True(w.ProjectQr(d, out var tl, out var tr, out var br, out var bl), d.Qr);
                foreach (var p in new[] { tl, tr, br, bl }) Assert.True(Vp.Contains(p), $"{d.Qr} corner {p} off screen");
                int modules = World3D.QrModules(d.Qr).GetLength(0);
                float pxPerModule = Vector2.Distance(tl, tr) / modules;
                Assert.True(pxPerModule >= 3f, $"{d.Qr}: {pxPerModule:F1} px per module");   // ZXing needs ~2–3
            }
        }

        [Fact]
        public void StartViewBacksOffSoSixDevicesFit()
        {
            var w = new World3D();
            var codes = new[] { ("masa_lambasi", "Lamba"), ("kpi5_kamera", "Pi 5"), ("rpi_kamera", "RPi"), ("sahte_lamba", "Sahte"),
                                ("sahte_fan", "Fan"), ("kayitsiz_ornek", "") };
            w.SetQrCodes(codes);
            w.Layout(Vp);
            w.Camera.Reset();
            Assert.True(w.Camera.Position.Z > Camera3D.StartPosition.Z);              // further back than with four
            foreach (var d in w.Devices)
            {
                Assert.True(w.ProjectQr(d, out var tl, out var tr, out var br, out var bl), d.Qr);
                foreach (var p in new[] { tl, tr, br, bl }) Assert.True(Vp.Contains(p), $"{d.Qr} corner {p} off screen");
                Assert.True(Vector2.Distance(tl, tr) / World3D.QrModules(d.Qr).GetLength(0) >= 2.5f, d.Qr);
            }
            var four = MakeWorld();
            Assert.Equal(Camera3D.StartPosition.Z, four.Camera.Home.Z, 3);             // four still fit from the usual place
        }

        [Fact]
        public void LateDeviceMovesTheViewerOnlyIfTheyHaveNotMoved()
        {
            var four = new[] { ("masa_lambasi", "Lamba"), ("kpi5_kamera", "Pi 5"), ("rpi_kamera", "RPi"), ("kayitsiz_ornek", "") };
            var six = new[] { ("masa_lambasi", "Lamba"), ("kpi5_kamera", "Pi 5"), ("rpi_kamera", "RPi"), ("sahte_lamba", "Sahte"),
                              ("sahte_fan", "Fan"), ("kayitsiz_ornek", "") };
            var w = new World3D();
            w.SetQrCodes(four); w.Layout(Vp); w.Camera.Reset();
            w.SetQrCodes(six);                                                         // two IoT devices announce themselves later
            Assert.True(w.Camera.AtHome);
            Assert.True(w.Camera.Position.Z > Camera3D.StartPosition.Z);
            foreach (var d in w.Devices) Assert.True(w.ProjectQr(d, out var tl, out _, out var br, out _) && Vp.Contains(tl) && Vp.Contains(br), d.Qr);

            var moved = new World3D();
            moved.SetQrCodes(four); moved.Layout(Vp); moved.Camera.Reset();
            moved.Camera.Move(0.1f, 1, 0, 0, 0, false);                                // the user walked
            var at = moved.Camera.Position;
            moved.SetQrCodes(six);
            Assert.Equal(at, moved.Camera.Position);                                   // not yanked back
            Assert.False(moved.Camera.AtHome);
        }

        [Fact]
        public void NarrowWindowMovesTheStartBack()
        {
            var w = MakeWorld();
            var wide = w.Camera.Home;
            w.Layout(new Viewport(0, 30, 800, 690));                                   // narrower than 16:9
            Assert.True(w.Camera.AtHome);
            Assert.True(w.Camera.Home.Z > wide.Z);
            foreach (var d in w.Devices)
                Assert.True(w.ProjectQr(d, out var tl, out _, out var br, out _) && w.Viewport.Contains(tl) && w.Viewport.Contains(br), d.Qr);
        }

        [Fact]
        public void QrIsOnlyOnTheFrontOfADevice()
        {
            var w = MakeWorld();
            w.Camera.Position = new Vector3(0, 1.6f, -4f);
            w.Camera.Yaw = MathF.PI;                                                   // behind the table, facing it
            Assert.False(w.ProjectQr(w.Devices[0], out _, out _, out _, out _));
        }

        [Fact]
        public void SameCodesKeepTheRoomNewCodesRebuildIt()
        {
            var w = MakeWorld();
            int v = w.Version;
            float table = w.TableHalfWidth;
            w.SetQrCodes(new[] { ("masa_lambasi", "Lamba"), ("kpi5_kamera", "Pi 5"), ("rpi_kamera", "RPi"), ("kayitsiz_ornek", "") });
            Assert.Equal(v, w.Version);                                                 // same codes: no rescan needed
            Assert.Equal("Lamba", w.Devices[0].Label);
            w.SetQrCodes(new[] { ("masa_lambasi", "Lamba"), ("kpi5_kamera", "Pi 5"), ("rpi_kamera", "RPi"), ("sahte_lamba", "Sahte lamba"), ("kayitsiz_ornek", "") });
            Assert.NotEqual(v, w.Version);
            Assert.Equal(5, w.Devices.Count);
            Assert.True(w.TableHalfWidth > table);                                      // the table grows with the devices
            Assert.Equal(0f, (w.Devices[0].Center.X + w.Devices[^1].Center.X) / 2f, 3); // centred in front of the viewer
        }
    }
}
