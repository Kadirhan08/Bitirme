using System;
using System.Collections.Generic;
using System.Numerics;

namespace VrCommand.Desktop.Qr
{
    public struct QrHit
    {
        public string Text;
        public Vector2 Min, Max;     // image pixels
        public float EdgePad;        // ZXing reports finder-pattern centres; pad the box out to the real edge

        public Vector2 Center => (Min + Max) * 0.5f;
        public float Size => MathF.Max(Max.X - Min.X, Max.Y - Min.Y);
    }

    /// <summary>
    /// Gaze-to-QR matching, ported from Assets/Scripts/QrGazeSender.cs (Update / FindGazedQr / NearestQr /
    /// OnDoubleBlink) with MainScene's values. Desktop additions for the passthrough room: ReplaceOnScan and
    /// KeepAlive. No rendering or threading here so it can be unit-tested; "gaze" is the mouse on the desktop.
    /// </summary>
    public sealed class QrTracker
    {
        // Defaults are MainScene's QrGazeSender values (they override the script's 1.5 / 1.5).
        public float ForgetAfter = 1.0f;     // keep a QR this long after the reader last saw it (it misses some frames)
        public float BoxMargin = 0.35f;      // gaze tolerance around the box (~1° eye-tracker error in VR)
        public float GazeHoldTime = 1.2f;    // the last gazed QR stays selectable this long (eyes close while blinking)
        public float DoubleBlinkSnap = 1.0f; // if nothing is gazed, accept the nearest QR within this many QR sizes
        public bool ReplaceOnScan;           // desktop room: a scan lists everything in view, so it replaces the tracks

        sealed class Track { public QrHit Hit; public double LastSeen; }
        readonly Dictionary<string, Track> tracks = new Dictionary<string, Track>();
        readonly List<string> expired = new List<string>();
        double mergedStamp = double.NegativeInfinity;
        double freshSeen = double.NegativeInfinity;   // LastSeen of the tracks from the latest scan
        string heldQr;
        double heldUntil;

        public string Gazed { get; private set; }
        public int Count => tracks.Count;

        public IEnumerable<QrHit> Visible
        {
            get { foreach (var t in tracks.Values) yield return t.Hit; }
        }

        /// <summary>Merges a scan result (if new), expires old tracks and updates the gazed QR.</summary>
        public void Update(double now, QrHit[] scan, double scanStamp, Vector2? gaze)
        {
            if (scan != null && scanStamp != mergedStamp)
            {
                // Camera: seen at the scan's start, as in QrGazeSender. Room (ReplaceOnScan): seen when the result
                // arrives, since a scan there is rare and a slow one must not deliver codes that are already expired.
                double seen = ReplaceOnScan ? now : scanStamp;
                mergedStamp = scanStamp;
                freshSeen = seen;
                if (ReplaceOnScan) tracks.Clear();
                foreach (var q in scan) tracks[q.Text] = new Track { Hit = q, LastSeen = seen };
            }
            expired.Clear();
            foreach (var kv in tracks) if (now - kv.Value.LastSeen > ForgetAfter) expired.Add(kv.Key);
            foreach (var k in expired) tracks.Remove(k);

            Gazed = gaze.HasValue ? FindGazed(gaze.Value, now) : null;
            if (Gazed != null) { heldQr = Gazed; heldUntil = now + GazeHoldTime; }
        }

        string FindGazed(Vector2 px, double now)
        {
            string best = null;
            float bestDist = float.MaxValue;
            bool sticky = heldQr != null && now <= heldUntil;
            foreach (var t in tracks.Values)
            {
                var q = t.Hit;
                float margin = sticky && q.Text == heldQr ? BoxMargin * 2f : BoxMargin;   // hysteresis for the held QR
                float pad = q.Size * margin;
                if (px.X < q.Min.X - pad || px.X > q.Max.X + pad || px.Y < q.Min.Y - pad || px.Y > q.Max.Y + pad) continue;
                float d = Vector2.Distance(px, q.Center);
                if (d < bestDist) { bestDist = d; best = q.Text; }
            }
            return best;
        }

        public string Nearest(Vector2 px, float maxFactor)
        {
            string best = null;
            float bestRel = float.MaxValue;
            foreach (var t in tracks.Values)
            {
                var q = t.Hit;
                float size = MathF.Max(1f, q.Size);
                float dx = MathF.Max(0f, MathF.Max(q.Min.X - px.X, px.X - q.Max.X));
                float dy = MathF.Max(0f, MathF.Max(q.Min.Y - px.Y, px.Y - q.Max.Y));
                float rel = MathF.Sqrt(dx * dx + dy * dy) / size;
                if (rel <= maxFactor && rel < bestRel) { bestRel = rel; best = q.Text; }
            }
            return best;
        }

        /// <summary>
        /// A double blink (desktop: left click on the picture). Returns the selected QR text, or null.
        /// <paramref name="snapped"/> tells whether the nearest-QR fallback was used.
        /// </summary>
        public string Select(double now, Vector2? gaze, out bool snapped)
        {
            snapped = false;
            string qr = now <= heldUntil ? heldQr : null;
            if (string.IsNullOrEmpty(qr) && gaze.HasValue)
            {
                qr = Nearest(gaze.Value, DoubleBlinkSnap);
                snapped = qr != null;
            }
            if (!string.IsNullOrEmpty(qr)) heldUntil = 0;
            return string.IsNullOrEmpty(qr) ? null : qr;
        }

        /// <summary>
        /// Marks the QR codes of the latest scan as seen now. For a picture known not to have changed since that
        /// scan (the passthrough room while the viewer stands still), so they do not expire between rescans.
        /// </summary>
        public void KeepAlive(double now)
        {
            foreach (var t in tracks.Values) if (t.LastSeen == freshSeen) t.LastSeen = now;
            freshSeen = now;
        }

        public bool TryGet(string text, out QrHit hit)
        {
            if (text != null && tracks.TryGetValue(text, out var t)) { hit = t.Hit; return true; }
            hit = default;
            return false;
        }

        public void Clear() { tracks.Clear(); Gazed = null; heldQr = null; heldUntil = 0; mergedStamp = freshSeen = double.NegativeInfinity; }
    }
}
