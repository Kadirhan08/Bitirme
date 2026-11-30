using System;
using System.Numerics;

namespace VrCommand.Desktop.Scene
{
    /// <summary>
    /// First-person camera in a right-handed world (X right, Y up, -Z forward at yaw 0), metres and radians.
    /// Stands in for the headset: the view moves with the keyboard/mouse instead of head tracking.
    /// </summary>
    public sealed class Camera3D
    {
        public static readonly Vector3 StartPosition = new Vector3(0f, 1.6f, 0.6f);
        public const float EyeHeight = 1.6f, WalkSpeed = 2.2f, RunFactor = 2.5f;
        public const float TurnRate = 1.6f, LookRate = 1.2f, MouseSensitivity = 0.0045f;
        public const float MaxPitch = 1.45f, Bounds = 18f;
        /// <summary>Slightly down, at the table in front of the start position.</summary>
        public const float StartPitch = -0.3f;

        public Vector3 Position = StartPosition;
        public float Yaw, Pitch = StartPitch;
        /// <summary>Where <see cref="Reset"/> (the C key) puts the viewer; the room moves it back when the table grows.</summary>
        public Vector3 Home = StartPosition;
        public float HomePitch = StartPitch;
        /// <summary>Still exactly where <see cref="Reset"/> put it (the user has not moved or looked around).</summary>
        public bool AtHome => Position == Home && Yaw == 0f && Pitch == HomePitch;
        public float FovY = 60f * MathF.PI / 180f;
        public float Near = 0.05f;

        public Vector3 Forward => new Vector3(-MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), -MathF.Cos(Yaw) * MathF.Cos(Pitch));
        public Vector3 FlatForward => new Vector3(-MathF.Sin(Yaw), 0f, -MathF.Cos(Yaw));
        public Vector3 Right => new Vector3(MathF.Cos(Yaw), 0f, -MathF.Sin(Yaw));
        public Vector3 Up => Vector3.Cross(Right, Forward);
        public Matrix4x4 View => Matrix4x4.CreateLookAt(Position, Position + Forward, Vector3.UnitY);

        public void Reset() { Position = Home; Yaw = 0f; Pitch = HomePitch; }

        /// <summary>
        /// Width in pixels of a head-locked panel as wide as a camera's horizontal field of view (Unity
        /// GazeOnCameraFeed with matchCameraFov), in a viewport <paramref name="viewportHeight"/> pixels tall.
        /// </summary>
        public float PanelWidth(float hfovDegrees, float viewportHeight)
        {
            float hfov = hfovDegrees > 1f ? hfovDegrees : 62f;   // Unity's fallback for a camera without hfov
            return viewportHeight * MathF.Tan(hfov * 0.5f * MathF.PI / 180f) / MathF.Tan(FovY * 0.5f);
        }

        /// <summary>Keyboard movement for one frame. Axes are -1..1. Returns true if the camera moved.</summary>
        public bool Move(float dt, float forward, float strafe, float turn, float look, bool run)
        {
            if (forward == 0 && strafe == 0 && turn == 0 && look == 0) return false;
            dt = Math.Clamp(dt, 0f, 0.1f);   // a stalled frame must not teleport the camera
            Yaw += turn * TurnRate * dt;
            Pitch = Math.Clamp(Pitch + look * LookRate * dt, -MaxPitch, MaxPitch);
            var step = (FlatForward * forward + Right * strafe);
            if (step.LengthSquared() > 1f) step = Vector3.Normalize(step);
            Position += step * (WalkSpeed * (run ? RunFactor : 1f) * dt);
            Position = new Vector3(Math.Clamp(Position.X, -Bounds, Bounds), EyeHeight, Math.Clamp(Position.Z, -Bounds, Bounds));
            return true;
        }

        /// <summary>Mouse look from a relative motion in pixels.</summary>
        public void Look(float dx, float dy)
        {
            Yaw -= dx * MouseSensitivity;
            Pitch = Math.Clamp(Pitch - dy * MouseSensitivity, -MaxPitch, MaxPitch);
        }

        public float Focal => 1f / MathF.Tan(FovY * 0.5f);

        /// <summary>View space (camera looks down -Z) to a point in the viewport. Only valid for z &lt; -Near.</summary>
        public static Vector2 ViewToScreen(Vector3 v, float focal, Viewport vp)
        {
            float ndcX = focal / vp.Aspect * v.X / -v.Z;
            float ndcY = focal * v.Y / -v.Z;
            return new Vector2(vp.X + (ndcX + 1f) * 0.5f * vp.W, vp.Y + (1f - ndcY) * 0.5f * vp.H);
        }

        /// <summary>World point to viewport point; false when the point is behind the camera.</summary>
        public bool Project(Vector3 world, Viewport vp, out Vector2 screen)
        {
            var v = Vector3.Transform(world, View);
            screen = default;
            if (v.Z > -Near) return false;
            screen = ViewToScreen(v, Focal, vp);
            return true;
        }

        /// <summary>The ray from the eye through a viewport point (the "gaze" ray under the mouse).</summary>
        public Ray RayThrough(Vector2 screen, Viewport vp)
        {
            float ndcX = (screen.X - vp.X) / vp.W * 2f - 1f;
            float ndcY = 1f - (screen.Y - vp.Y) / vp.H * 2f;
            float f = Focal;
            var dir = Vector3.Normalize(Right * (ndcX * vp.Aspect / f) + Up * (ndcY / f) + Forward);
            return new Ray(Position, dir);
        }
    }

    public readonly struct Viewport
    {
        public readonly float X, Y, W, H;
        public Viewport(float x, float y, float w, float h) { X = x; Y = y; W = Math.Max(1f, w); H = Math.Max(1f, h); }
        public float Aspect => W / H;
        public bool Contains(Vector2 p) => p.X >= X && p.Y >= Y && p.X <= X + W && p.Y <= Y + H;
    }

    public readonly struct Ray
    {
        public readonly Vector3 Origin, Dir;
        public Ray(Vector3 o, Vector3 d) { Origin = o; Dir = d; }

        /// <summary>Distance along the ray to a plane, or NaN if parallel or behind.</summary>
        public float HitPlane(Vector3 point, Vector3 normal)
        {
            float den = Vector3.Dot(normal, Dir);
            if (MathF.Abs(den) < 1e-6f) return float.NaN;
            float t = Vector3.Dot(point - Origin, normal) / den;
            return t > 0 ? t : float.NaN;
        }

        /// <summary>Slab test against an axis-aligned box; distance to the entry point or NaN.</summary>
        public float HitBox(Vector3 min, Vector3 max)
        {
            float t0 = 0f, t1 = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                float o = i == 0 ? Origin.X : i == 1 ? Origin.Y : Origin.Z;
                float d = i == 0 ? Dir.X : i == 1 ? Dir.Y : Dir.Z;
                float lo = i == 0 ? min.X : i == 1 ? min.Y : min.Z;
                float hi = i == 0 ? max.X : i == 1 ? max.Y : max.Z;
                if (MathF.Abs(d) < 1e-9f) { if (o < lo || o > hi) return float.NaN; continue; }
                float a = (lo - o) / d, b = (hi - o) / d;
                if (a > b) (a, b) = (b, a);
                t0 = MathF.Max(t0, a); t1 = MathF.Min(t1, b);
                if (t0 > t1) return float.NaN;
            }
            return t0;
        }
    }
}
