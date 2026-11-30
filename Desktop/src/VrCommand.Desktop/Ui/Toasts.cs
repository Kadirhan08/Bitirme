using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using VrCommand.Desktop.Util;

namespace VrCommand.Desktop.Ui
{
    public static class Colors
    {
        public static readonly Vector4 White = new Vector4(1, 1, 1, 1);
        public static readonly Vector4 Gray = new Vector4(0.6f, 0.6f, 0.6f, 1);
        public static readonly Vector4 Cyan = new Vector4(0.35f, 0.9f, 1f, 1);
        public static readonly Vector4 Green = new Vector4(0.4f, 1f, 0.45f, 1);
        public static readonly Vector4 Red = new Vector4(1f, 0.38f, 0.35f, 1);
        public static readonly Vector4 Yellow = new Vector4(1f, 0.9f, 0.25f, 1);
        public static readonly Vector4 Orange = new Vector4(1f, 0.6f, 0.3f, 1);

        public static uint U32(Vector4 c) => ImGui.ColorConvertFloat4ToU32(c);
    }

    /// <summary>Short notifications at the top of the screen (the Unity HUD's toast lines).</summary>
    public static class Toasts
    {
        struct Toast { public string Text; public Vector4 Color; public double Until; }
        static readonly List<Toast> items = new List<Toast>();
        const int MaxVisible = 4;

        public static bool Active => items.Count > 0;

        /// <summary>When the next toast disappears (a redraw is needed then), or +∞.</summary>
        public static double NextExpiry
        {
            get
            {
                double t = double.PositiveInfinity;
                foreach (var it in items) t = Math.Min(t, it.Until);
                return t;
            }
        }

        public static void Show(string text, Vector4 color, double seconds = 3)
        {
            if (string.IsNullOrEmpty(text)) return;
            items.RemoveAll(t => t.Text == text);
            items.Add(new Toast { Text = text, Color = color, Until = AppClock.Now + seconds });
            if (items.Count > MaxVisible) items.RemoveAt(0);
        }

        /// <summary>Drawn on the foreground layer: always above panels, never takes focus or mouse input.</summary>
        public static void Draw(float top)
        {
            items.RemoveAll(t => AppClock.Now > t.Until);
            if (items.Count == 0) return;
            var vp = ImGui.GetMainViewport();
            var dl = ImGui.GetForegroundDrawList();
            var font = ImGui.GetFont();
            float size = ImGui.GetFontSize(), wrap = vp.WorkSize.X * 0.6f, pad = size * 0.5f, gap = size * 0.25f;
            float w = 0, h = 0;
            var sizes = new Vector2[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                sizes[i] = ImGui.CalcTextSize(items[i].Text, false, wrap);
                w = System.Math.Max(w, sizes[i].X);
                h += sizes[i].Y + (i > 0 ? gap : 0);
            }
            var min = new Vector2(vp.WorkPos.X + (vp.WorkSize.X - w) * 0.5f - pad, top);
            dl.AddRectFilled(min, min + new Vector2(w + 2 * pad, h + 2 * pad), Colors.U32(new Vector4(0.06f, 0.06f, 0.08f, 0.8f)), size * 0.3f);
            var pos = min + new Vector2(pad, pad);
            for (int i = 0; i < items.Count; i++)
            {
                dl.AddText(font, size, new Vector2(vp.WorkPos.X + (vp.WorkSize.X - sizes[i].X) * 0.5f, pos.Y), Colors.U32(items[i].Color), items[i].Text, wrap);
                pos.Y += sizes[i].Y + gap;
            }
        }
    }
}
