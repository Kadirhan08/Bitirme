using System;
using System.Collections.Generic;
using System.Numerics;
using SDL;
using VrCommand.Desktop.Video;
using ZXing;
using ZXing.QrCode;
using static SDL.SDL3;

namespace VrCommand.Desktop.Scene
{
    /// <summary>
    /// The emulated headset passthrough (built-in camera "demo_qr"): a small room with a table, and on it one
    /// device per QR code (every vr_command.json object, approved IoT devices that announce a QR, and one
    /// unregistered sample). Each device carries its QR code on the front, like a sticker on a real device.
    /// <para>
    /// As in the Unity app, the QR codes are found by scanning the picture the user sees: the app reads the
    /// rendered room back and hands it to the same ZXing scanner as a camera frame. So this class is also the
    /// <see cref="IPictureView"/> for that picture: image pixels are the viewport's pixels.
    /// </para>
    /// </summary>
    public sealed unsafe class World3D : IPictureView, IDisposable
    {
        public readonly Camera3D Camera = new Camera3D();
        public Viewport Viewport { get; private set; } = new Viewport(0, 0, 1280, 720);

        public sealed class Device
        {
            public string Qr = "", Label = "";
            public Vector3 Min, Max;        // the device's box
            public Vector3 QrCenter;        // centre of the QR sticker on the front (+Z) face
            public Vector4 Color;
            internal SDL_Texture* Texture;
            public Vector3 Center => (Min + Max) * 0.5f;
        }

        public readonly List<Device> Devices = new List<Device>();
        /// <summary>Changes whenever the devices change (the app rescans the room then).</summary>
        public int Version { get; private set; }

        // Room layout (metres). The viewer starts at Camera3D.StartPosition looking at the table.
        public const float TableTop = 0.76f, TableFrontZ = -0.95f, TableBackZ = -1.55f;
        public const float DeviceWidth = 0.40f, DeviceHeight = 0.42f, DeviceDepth = 0.16f, DeviceSpacing = 0.70f;
        public const float DeviceFrontZ = -1.08f;
        /// <summary>Side of the QR sticker, quiet zone included.</summary>
        public const float QrSize = 0.36f;
        public const int QrMargin = 2;   // modules of white border around the code (QR "quiet zone")

        static readonly Vector4 SkyTop = Rgb(0x0f, 0x14, 0x1f), SkyHorizon = Rgb(0x3a, 0x48, 0x5e);
        static readonly Vector4 FloorA = Rgb(0x2b, 0x31, 0x3b), FloorB = Rgb(0x33, 0x3a, 0x45);
        static readonly Vector4 Pillar = Rgb(0x7d, 0x86, 0x93), Table = Rgb(0x6b, 0x4f, 0x37), Unregistered = Rgb(0x8a, 0x8f, 0x99);
        static readonly Vector3 LightDir = Vector3.Normalize(new Vector3(-0.4f, 0.9f, 0.5f));
        const float FogStart = 6f, FogEnd = 26f, FloorExtent = 20f;
        static readonly Vector4[] Palette = { Rgb(0x3d, 0x8b, 0xff), Rgb(0x2e, 0xc4, 0x8f), Rgb(0xff, 0x7a, 0x3d), Rgb(0xc2, 0x6b, 0xff), Rgb(0xff, 0x5d, 0x73) };

        static Vector4 Rgb(int r, int g, int b) => new Vector4(r / 255f, g / 255f, b / 255f, 1f);

        // Draw order bookkeeping, reused every frame (no per-frame allocations: this runs at 30–60 fps on weak machines too).
        enum ItemKind : byte { Table, Pillar }
        struct Item { public float Dist; public ItemKind Kind; public int Index; }
        readonly Item[] items = new Item[1 + 4];
        static readonly Vector3[] PillarCentres = { new Vector3(-6, 1.5f, -9), new Vector3(-6, 1.5f, 5), new Vector3(6, 1.5f, -9), new Vector3(6, 1.5f, 5) };
        static readonly Vector3 PillarHalf = new Vector3(0.25f, 1.5f, 0.25f);
        static readonly Comparison<Item> FarFirst = (a, b) => b.Dist.CompareTo(a.Dist);
        readonly List<Device> sorted = new List<Device>();
        readonly Comparison<Device> deviceFarFirst;
        readonly List<IntPtr> retired = new List<IntPtr>();
        readonly Vert[] face = new Vert[4];

        public World3D()
        {
            deviceFarFirst = (a, b) => Dist(b.Center).CompareTo(Dist(a.Center));
        }

        public float TableHalfWidth => Math.Max(0.7f, Devices.Count * DeviceSpacing * 0.5f + 0.15f);

        /// <summary>
        /// Puts one device per QR code on the table, in order. Does nothing if the codes are the same as now
        /// (labels may still be updated), so it can be called whenever the source lists might have changed.
        /// </summary>
        public void SetQrCodes(IReadOnlyList<(string qr, string label)> codes)
        {
            bool same = codes.Count == Devices.Count;
            for (int i = 0; same && i < codes.Count; i++) same = codes[i].qr == Devices[i].Qr;
            if (same)
            {
                for (int i = 0; i < codes.Count; i++) Devices[i].Label = codes[i].label ?? "";
                return;
            }
            foreach (var d in Devices) if (d.Texture != null) retired.Add((IntPtr)d.Texture);   // destroyed on the render thread
            Devices.Clear();
            int n = codes.Count;
            for (int i = 0; i < n; i++)
            {
                float x = (i - (n - 1) * 0.5f) * DeviceSpacing;
                var min = new Vector3(x - DeviceWidth / 2, TableTop, DeviceFrontZ - DeviceDepth);
                var max = new Vector3(x + DeviceWidth / 2, TableTop + DeviceHeight, DeviceFrontZ);
                bool registered = !string.IsNullOrEmpty(codes[i].label);
                Devices.Add(new Device
                {
                    Qr = codes[i].qr, Label = codes[i].label ?? "", Min = min, Max = max,
                    QrCenter = new Vector3(x, TableTop + DeviceHeight * 0.5f, DeviceFrontZ + 0.002f),
                    Color = registered ? Palette[i % Palette.Length] : Unregistered,
                });
            }
            Version++;
            bool wasHome = Camera.AtHome;
            PlaceHome();
            if (wasHome) Camera.Reset();   // e.g. an IoT device announced itself after start: keep the whole row in view
        }

        float homeAspect = 16f / 9f;   // viewport aspect the start position was computed for

        /// <summary>
        /// Sets the start position (Camera.Home) far enough back that the whole row of devices fits in the view
        /// (at the last viewport's aspect ratio), and the start pitch so the row sits a little below the centre.
        /// Callers move the viewer there only if they had not moved yet; the C key always goes there.
        /// </summary>
        void PlaceHome()
        {
            float halfRow = Math.Max(0, Devices.Count - 1) * DeviceSpacing * 0.5f + DeviceWidth * 0.5f + 0.05f;
            float tanHalfH = MathF.Tan(Camera.FovY * 0.5f) * homeAspect;
            float dist = Math.Max(Camera3D.StartPosition.Z - DeviceFrontZ, halfRow / (tanHalfH * 0.9f));
            Camera.Home = new Vector3(0f, Camera3D.EyeHeight, DeviceFrontZ + dist);
            float drop = Camera3D.EyeHeight - (TableTop + DeviceHeight * 0.5f);
            Camera.HomePitch = -0.8f * MathF.Atan2(drop, dist);
        }

        // ------------------------------------------------------------------ picture mapping

        /// <summary>The picture is the rendered viewport, so image pixels are viewport pixels.</summary>
        public bool WindowToImage(Vector2 window, out Vector2 image)
        {
            image = window - new Vector2(Viewport.X, Viewport.Y);
            return Viewport.Contains(window);
        }

        /// <summary>Always maps (also just outside the viewport, e.g. a padded outline corner); drawing clips it.</summary>
        public bool ImageToWindow(Vector2 image, out Vector2 window)
        {
            window = image + new Vector2(Viewport.X, Viewport.Y);
            return true;
        }

        /// <summary>The four corners of a device's QR sticker in window pixels (false if not fully in front of the viewer).</summary>
        public bool ProjectQr(Device d, out Vector2 topLeft, out Vector2 topRight, out Vector2 bottomRight, out Vector2 bottomLeft)
        {
            float h = QrSize / 2;
            var c = d.QrCenter;
            bool ok = Camera.Project(c + new Vector3(-h, h, 0), Viewport, out topLeft);
            ok &= Camera.Project(c + new Vector3(h, h, 0), Viewport, out topRight);
            ok &= Camera.Project(c + new Vector3(h, -h, 0), Viewport, out bottomRight);
            ok &= Camera.Project(c + new Vector3(-h, -h, 0), Viewport, out bottomLeft);
            return ok && Camera.Position.Z > c.Z;
        }

        // ------------------------------------------------------------------ drawing

        public void Layout(Viewport vp)
        {
            Viewport = vp;
            float aspect = vp.W / Math.Max(1f, vp.H);
            if (MathF.Abs(aspect - homeAspect) > 0.01f)   // window resized: the row may no longer fit from there
            {
                bool wasHome = Camera.AtHome;
                homeAspect = aspect;
                PlaceHome();
                if (wasHome) Camera.Reset();
            }
        }

        // Unity's default procedural skybox, roughly: what the headset shows around the camera panel when
        // GazeOnCameraFeed.immersive is off (the eye cameras clear to the skybox; apart from the world-space gaze
        // canvases MainScene has nothing else to see there).
        static readonly Vector4 UnitySkyTop = Rgb(0x5a, 0x78, 0xa5), UnitySkyHorizon = Rgb(0xbe, 0xc6, 0xd0);
        static readonly Vector4 UnityGroundHorizon = Rgb(0x6e, 0x6a, 0x66), UnityGround = Rgb(0x4a, 0x47, 0x44);

        /// <summary>
        /// Only the skybox, following the head: the background of the non-immersive camera panel. Coloured by
        /// elevation like Unity's procedural sky (soft horizon, darker towards the zenith and nadir), drawn as
        /// horizontal bands; with no head roll, rows of the screen are lines of equal elevation (nearly).
        /// </summary>
        public void DrawSkybox(Renderer3D r)
        {
            var vp = Viewport;
            r.Begin(Camera, vp);
            const int bands = 24;
            float focalPx = Camera.Focal * vp.H * 0.5f, cy = vp.Y + vp.H * 0.5f;
            Vector4 ColourAt(float y)
            {
                float e = Camera.Pitch + MathF.Atan((cy - y) / focalPx);   // elevation of this screen row
                if (e >= 0) return Vector4.Lerp(UnitySkyHorizon, UnitySkyTop, Smooth(e / 0.9f));
                float g = Smooth(-e / 0.5f);
                var ground = Vector4.Lerp(UnityGroundHorizon, UnityGround, g);
                return Vector4.Lerp(UnitySkyHorizon, ground, Smooth(-e / 0.03f));   // soft horizon line
            }
            for (int i = 0; i < bands; i++)
            {
                float y0 = vp.Y + vp.H * i / bands, y1 = vp.Y + vp.H * (i + 1) / bands;
                r.ScreenQuad(new Vector2(vp.X, y0), new Vector2(vp.X + vp.W, y1), ColourAt(y0), ColourAt(y1));
            }
            r.End();
        }

        static float Smooth(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }

        /// <summary>Sky gradient down to the horizon line (which moves with the pitch), ground gradient below it.</summary>
        void Horizon(Renderer3D r, Vector4 skyTop, Vector4 skyHorizon, Vector4 groundHorizon, Vector4 ground)
        {
            var vp = Viewport;
            var horizonPoint = Camera.Position + Camera.FlatForward * 1000f;
            float horizonY = Camera.Project(horizonPoint, vp, out var hp) ? hp.Y : (Camera.Pitch > 0 ? vp.Y + vp.H : vp.Y);
            horizonY = Math.Clamp(horizonY, vp.Y, vp.Y + vp.H);
            if (horizonY > vp.Y) r.ScreenQuad(new Vector2(vp.X, vp.Y), new Vector2(vp.X + vp.W, horizonY), skyTop, skyHorizon);
            if (horizonY < vp.Y + vp.H) r.ScreenQuad(new Vector2(vp.X, horizonY), new Vector2(vp.X + vp.W, vp.Y + vp.H), groundHorizon, ground);
        }

        public void Draw(Renderer3D r)
        {
            foreach (var t in retired) SDL_DestroyTexture((SDL_Texture*)t);
            retired.Clear();

            r.Begin(Camera, Viewport);
            Horizon(r, SkyTop, SkyHorizon, SkyHorizon, SkyHorizon);

            DrawFloor(r);

            // Everything standing on the floor, back to front by distance (convex pieces, so this is enough).
            items[0] = new Item { Kind = ItemKind.Table, Dist = Dist(new Vector3(0, TableTop, (TableFrontZ + TableBackZ) * 0.5f)) };
            for (int i = 0; i < PillarCentres.Length; i++)
                items[1 + i] = new Item { Kind = ItemKind.Pillar, Index = i, Dist = Dist(PillarCentres[i]) };
            Array.Sort(items, FarFirst);
            foreach (var it in items)
            {
                if (it.Kind == ItemKind.Table) DrawTable(r);
                else Box(r, PillarCentres[it.Index] - PillarHalf, PillarCentres[it.Index] + PillarHalf, Pillar);
            }
            r.End();
        }

        float Dist(Vector3 p) => Vector3.Distance(p, Camera.Position);

        Vector4 Fog(Vector4 c, Vector3 p)
        {
            float f = Math.Clamp((Dist(p) - FogStart) / (FogEnd - FogStart), 0f, 1f);
            return Vector4.Lerp(c, SkyHorizon, f);
        }

        void DrawFloor(Renderer3D r)
        {
            var q = face;
            for (int ix = -(int)FloorExtent; ix < FloorExtent; ix++)
                for (int iz = -(int)FloorExtent; iz < FloorExtent; iz++)
                {
                    var c = ((ix + iz) & 1) == 0 ? FloorA : FloorB;
                    var centre = new Vector3(ix + 0.5f, 0, iz + 0.5f);
                    if (Vector3.Dot(centre - Camera.Position, Camera.FlatForward) < -2f) continue;   // well behind the viewer
                    var col = Fog(c, centre);
                    q[0] = new Vert(new Vector3(ix, 0, iz), default, col);
                    q[1] = new Vert(new Vector3(ix, 0, iz + 1), default, col);
                    q[2] = new Vert(new Vector3(ix + 1, 0, iz + 1), default, col);
                    q[3] = new Vert(new Vector3(ix + 1, 0, iz), default, col);
                    r.Polygon(q);
                }
        }

        void DrawTable(Renderer3D r)
        {
            float hw = TableHalfWidth;
            // No depth buffer: legs first, then the top over them, then the devices on top. The eye is always
            // above the table (fixed eye height), so this order is always right.
            var leg = Table * 0.8f + new Vector4(0, 0, 0, 0.2f);
            for (int i = 0; i < 4; i++)
            {
                float x = i < 2 ? -hw + 0.1f : hw - 0.1f, z = (i & 1) == 0 ? TableBackZ + 0.1f : TableFrontZ - 0.1f;
                Box(r, new Vector3(x - 0.04f, 0, z - 0.04f), new Vector3(x + 0.04f, TableTop - 0.04f, z + 0.04f), leg);
            }
            Box(r, new Vector3(-hw, TableTop - 0.04f, TableBackZ), new Vector3(hw, TableTop, TableFrontZ), Table);
            sorted.Clear();
            sorted.AddRange(Devices);
            sorted.Sort(deviceFarFirst);
            foreach (var d in sorted)
            {
                Box(r, d.Min, d.Max, d.Color);
                DrawQr(r, d);
            }
        }

        void DrawQr(Renderer3D r, Device d)
        {
            if (Camera.Position.Z <= d.QrCenter.Z) return;   // only the front face carries the code
            if (d.Texture == null) d.Texture = CreateQrTexture(r.Sdl, d.Qr);
            if (d.Texture == null) return;
            // SDL maps textures affinely per triangle: under perspective (looking down at the table) one quad would
            // bend the module grid along its diagonal, enough to make ZXing fail. Small cells keep it straight.
            // Neighbouring cells overlap slightly (positions and texture coordinates together, so the picture stays
            // continuous): SDL's software rasterizer leaves hairline gaps between triangles that share an edge.
            const int cells = 6;
            const float overlap = 0.004f;
            var tl = d.QrCenter + new Vector3(-QrSize / 2, QrSize / 2, 0);
            var q = face;
            var white = Vector4.One;
            for (int j = 0; j < cells; j++)
                for (int i = 0; i < cells; i++)
                {
                    float u0 = Math.Max(0f, (float)i / cells - overlap), u1 = Math.Min(1f, (float)(i + 1) / cells + overlap);
                    float v0 = Math.Max(0f, (float)j / cells - overlap), v1 = Math.Min(1f, (float)(j + 1) / cells + overlap);
                    q[0] = new Vert(tl + new Vector3(u0 * QrSize, -v0 * QrSize, 0), new Vector2(u0, v0), white);
                    q[1] = new Vert(tl + new Vector3(u0 * QrSize, -v1 * QrSize, 0), new Vector2(u0, v1), white);
                    q[2] = new Vert(tl + new Vector3(u1 * QrSize, -v1 * QrSize, 0), new Vector2(u1, v1), white);
                    q[3] = new Vert(tl + new Vector3(u1 * QrSize, -v0 * QrSize, 0), new Vector2(u1, v0), white);
                    r.Polygon(q, d.Texture);
                }
        }

        /// <summary>
        /// The QR code's modules (quiet zone included), one cell per module. At least version 2: version 1 has no
        /// alignment pattern, and without it ZXing cannot undo the perspective of a code seen from above (a device
        /// on a table), so it reads none of them from the start position. Longer texts get a larger version.
        /// </summary>
        public static bool[,] QrModules(string text)
        {
            var writer = new QRCodeWriter();
            var hints = new Dictionary<EncodeHintType, object> { [EncodeHintType.MARGIN] = QrMargin, [EncodeHintType.QR_VERSION] = 2 };
            ZXing.Common.BitMatrix m;
            try { m = writer.encode(text, BarcodeFormat.QR_CODE, 0, 0, hints); }
            catch (WriterException)   // too long for version 2
            {
                hints.Remove(EncodeHintType.QR_VERSION);
                m = writer.encode(text, BarcodeFormat.QR_CODE, 0, 0, hints);
            }
            var cells = new bool[m.Width, m.Height];
            for (int y = 0; y < m.Height; y++)
                for (int x = 0; x < m.Width; x++) cells[x, y] = m[x, y];
            return cells;
        }

        /// <summary>QR code as a texture with one texel per module (sampled with nearest filtering, so edges stay sharp).</summary>
        static SDL_Texture* CreateQrTexture(SDL_Renderer* renderer, string text)
        {
            bool[,] cells;
            try { cells = QrModules(text); }
            catch (Exception e) { Util.Log.Warn($"[3B] QR üretilemedi ({text}): {e.Message}"); return null; }
            int w = cells.GetLength(0), h = cells.GetLength(1);
            var px = new uint[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) px[y * w + x] = cells[x, y] ? 0xFF141414u : 0xFFF4F4F4u;
            var tex = SDL_CreateTexture(renderer, SDL_PixelFormat.SDL_PIXELFORMAT_XRGB8888, SDL_TextureAccess.SDL_TEXTUREACCESS_STATIC, w, h);
            if (tex == null) return null;
            SDL_SetTextureScaleMode(tex, SDL_ScaleMode.SDL_SCALEMODE_NEAREST);
            fixed (uint* p = px) SDL_UpdateTexture(tex, null, (IntPtr)p, w * 4);
            return tex;
        }

        /// <summary>Axis-aligned box with simple directional shading; back faces are skipped.</summary>
        void Box(Renderer3D r, Vector3 min, Vector3 max, Vector4 color)
        {
            var q = face;
            var eye = Camera.Position;
            void Face(Vector3 n, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                if (Vector3.Dot(n, eye - a) <= 0) return;
                float shade = 0.55f + 0.45f * MathF.Max(0f, Vector3.Dot(n, LightDir));
                var col = Fog(new Vector4(color.X * shade, color.Y * shade, color.Z * shade, color.W), (a + c) * 0.5f);
                q[0] = new Vert(a, default, col); q[1] = new Vert(b, default, col);
                q[2] = new Vert(c, default, col); q[3] = new Vert(d, default, col);
                r.Polygon(q);
            }
            Vector3 P(float x, float y, float z) => new Vector3(x, y, z);
            float x0 = min.X, y0 = min.Y, z0 = min.Z, x1 = max.X, y1 = max.Y, z1 = max.Z;
            Face(Vector3.UnitY, P(x0, y1, z0), P(x0, y1, z1), P(x1, y1, z1), P(x1, y1, z0));
            Face(-Vector3.UnitY, P(x0, y0, z0), P(x1, y0, z0), P(x1, y0, z1), P(x0, y0, z1));
            Face(Vector3.UnitZ, P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1));
            Face(-Vector3.UnitZ, P(x0, y0, z0), P(x0, y1, z0), P(x1, y1, z0), P(x1, y0, z0));
            Face(Vector3.UnitX, P(x1, y0, z0), P(x1, y1, z0), P(x1, y1, z1), P(x1, y0, z1));
            Face(-Vector3.UnitX, P(x0, y0, z0), P(x0, y0, z1), P(x0, y1, z1), P(x0, y1, z0));
        }

        /// <summary>Frees the QR textures (call while the renderer still exists).</summary>
        public void Dispose()
        {
            foreach (var t in retired) SDL_DestroyTexture((SDL_Texture*)t);
            retired.Clear();
            foreach (var d in Devices) if (d.Texture != null) { SDL_DestroyTexture(d.Texture); d.Texture = null; }
        }
    }
}
