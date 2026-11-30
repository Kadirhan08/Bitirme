using System;
using System.Collections.Generic;
using System.Numerics;
using SDL;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Video;

namespace VrCommand.Desktop.Scene
{
    /// <summary>
    /// The 3D room shown instead of the flat picture: floor, sky, a large screen showing the active camera
    /// (like the Unity app's camera panel), and one cube per vr_command.json object on a table, which can be
    /// selected directly — the desktop stand-in for looking at a device in VR.
    /// </summary>
    public sealed unsafe class World3D : IPictureView
    {
        public readonly Camera3D Camera = new Camera3D();
        public Viewport Viewport { get; private set; } = new Viewport(0, 0, 1280, 720);

        // The video screen: centre, width; height follows the picture's aspect ratio.
        public static readonly Vector3 ScreenCenter = new Vector3(0f, 1.75f, -3f);
        public const float ScreenWidth = 3.2f;
        float screenHeight = ScreenWidth * 9f / 16f;
        int imageW = 1280, imageH = 720;

        public sealed class Prop
        {
            public string Label = "";
            public ObjectEntry Entry;
            public Vector3 Min, Max;
            public Vector4 Color;
            public Vector3 Center => (Min + Max) * 0.5f;
        }

        public readonly List<Prop> Props = new List<Prop>();
        public Prop Hovered;
        public readonly List<(Vector2 pos, string text, bool hot)> Labels = new List<(Vector2, string, bool)>();

        static readonly Vector4 SkyTop = Rgb(0x0f, 0x14, 0x1f), SkyHorizon = Rgb(0x3a, 0x48, 0x5e);
        static readonly Vector4 FloorA = Rgb(0x2b, 0x31, 0x3b), FloorB = Rgb(0x33, 0x3a, 0x45);
        static readonly Vector4 FrameColor = Rgb(0x16, 0x18, 0x1c), Pillar = Rgb(0x7d, 0x86, 0x93), Table = Rgb(0x6b, 0x4f, 0x37);
        static readonly Vector4 ScreenOff = Rgb(0x0b, 0x0c, 0x0e), Highlight = Rgb(0xff, 0xd9, 0x40);
        static readonly Vector3 LightDir = Vector3.Normalize(new Vector3(-0.4f, 0.9f, 0.5f));
        const float FogStart = 6f, FogEnd = 26f, FloorExtent = 20f;
        static readonly Vector3 TableMin = new Vector3(2.0f, 0.74f, -3.1f), TableMax = new Vector3(3.6f, 0.82f, -2.4f);

        static Vector4 Rgb(int r, int g, int b) => new Vector4(r / 255f, g / 255f, b / 255f, 1f);

        // Draw order bookkeeping, reused every frame (no per-frame allocations: this runs at 30–60 fps on a Pi).
        enum ItemKind : byte { Screen, Table, Pillar }
        struct Item { public float Dist; public ItemKind Kind; public int Index; }
        readonly Item[] items = new Item[2 + 4];
        static readonly Vector3[] PillarCentres = { new Vector3(-6, 1.5f, -9), new Vector3(-6, 1.5f, 5), new Vector3(6, 1.5f, -9), new Vector3(6, 1.5f, 5) };
        static readonly Vector3 PillarHalf = new Vector3(0.25f, 1.5f, 0.25f);
        static readonly Comparison<Item> FarFirst = (a, b) => b.Dist.CompareTo(a.Dist);
        readonly List<Prop> sortedProps = new List<Prop>();
        readonly Comparison<Prop> propFarFirst;

        public World3D()
        {
            propFarFirst = (a, b) => Dist(b.Center).CompareTo(Dist(a.Center));
        }

        public Vector2 ImageCenter => new Vector2(imageW * 0.5f, imageH * 0.5f);

        public void SetObjects(IEnumerable<ObjectEntry> objects)
        {
            Props.Clear();
            int i = 0;
            var palette = new[] { Rgb(0x3d, 0x8b, 0xff), Rgb(0x2e, 0xc4, 0x8f), Rgb(0xff, 0x7a, 0x3d), Rgb(0xc2, 0x6b, 0xff), Rgb(0xff, 0x5d, 0x73) };
            foreach (var o in objects)
            {
                float x = 2.3f + 0.45f * i;      // in a row along the table, to the right of the screen
                Props.Add(new Prop
                {
                    Label = o.DisplayName, Entry = o, Color = palette[i % palette.Length],
                    Min = new Vector3(x - 0.15f, 0.82f, -2.9f), Max = new Vector3(x + 0.15f, 1.12f, -2.6f),
                });
                i++;
            }
        }

        // ------------------------------------------------------------------ picture mapping

        Vector3 ScreenTopLeft => ScreenCenter + new Vector3(-ScreenWidth / 2f, screenHeight / 2f, 0.01f);

        public bool WindowToImage(Vector2 window, out Vector2 image)
        {
            image = default;
            if (!Viewport.Contains(window)) return false;
            var ray = Camera.RayThrough(window, Viewport);
            float t = ray.HitPlane(ScreenTopLeft, Vector3.UnitZ);
            if (float.IsNaN(t) || ray.Origin.Z < ScreenTopLeft.Z) return false;   // only the front face shows the picture
            var local = ray.Origin + ray.Dir * t - ScreenTopLeft;
            float u = local.X / ScreenWidth, v = -local.Y / screenHeight;
            if (u < 0 || u > 1 || v < 0 || v > 1) return false;
            image = new Vector2(u * imageW, v * imageH);
            return true;
        }

        public bool ImageToWindow(Vector2 image, out Vector2 window)
        {
            window = default;
            if (Camera.Position.Z <= ScreenTopLeft.Z) return false;   // the picture is only on the front face
            var p = ScreenTopLeft + new Vector3(image.X / imageW * ScreenWidth, -image.Y / imageH * screenHeight, 0.005f);
            return Camera.Project(p, Viewport, out window) && Viewport.Contains(window);
        }

        /// <summary>Distance along the ray to the screen (frame included, either side), or NaN if it misses.</summary>
        float HitScreen(Ray ray)
        {
            float t = ray.HitPlane(ScreenCenter, Vector3.UnitZ);
            if (float.IsNaN(t)) return t;
            var h = ray.Origin + ray.Dir * t - ScreenCenter;
            return MathF.Abs(h.X) <= ScreenWidth / 2f + 0.06f && MathF.Abs(h.Y) <= screenHeight / 2f + 0.06f ? t : float.NaN;
        }

        /// <summary>The prop under a window point, if it is nearer than the screen.</summary>
        public Prop PickProp(Vector2 window)
        {
            if (!Viewport.Contains(window)) return null;
            var ray = Camera.RayThrough(window, Viewport);
            Prop best = null;
            float bestT = float.MaxValue;
            foreach (var p in Props)
            {
                float t = ray.HitBox(p.Min, p.Max);
                if (!float.IsNaN(t) && t < bestT) { bestT = t; best = p; }
            }
            float screenT = HitScreen(ray);
            return best != null && !float.IsNaN(screenT) && screenT < bestT ? null : best;   // the screen hides what is behind it
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Call before building the UI: sets the viewport and picture size, and places the text labels.</summary>
        public void Layout(Viewport vp, int videoW, int videoH, string screenLabel)
        {
            Viewport = vp;
            if (videoW > 0 && videoH > 0) { imageW = videoW; imageH = videoH; screenHeight = ScreenWidth * videoH / videoW; }
            Labels.Clear();
            if (Camera.Project(ScreenTopLeft + new Vector3(ScreenWidth / 2f, 0.18f, 0f), vp, out var lp)) Labels.Add((lp, screenLabel, false));
            foreach (var p in Props)
                if (Camera.Project(p.Center + new Vector3(0, 0.3f, 0), vp, out var pp)) Labels.Add((pp, p.Label, p == Hovered));
        }

        public void Draw(Renderer3D r, SDL_Texture* video)
        {
            var vp = Viewport;
            r.Begin(Camera, vp);

            // Sky: gradient down to the horizon line, which moves with the pitch.
            var horizonPoint = Camera.Position + Camera.FlatForward * 1000f;
            float horizonY = Camera.Project(horizonPoint, vp, out var hp) ? hp.Y : (Camera.Pitch > 0 ? vp.Y + vp.H : vp.Y);
            horizonY = Math.Clamp(horizonY, vp.Y, vp.Y + vp.H);
            if (horizonY > vp.Y) r.ScreenQuad(new Vector2(vp.X, vp.Y), new Vector2(vp.X + vp.W, horizonY), SkyTop, SkyHorizon);
            if (horizonY < vp.Y + vp.H) r.ScreenQuad(new Vector2(vp.X, horizonY), new Vector2(vp.X + vp.W, vp.Y + vp.H), SkyHorizon, SkyHorizon);

            DrawFloor(r);

            // Everything standing on the floor, back to front by distance (convex pieces, so this is enough).
            items[0] = new Item { Kind = ItemKind.Screen, Dist = Dist(ScreenCenter) };
            items[1] = new Item { Kind = ItemKind.Table, Dist = Dist(new Vector3(TableMin.X + TableMax.X, 0.8f, TableMin.Z + TableMax.Z) * 0.5f) };
            for (int i = 0; i < PillarCentres.Length; i++)
                items[2 + i] = new Item { Kind = ItemKind.Pillar, Index = i, Dist = Dist(PillarCentres[i]) };
            Array.Sort(items, FarFirst);
            foreach (var it in items)
            {
                switch (it.Kind)
                {
                    case ItemKind.Screen: DrawScreen(r, video); break;
                    case ItemKind.Table: DrawTable(r); break;
                    default: Box(r, PillarCentres[it.Index] - PillarHalf, PillarCentres[it.Index] + PillarHalf, Pillar); break;
                }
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
            Span<Vert> q = stackalloc Vert[4];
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
            float right = Math.Max(TableMax.X, Props.Count > 0 ? Props[^1].Max.X + 0.15f : 0f);   // grows with the objects
            // No depth buffer: legs first, then the top over them, then the props on top. The eye is always
            // above the table (fixed eye height), so this order is always right.
            var leg = Table * 0.8f + new Vector4(0, 0, 0, 0.2f);
            for (int i = 0; i < 4; i++)
            {
                float x = i < 2 ? TableMin.X + 0.1f : right - 0.1f, z = (i & 1) == 0 ? TableMin.Z + 0.1f : TableMax.Z - 0.1f;
                Box(r, new Vector3(x - 0.04f, 0, z - 0.04f), new Vector3(x + 0.04f, TableMin.Y, z + 0.04f), leg);
            }
            Box(r, TableMin, new Vector3(right, TableMax.Y, TableMax.Z), Table);
            sortedProps.Clear();
            sortedProps.AddRange(Props);
            sortedProps.Sort(propFarFirst);
            foreach (var p in sortedProps) Box(r, p.Min, p.Max, p == Hovered ? Highlight : p.Color);
        }

        void DrawScreen(Renderer3D r, SDL_Texture* video)
        {
            var c = ScreenCenter;
            float hw = ScreenWidth / 2f, hh = screenHeight / 2f;
            Box(r, new Vector3(-0.06f, 0, c.Z - 0.1f), new Vector3(0.06f, c.Y - hh, c.Z - 0.02f), FrameColor);          // stand
            Box(r, new Vector3(-0.45f, 0, c.Z - 0.35f), new Vector3(0.45f, 0.03f, c.Z + 0.25f), FrameColor);               // foot
            Box(r, new Vector3(c.X - hw - 0.06f, c.Y - hh - 0.06f, c.Z - 0.04f), new Vector3(c.X + hw + 0.06f, c.Y + hh + 0.06f, c.Z), FrameColor);
            if (Camera.Position.Z <= c.Z) return;   // looking at the back of the screen
            // The picture, subdivided so the affine texture mapping stays straight under perspective.
            const int nx = 16, ny = 10;
            var tl = ScreenTopLeft;
            Span<Vert> q = stackalloc Vert[4];
            var white = Vector4.One;
            // Neighbouring pieces overlap slightly (positions and texture coordinates together, so the picture stays
            // continuous): SDL's software rasterizer leaves hairline gaps between triangles that share an edge.
            const float overlap = 0.003f;
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    float u0 = Math.Max(0f, (float)i / nx - overlap), u1 = Math.Min(1f, (float)(i + 1) / nx + overlap);
                    float v0 = Math.Max(0f, (float)j / ny - overlap), v1 = Math.Min(1f, (float)(j + 1) / ny + overlap);
                    Vector3 P(float u, float v) => tl + new Vector3(u * ScreenWidth, -v * screenHeight, 0);
                    var col = video != null ? white : ScreenOff;
                    q[0] = new Vert(P(u0, v0), new Vector2(u0, v0), col);
                    q[1] = new Vert(P(u0, v1), new Vector2(u0, v1), col);
                    q[2] = new Vert(P(u1, v1), new Vector2(u1, v1), col);
                    q[3] = new Vert(P(u1, v0), new Vector2(u1, v0), col);
                    r.Polygon(q, video);
                }
        }

        /// <summary>Axis-aligned box with simple directional shading; back faces are skipped.</summary>
        readonly Vert[] boxFace = new Vert[4];

        void Box(Renderer3D r, Vector3 min, Vector3 max, Vector4 color)
        {
            var q = boxFace;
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
    }
}
