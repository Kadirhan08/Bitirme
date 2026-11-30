using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using VrCommand.Desktop.Util;

namespace VrCommand.Desktop.Video
{
    /// <summary>One decoded frame in planar YUV 4:2:0 (ffmpeg "yuv420p" / SDL "IYUV"): Y plane, then U, then V.</summary>
    public sealed class VideoFrame
    {
        public readonly int Width, Height, ChromaWidth, ChromaHeight;
        public readonly byte[] Data;
        public long Sequence;
        public double Time;

        public VideoFrame(int w, int h)
        {
            Width = w; Height = h;
            ChromaWidth = (w + 1) / 2; ChromaHeight = (h + 1) / 2;
            Data = new byte[Size(w, h)];
        }

        public static int Size(int w, int h) => w * h + 2 * ((w + 1) / 2) * ((h + 1) / 2);
        public int YSize => Width * Height;
        public int ChromaSize => ChromaWidth * ChromaHeight;
    }

    /// <summary>
    /// Desktop port of Assets/Scripts/Cameras/FfmpegVideoSource.cs. Differences for weak machines:
    /// ffmpeg emits yuv420p instead of rgba (2.7x less data through the pipe and to the GPU),
    /// frames are triple-buffered (no per-frame copy on the main thread), and the luma plane doubles
    /// as the greyscale image for QR scanning. Like Unity, it waits for the first frame as long as ffmpeg
    /// runs and does not reconnect when the stream ends.
    /// </summary>
    public sealed class FfmpegVideoSource : IDisposable
    {
        public string Name { get; }
        public string Url { get; }
        public string InputFormat { get; }
        public string FfmpegPath = "ffmpeg";
        public string ExtraInputArgs = "";
        /// <summary>Optional downscale in ffmpeg (0 = native size). Lower resolution at the camera is cheaper still.</summary>
        public int MaxWidth;
        /// <summary>Called on the reader thread after each frame (used to wake an idle render loop).</summary>
        public Action FrameArrived;

        public int Width => outW;
        public int Height => outH;
        public long FrameCount => Interlocked.Read(ref produced);
        public double LastFrameTime { get; private set; } = double.NegativeInfinity;
        public string Status { get; private set; } = "başlamadı";
        public bool Running => proc != null && !exited;
        public string CommandLine { get; private set; } = "";

        Process proc;
        Thread reader, errReader;
        volatile bool stopping, exited;
        volatile int inW, inH, outW, outH;
        volatile bool outputSeen;
        long produced;
        string lastErrLine = "";
        readonly object gate = new object();
        VideoFrame ready;          // newest complete frame, owned by nobody
        bool readyNew;

        // "Stream #0:0: Video: h264 (High), yuv420p(progressive), 1280x720, 30 fps" — skip hex like 0x30323449.
        static readonly Regex sizeRe = new Regex(@"Video:.*?\b(\d{2,5})x(\d{2,5})\b");

        public FfmpegVideoSource(string name, string url, string inputFormat)
        {
            Name = name; Url = url; InputFormat = inputFormat ?? "";
        }

        public string BuildArguments()
        {
            string fmt = string.IsNullOrEmpty(InputFormat) ? "" : "-f " + InputFormat + " ";
            string scale = MaxWidth > 0 ? $"-vf \"scale='min({MaxWidth},iw)':-2:flags=fast_bilinear\" " : "";
            return "-hide_banner -loglevel info -nostdin -fflags nobuffer -flags low_delay -probesize 32 -analyzeduration 0 " +
                   (string.IsNullOrWhiteSpace(ExtraInputArgs) ? "" : ExtraInputArgs.Trim() + " ") +
                   fmt + "-i \"" + Url + "\" -an -sn " + scale + "-pix_fmt yuv420p -f rawvideo -fps_mode passthrough pipe:1";
        }

        /// <summary>Returns null on success, otherwise a user-facing error.</summary>
        public string Start()
        {
            Stop();
            stopping = false; exited = false; outputSeen = false;
            inW = inH = outW = outH = 0;
            Interlocked.Exchange(ref produced, 0);
            string exe = ResolveFfmpeg(FfmpegPath);
            if (exe == null)
            {
                Status = "ffmpeg bulunamadı (sudo apt install ffmpeg ya da vr_command.json → ffmpegPath)";
                return Status;
            }
            string args = BuildArguments();
            CommandLine = exe + " " + args;
            try
            {
                proc = Process.Start(new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardError = true,
                });
            }
            catch (Exception e)
            {
                proc = null;
                Status = "ffmpeg başlatılamadı: " + e.Message;
                return Status;
            }
            Status = "bağlanıyor: " + Url;
            Log.Info($"[Video] {Name}: {CommandLine}");
            var p = proc;
            errReader = new Thread(() => ReadStderr(p)) { IsBackground = true, Name = "ffmpeg stderr" };
            reader = new Thread(() => ReadFrames(p)) { IsBackground = true, Name = "ffmpeg frames" };
            errReader.Start();
            reader.Start();
            return null;
        }

        public static string ResolveFfmpeg(string configured)
        {
            bool windows = OperatingSystem.IsWindows();
            string exe = windows ? "ffmpeg.exe" : "ffmpeg";
            if (!string.IsNullOrEmpty(configured) && configured != "ffmpeg" && configured != "ffmpeg.exe")
            {
                if (File.Exists(configured)) return configured;
                // A Windows path from the shared config (C:\...\ffmpeg.exe) does not exist here: fall back to PATH.
                if (!windows && (configured.Contains('\\') || configured.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) configured = null;
                else return null;
            }
            var dirs = new System.Collections.Generic.List<string>((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            if (windows)
            {
                // Same extra places as the Unity app: winget installs (found even before the terminal is reopened).
                try
                {
                    dirs.AddRange((Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "").Split(Path.PathSeparator));
                    dirs.AddRange((Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "").Split(Path.PathSeparator));
                }
                catch { }
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (!string.IsNullOrEmpty(local))
                {
                    dirs.Add(Path.Combine(local, "Microsoft", "WinGet", "Links"));
                    try
                    {
                        string pk = Path.Combine(local, "Microsoft", "WinGet", "Packages");
                        if (Directory.Exists(pk))
                            foreach (var d in Directory.GetDirectories(pk, "Gyan.FFmpeg*"))
                                dirs.AddRange(Directory.GetDirectories(d, "bin", SearchOption.AllDirectories));
                    }
                    catch { }
                }
                dirs.Add(@"C:\ffmpeg\bin");
                dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin"));
            }
            foreach (var d in dirs)
            {
                if (string.IsNullOrWhiteSpace(d)) continue;
                try { string f = Path.Combine(Environment.ExpandEnvironmentVariables(d.Trim().Trim('"')), exe); if (File.Exists(f)) return f; }
                catch { }
            }
            return null;
        }

        /// <summary>Parses ffmpeg's log: the input size first, then the size of the rawvideo output we actually read.</summary>
        public static bool TryParseSize(string line, out int w, out int h)
        {
            w = h = 0;
            var m = sizeRe.Match(line);
            if (!m.Success) return false;
            w = int.Parse(m.Groups[1].Value); h = int.Parse(m.Groups[2].Value);
            return w > 0 && h > 0;
        }

        void ReadStderr(Process p)
        {
            try
            {
                bool inOutput = false;
                string line;
                while ((line = p.StandardError.ReadLine()) != null)
                {
                    if (line.StartsWith("Output #0", StringComparison.Ordinal)) inOutput = true;
                    if (!outputSeen && TryParseSize(line, out int w, out int h))
                    {
                        if (inOutput) { outW = w; outH = h; outputSeen = true; }
                        else if (inW == 0) { inW = w; inH = h; }
                    }
                    if (line.IndexOf("rror", StringComparison.Ordinal) >= 0 || line.IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        line.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("No such file", StringComparison.Ordinal) >= 0)
                        lastErrLine = line.Trim();
                }
            }
            catch { }
        }

        void ReadFrames(Process p)
        {
            try
            {
                var stdout = p.StandardOutput.BaseStream;
                // Wait for the frame size as long as ffmpeg runs, as Unity does: a stream may start much later (a UDP
                // listener waiting for the Pi). Older ffmpeg logs may print only the input size: use it once it has
                // been known for 2 s without an output line.
                DateTime? inputSince = null;
                while (!outputSeen && !stopping && !p.HasExited)
                {
                    if (inW > 0 && MaxWidth <= 0)
                    {
                        inputSince ??= DateTime.UtcNow;
                        if (DateTime.UtcNow - inputSince.Value > TimeSpan.FromSeconds(2)) break;
                    }
                    Thread.Sleep(5);
                }
                if (!outputSeen && inW > 0 && MaxWidth <= 0) { outW = inW; outH = inH; }   // older ffmpeg log formats
                int fw = outW, fh = outH;
                if (fw == 0 || fh == 0) return;
                int size = VideoFrame.Size(fw, fh);
                var back = new VideoFrame(fw, fh);
                long seq = 0;
                while (!stopping)
                {
                    int got = 0;
                    while (got < size)
                    {
                        int n = stdout.Read(back.Data, got, size - got);
                        if (n <= 0) return;
                        got += n;
                    }
                    back.Sequence = ++seq;
                    back.Time = AppClock.Now;
                    lock (gate)
                    {
                        var spare = ready;
                        ready = back;
                        readyNew = true;
                        back = spare != null && spare.Data.Length == size ? spare : new VideoFrame(fw, fh);
                    }
                    Interlocked.Increment(ref produced);
                    LastFrameTime = AppClock.Now;
                    FrameArrived?.Invoke();
                }
            }
            catch (Exception) { }
            finally { exited = true; }
        }

        /// <summary>
        /// Main thread: swaps the newest frame into <paramref name="front"/> (the caller's buffer goes back to the pool).
        /// No pixel copy. Returns false when nothing new arrived.
        /// </summary>
        public bool TryTakeFrame(ref VideoFrame front)
        {
            if (exited && !stopping && proc != null)
                Status = "bağlantı yok: " + (string.IsNullOrEmpty(lastErrLine) ? "akış bitti" : lastErrLine);
            lock (gate)
            {
                if (!readyNew) return false;
                (front, ready) = (ready, front != null && ready != null && front.Data.Length == ready.Data.Length ? front : null);
                readyNew = false;
            }
            Status = $"{front.Width}x{front.Height}, {FrameCount} kare";
            return true;
        }

        public void Stop()
        {
            stopping = true;
            var p = proc;
            proc = null;
            if (p != null)
            {
                try { if (!p.HasExited) p.Kill(); } catch { }
                try { p.Dispose(); } catch { }
            }
            lock (gate) { ready = null; readyNew = false; }
            Status = "kapalı";
        }

        public void Dispose() => Stop();
    }
}
