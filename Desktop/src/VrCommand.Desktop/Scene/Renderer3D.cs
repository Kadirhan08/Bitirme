using System;
using System.Numerics;
using SDL;
using static SDL.SDL3;

namespace VrCommand.Desktop.Scene
{
    /// <summary>A polygon corner: world (or view) position, texture coordinate, colour.</summary>
    public struct Vert
    {
        public Vector3 P;
        public Vector2 UV;
        public Vector4 C;
        public Vert(Vector3 p, Vector2 uv, Vector4 c) { P = p; UV = uv; C = c; }
        public static Vert Lerp(in Vert a, in Vert b, float t) =>
            new Vert(Vector3.Lerp(a.P, b.P, t), Vector2.Lerp(a.UV, b.UV, t), Vector4.Lerp(a.C, b.C, t));
    }

    /// <summary>
    /// Minimal software 3D on top of SDL's 2D renderer: transform to view space, clip against the near plane,
    /// project, and hand triangles to SDL_RenderGeometry (GPU-drawn by SDL's backend, e.g. OpenGL ES on a Pi).
    /// No depth buffer: callers draw back to front. Texture mapping is affine per triangle, so large textured
    /// surfaces are subdivided to keep the perspective error invisible.
    /// </summary>
    public sealed unsafe class Renderer3D
    {
        readonly SDL_Renderer* renderer;
        SDL_Vertex[] batch = new SDL_Vertex[4096];
        int count;
        SDL_Texture* batchTexture;
        readonly Vert[] clipA = new Vert[16], clipB = new Vert[16];

        public Camera3D Camera;
        public Viewport Viewport;
        Matrix4x4 view;
        float focal;
        public int TrianglesDrawn { get; private set; }

        public Renderer3D(SDL_Renderer* renderer) { this.renderer = renderer; }

        public SDL_Renderer* Sdl => renderer;

        public void Begin(Camera3D camera, Viewport vp)
        {
            Camera = camera; Viewport = vp;
            view = camera.View; focal = camera.Focal;
            count = 0; batchTexture = null; TrianglesDrawn = 0;
            var clip = new SDL_Rect { x = (int)vp.X, y = (int)vp.Y, w = (int)vp.W, h = (int)vp.H };
            SDL_SetRenderClipRect(renderer, &clip);
        }

        public void End()
        {
            Flush();
            SDL_SetRenderClipRect(renderer, null);
        }

        /// <summary>Clips a convex view-space polygon to z ≤ -near (Sutherland–Hodgman). Returns the new count.</summary>
        public static int ClipNear(ReadOnlySpan<Vert> input, Span<Vert> output, float near)
        {
            int n = 0;
            for (int i = 0; i < input.Length; i++)
            {
                ref readonly Vert a = ref input[i];
                ref readonly Vert b = ref input[(i + 1) % input.Length];
                bool aIn = a.P.Z <= -near, bIn = b.P.Z <= -near;
                if (aIn && n < output.Length) output[n++] = a;
                if (aIn != bIn && n < output.Length)
                {
                    float t = (-near - a.P.Z) / (b.P.Z - a.P.Z);
                    output[n++] = Vert.Lerp(a, b, t);
                }
            }
            return n;
        }

        /// <summary>Draws one convex world-space polygon (3–8 corners) with an optional texture.</summary>
        public void Polygon(ReadOnlySpan<Vert> world, SDL_Texture* texture = null)
        {
            int n = Math.Min(world.Length, 8);
            bool anyFront = false;
            for (int i = 0; i < n; i++)
            {
                var v = world[i];
                v.P = Vector3.Transform(v.P, view);
                clipA[i] = v;
                if (v.P.Z <= -Camera.Near) anyFront = true;
            }
            if (!anyFront) return;
            int m = ClipNear(clipA.AsSpan(0, n), clipB, Camera.Near);
            if (m < 3) return;
            if (texture != batchTexture) { Flush(); batchTexture = texture; }
            if (count + (m - 2) * 3 > batch.Length) { Flush(); batchTexture = texture; }
            var p0 = ToVertex(clipB[0]);
            var prev = ToVertex(clipB[1]);
            for (int i = 2; i < m; i++)
            {
                var cur = ToVertex(clipB[i]);
                batch[count++] = p0; batch[count++] = prev; batch[count++] = cur;
                prev = cur;
                TrianglesDrawn++;
            }
        }

        SDL_Vertex ToVertex(in Vert v)
        {
            var s = Camera3D.ViewToScreen(v.P, focal, Viewport);
            return new SDL_Vertex
            {
                position = new SDL_FPoint { x = s.X, y = s.Y },
                color = new SDL_FColor { r = v.C.X, g = v.C.Y, b = v.C.Z, a = v.C.W },
                tex_coord = new SDL_FPoint { x = v.UV.X, y = v.UV.Y },
            };
        }

        public void Flush()
        {
            if (count == 0) return;
            fixed (SDL_Vertex* p = batch) SDL_RenderGeometry(renderer, batchTexture, p, count, null, 0);
            count = 0;
        }

        /// <summary>Screen-space quad (no projection), e.g. the sky gradient behind everything.</summary>
        public void ScreenQuad(Vector2 min, Vector2 max, Vector4 top, Vector4 bottom)
        {
            Flush();
            SDL_Vertex V(float x, float y, Vector4 c) => new SDL_Vertex
            {
                position = new SDL_FPoint { x = x, y = y },
                color = new SDL_FColor { r = c.X, g = c.Y, b = c.Z, a = c.W },
            };
            var q = stackalloc SDL_Vertex[6];
            q[0] = V(min.X, min.Y, top); q[1] = V(max.X, min.Y, top); q[2] = V(max.X, max.Y, bottom);
            q[3] = V(min.X, min.Y, top); q[4] = V(max.X, max.Y, bottom); q[5] = V(min.X, max.Y, bottom);
            SDL_RenderGeometry(renderer, null, q, 6, null, 0);
        }
    }
}
