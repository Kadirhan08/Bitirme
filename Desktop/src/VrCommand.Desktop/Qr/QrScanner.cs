using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using VrCommand.Desktop.Util;
using VrCommand.Desktop.Video;
using ZXing;
using ZXing.Common;

namespace VrCommand.Desktop.Qr
{
    /// <summary>
    /// Background QR reader (ZXing; the WeChat/OpenCV engine of the Unity app is not used on the desktop/Pi build).
    /// Scans the luma plane directly — no colour conversion — at most one scan in flight, so a slow CPU lowers
    /// the QR update rate but never the UI frame rate. Port of QrGazeSender.Scan (ZXing path) incl. the
    /// zoom-around-gaze pass for small codes on low-resolution cameras.
    /// </summary>
    public sealed class QrScanner
    {
        public float ScanInterval = 0.2f;
        public bool ZoomAroundGaze = true;
        public int ZoomCropSize = 220;
        public int ZoomFactor = 3;
        public bool TryHarder = true;

        readonly BarcodeReaderGeneric reader;
        byte[] gray, zoom;
        volatile bool scanning;
        double nextScan;
        volatile QrHit[] lastHits = Array.Empty<QrHit>();
        double lastStamp = double.NegativeInfinity;   // written by the worker, read by the main thread
        long scans;
        double totalMs;

        public QrHit[] LastHits => lastHits;
        public double LastStamp => Interlocked.CompareExchange(ref lastStamp, 0, 0);
        public long ScanCount => Interlocked.Read(ref scans);
        public double AverageScanMs => scans == 0 ? 0 : totalMs / scans;
        public bool Busy => scanning;

        public QrScanner()
        {
            reader = new BarcodeReaderGeneric { AutoRotate = false };
            reader.Options.PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE };
        }

        /// <summary>Main thread, every loop: starts a scan of <paramref name="frame"/> when due and idle.</summary>
        public void Update(double now, VideoFrame frame, Vector2? gazePx)
        {
            if (frame == null || scanning || now < nextScan) return;
            nextScan = now + ScanInterval;
            int w = frame.Width, h = frame.Height;
            if (gray == null || gray.Length != w * h) gray = new byte[w * h];
            Buffer.BlockCopy(frame.Data, 0, gray, 0, w * h);   // the Y plane is the greyscale image
            scanning = true;
            double stamp = now;
            var gaze = ZoomAroundGaze ? gazePx : null;
            Task.Run(() => Scan(w, h, stamp, gaze));
        }

        /// <summary>Synchronous scan (tests, tools).</summary>
        public QrHit[] ScanNow(byte[] luma, int w, int h, Vector2? gazePx)
        {
            gray = luma;
            Scan(w, h, 0, gazePx);
            return lastHits;
        }

        void Scan(int w, int h, double stamp, Vector2? gazePx)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                reader.Options.TryHarder = TryHarder;
                var list = new List<QrHit>();
                AddResults(list, reader.DecodeMultiple(new PlanarYUVLuminanceSource(gray, w, h, 0, 0, w, h, false)), Vector2.Zero, 1f);

                if (gazePx.HasValue && !list.Exists(q => Contains(q, gazePx.Value)))
                {
                    int cs = Math.Min(ZoomCropSize, Math.Min(w, h));
                    int f = Math.Max(2, ZoomFactor);
                    int x0 = Math.Clamp((int)gazePx.Value.X - cs / 2, 0, w - cs);
                    int y0 = Math.Clamp((int)gazePx.Value.Y - cs / 2, 0, h - cs);
                    int zs = cs * f;
                    if (zoom == null || zoom.Length != zs * zs) zoom = new byte[zs * zs];
                    Upscale(gray, w, x0, y0, cs, f, zoom);
                    AddResults(list, reader.DecodeMultiple(new PlanarYUVLuminanceSource(zoom, zs, zs, 0, 0, zs, zs, false)), new Vector2(x0, y0), 1f / f);
                }
                lastHits = list.ToArray();
                Interlocked.Exchange(ref lastStamp, stamp);
            }
            catch (Exception e) { Log.Warn("[QR] tarama hatası: " + e.Message); }
            finally
            {
                totalMs += sw.Elapsed.TotalMilliseconds;
                Interlocked.Increment(ref scans);
                scanning = false;
            }
        }

        static bool Contains(QrHit q, Vector2 px)
        {
            float pad = q.Size * 0.35f;
            return px.X >= q.Min.X - pad && px.X <= q.Max.X + pad && px.Y >= q.Min.Y - pad && px.Y <= q.Max.Y + pad;
        }

        static void AddResults(List<QrHit> list, Result[] results, Vector2 offset, float scale)
        {
            if (results == null) return;
            foreach (var r in results)
            {
                if (r?.ResultPoints == null || r.ResultPoints.Length == 0 || list.Exists(q => q.Text == r.Text)) continue;
                float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
                foreach (var p in r.ResultPoints)
                {
                    if (p == null) continue;
                    minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X);
                    minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
                }
                list.Add(new QrHit
                {
                    Text = r.Text,
                    Min = offset + new Vector2(minX, minY) * scale,
                    Max = offset + new Vector2(maxX, maxY) * scale,
                    EdgePad = 0.18f,
                });
            }
        }

        /// <summary>Bilinear upscale of a square crop of the luma plane (QrGazeSender.Upscale on greyscale).</summary>
        static void Upscale(byte[] src, int srcW, int x0, int y0, int cs, int f, byte[] dst)
        {
            int zs = cs * f;
            for (int y = 0; y < zs; y++)
            {
                float sy = (y + 0.5f) / f - 0.5f;
                int iy = Math.Clamp((int)MathF.Floor(sy), 0, cs - 2);
                float fy = Math.Clamp(sy - iy, 0f, 1f);
                int r0 = (y0 + iy) * srcW + x0, r1 = r0 + srcW;
                for (int x = 0; x < zs; x++)
                {
                    float sx = (x + 0.5f) / f - 0.5f;
                    int ix = Math.Clamp((int)MathF.Floor(sx), 0, cs - 2);
                    float fx = Math.Clamp(sx - ix, 0f, 1f);
                    float top = src[r0 + ix] * (1 - fx) + src[r0 + ix + 1] * fx;
                    float bot = src[r1 + ix] * (1 - fx) + src[r1 + ix + 1] * fx;
                    dst[y * zs + x] = (byte)(top * (1 - fy) + bot * fy);
                }
            }
        }
    }
}
