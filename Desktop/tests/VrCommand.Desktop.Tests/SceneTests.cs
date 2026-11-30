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
            var cam = new Camera3D();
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
            Assert.InRange(cam.Pitch, 0.1f * Camera3D.LookRate - 1e-4f, 0.1f * Camera3D.LookRate + 1e-4f);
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
        static World3D MakeWorld()
        {
            var w = new World3D();
            w.SetObjects(new[] { new ObjectEntry { qr = "masa_lambasi", name = "Masa lambası" }, new ObjectEntry { qr = "kpi5_kamera", name = "Pi 5" } });
            w.Layout(new Viewport(0, 30, 1280, 690), 1280, 720, "test");
            return w;
        }

        [Fact]
        public void ScreenPixelsRoundTripThroughTheView()
        {
            var w = MakeWorld();
            foreach (var img in new[] { new Vector2(640, 360), new Vector2(100, 80), new Vector2(1200, 700) })
            {
                Assert.True(w.ImageToWindow(img, out var win));
                Assert.True(w.WindowToImage(win, out var back));
                Assert.True(Vector2.Distance(img, back) < 1.5f, $"{img} → {win} → {back}");
            }
        }

        [Fact]
        public void PictureIsNotHitFromBehindOrOffScreen()
        {
            var w = MakeWorld();
            Assert.False(w.WindowToImage(new Vector2(5, 700), out _));                 // floor, not the screen
            w.Camera.Position = new Vector3(0, 1.6f, -6f);
            w.Camera.Yaw = MathF.PI;                                                   // behind the screen, facing it
            w.Layout(new Viewport(0, 30, 1280, 690), 1280, 720, "test");
            Assert.False(w.WindowToImage(new Vector2(640, 375), out _));
        }

        [Fact]
        public void PropsCanBePickedAndAreLabelled()
        {
            var w = MakeWorld();
            var prop = w.Props[0];
            Assert.True(w.Camera.Project(prop.Center, w.Viewport, out var at));
            Assert.Same(prop, w.PickProp(at));
            Assert.Null(w.PickProp(new Vector2(640, 100)));                            // sky
            Assert.Contains(w.Labels, l => l.text == "Masa lambası");
        }
    }
}
