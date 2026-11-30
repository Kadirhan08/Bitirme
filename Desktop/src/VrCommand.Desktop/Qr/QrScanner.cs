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
        /// <summary>
        /// Also read overlapping tiles one code at a time. ZXing's multi-code pass often reads none of several
        /// codes that stand side by side (devices in a row): it groups finder patterns of different codes.
        /// </summary>
        public bool TilePass = true;
        public int TileColumns = 3, TileRows = 2;
        /// <summary>
        /// Run the tile pass on every Nth scan only: it costs a few full-frame passes, and a code it found stays
        /// on screen between its runs (QrTracker.ForgetAfter). The app uses 1 for the room, which is scanned rarely.
        /// </summary>
        public int TileEvery = 3;
        int tileCounter;

        readonly BarcodeReaderGeneric reader;
        byte[] gray, zoom, masked;
        volatile bool scanning;
        double nextScan;
        volatile QrHit[] lastHits = Array.Empty<QrHit>();
        double lastStamp = double.NegativeInfinity;   // written by the worker, read by the main thread
        double lastFailedStamp = double.NaN;          // stamp of the newest scan that threw (its LastHits are stale)
        long scans;
        double totalMs;

        public QrHit[] LastHits => lastHits;
        public double LastStamp => Interlocked.CompareExchange(ref lastStamp, 0, 0);
        /// <summary>The stamp of the newest scan that failed; when it equals <see cref="LastStamp"/>, LastHits are not from that scan.</summary>
        public double LastFailedStamp => Interlocked.CompareExchange(ref lastFailedStamp, 0, 0);
        public long ScanCount => Interlocked.Read(ref scans);
        public double AverageScanMs => scans == 0 ? 0 : totalMs / scans;
        public bool Busy => scanning;

        public QrScanner()
        {
            reader = new BarcodeReaderGeneric { AutoRotate = false };
            reader.Options.PossibleFormats = new List<BarcodeFormat> { BarcodeFormat.QR_CODE };
        }

        const int MinSize = 21;   // smallest QR code, in pixels at one pixel per module

        void Publish(List<QrHit> list, double stamp)
        {
            lastHits = list.ToArray();
            Interlocked.Exchange(ref lastStamp, stamp);
        }

        /// <summary>True when a new scan may start (no scan in flight, interval elapsed).</summary>
        public bool Ready(double now) => !scanning && now >= nextScan;

        /// <summary>Main thread, every loop: starts a scan of <paramref name="frame"/> when due and idle.</summary>
        public void Update(double now, VideoFrame frame, Vector2? gazePx)
        {
            if (frame == null || !Ready(now)) return;
            Submit(frame.Data, frame.Width, frame.Height, now, gazePx);   // the Y plane is the greyscale image
        }

        /// <summary>
        /// Main thread: starts a background scan of a greyscale image (its first w×h bytes are copied, so the
        /// caller may reuse the buffer). Call only when <see cref="Ready"/>. Returns the scan's stamp.
        /// </summary>
        public double Submit(byte[] luma, int w, int h, double now, Vector2? gazePx)
        {
            nextScan = now + ScanInterval;
            if (gray == null || gray.Length != w * h) gray = new byte[w * h];
            Buffer.BlockCopy(luma, 0, gray, 0, w * h);
            scanning = true;
            double stamp = now;
            var gaze = ZoomAroundGaze ? gazePx : null;
            Task.Run(() => Scan(w, h, stamp, gaze));
            return stamp;
        }

        /// <summary>Synchronous scan (tests, tools).</summary>
        public QrHit[] ScanNow(byte[] luma, int w, int h, Vector2? gazePx)
        {
            if (gray == null || gray.Length != w * h) gray = new byte[w * h];
            Buffer.BlockCopy(luma, 0, gray, 0, w * h);   // own copy: a later Submit must not write into the caller's array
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
                if (w < MinSize || h < MinSize) { Publish(list, stamp); return; }   // a window shrunk to nothing
                AddResults(list, reader.DecodeMultiple(new PlanarYUVLuminanceSource(gray, w, h, 0, 0, w, h, false)), Vector2.Zero, 1f);
                if (TilePass && ++tileCounter >= Math.Max(1, TileEvery)) { tileCounter = 0; ScanTiles(list, w, h); }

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
                Publish(list, stamp);
            }
            catch (Exception e)
            {
                Log.Warn("[QR] tarama hatası: " + e.Message);
                // Still publish the stamp (callers wait for it), marked as failed; LastHits keep the previous result.
                Interlocked.Exchange(ref lastFailedStamp, stamp);
                Interlocked.Exchange(ref lastStamp, stamp);
            }
            finally
            {
                totalMs += sw.Elapsed.TotalMilliseconds;
                Interlocked.Increment(ref scans);
                scanning = false;
            }
        }

        /// <summary>
        /// Tiles twice the grid cell in size, half a tile apart, so every code up to a cell in size lies wholly in
        /// at least one tile. The single-code reader returns one code per decode, so codes already found are
        /// painted white first and each tile is decoded again until it yields nothing new.
        /// </summary>
        void ScanTiles(List<QrHit> list, int w, int h)
        {
            if (masked == null || masked.Length != w * h) masked = new byte[w * h];
            Buffer.BlockCopy(gray, 0, masked, 0, w * h);
            foreach (var q in list) Erase(masked, w, h, q);
            int cols = Math.Max(1, TileColumns), rows = Math.Max(1, TileRows);
            int tw = Math.Min(w, 2 * w / (cols + 1)), th = Math.Min(h, 2 * h / (rows + 1));
            for (int ty = 0; ty < rows; ty++)
                for (int tx = 0; tx < cols; tx++)
                {
                    int x0 = cols == 1 ? 0 : (w - tw) * tx / (cols - 1), y0 = rows == 1 ? 0 : (h - th) * ty / (rows - 1);
                    for (int k = 0; k < MaxCodesPerTile; k++)
                    {
                        var r = reader.Decode(new PlanarYUVLuminanceSource(masked, w, h, x0, y0, tw, th, false));
                        int before = list.Count;
                        if (r != null) AddResults(list, new[] { r }, new Vector2(x0, y0), 1f);
                        if (list.Count == before) break;   // nothing, or a code found already
                        Erase(masked, w, h, list[^1]);
                    }
                }
        }

        const int MaxCodesPerTile = 4;

        /// <summary>Paints a found code white (its finder-pattern box, padded out past the code's edge).</summary>
        static void Erase(byte[] img, int w, int h, QrHit q)
        {
            float pad = q.Size * 0.3f;
            int x0 = Math.Max(0, (int)(q.Min.X - pad)), x1 = Math.Min(w - 1, (int)(q.Max.X + pad));
            int y0 = Math.Max(0, (int)(q.Min.Y - pad)), y1 = Math.Min(h - 1, (int)(q.Max.Y + pad));
            for (int y = y0; y <= y1; y++) Array.Fill(img, (byte)255, y * w + x0, Math.Max(0, x1 - x0 + 1));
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
