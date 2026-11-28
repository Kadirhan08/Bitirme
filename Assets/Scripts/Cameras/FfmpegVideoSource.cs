using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

public class FfmpegVideoSource : IVideoSource
{
    public string Name { get; }
    public string Url { get; }
    public string InputFormat { get; }
    public string FfmpegPath = "ffmpeg";
    public string ExtraInputArgs = "";

    public Texture2D Texture { get; private set; }
    public int Width => frames > 0 ? w : 0;
    public int Height => frames > 0 ? h : 0;
    public bool TopDown => true;
    public int FrameCount => frames;
    public float LastFrameTime { get; private set; } = -1f;
    public string Status { get; private set; } = "başlamadı";
    public bool Running => proc != null && !exited;

    Process proc;
    string psiPath = "";
    Thread reader, errReader;
    volatile bool stopping, exited;
    int w, h, frames;
    readonly object gate = new object();
    byte[] ready;
    bool readyNew;
    int readyW, readyH;
    volatile int sizeW, sizeH;
    string lastErrLine = "";
    static readonly Regex sizeRe = new Regex(@"Video:.*?(\d{2,5})x(\d{2,5})");

    public FfmpegVideoSource(string name, string url, string inputFormat)
    {
        Name = name; Url = url; InputFormat = inputFormat ?? "";
    }

    public string Start()
    {
        Stop();
        stopping = false; exited = false;
        frames = 0; sizeW = sizeH = 0;
        string fmt = string.IsNullOrEmpty(InputFormat) ? "" : "-f " + InputFormat + " ";
        string args = "-hide_banner -loglevel info -nostdin -fflags nobuffer -flags low_delay -probesize 32 -analyzeduration 0 " +
                      ExtraInputArgs + " " + fmt + "-i \"" + Url + "\" -an -sn -pix_fmt rgba -f rawvideo -fps_mode passthrough pipe:1";
        try
        {
            string exe = ResolveFfmpeg(FfmpegPath);
            if (exe == null)
            {
                Status = "ffmpeg bulunamadı (winget install Gyan.FFmpeg ya da vr_command.json → ffmpegPath: ffmpeg.exe'nin tam yolu)";
                return Status;
            }
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psiPath = exe;
            proc = Process.Start(psi);
        }
        catch (Exception e)
        {
            proc = null;
            Status = "ffmpeg başlatılamadı: " + e.Message + " (vr_command.json → ffmpegPath: ffmpeg.exe'nin tam yolu)";
            return Status;
        }
        Texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        Status = "bağlanıyor: " + Url;
        Debug.Log($"[FfmpegVideoSource] {Name}: {psiPath} {args}");
        var p = proc;
        errReader = new Thread(() => ReadStderr(p)) { IsBackground = true, Name = "ffmpeg stderr" };
        reader = new Thread(() => ReadFrames(p)) { IsBackground = true, Name = "ffmpeg kare" };
        errReader.Start();
        reader.Start();
        return null;
    }

    static string resolved;
    public static string ResolveFfmpeg(string configured)
    {
        if (!string.IsNullOrEmpty(configured) && configured != "ffmpeg" && configured != "ffmpeg.exe")
            return File.Exists(configured) ? configured : null;
        if (resolved != null && File.Exists(resolved)) return resolved;
        string exe = Application.platform == RuntimePlatform.WindowsEditor || Application.platform == RuntimePlatform.WindowsPlayer
            ? "ffmpeg.exe" : "ffmpeg";
        var dirs = new System.Collections.Generic.List<string>();
        void AddPath(string path) { if (!string.IsNullOrEmpty(path)) dirs.AddRange(path.Split(Path.PathSeparator)); }
        AddPath(Environment.GetEnvironmentVariable("PATH"));
        try
        {
            AddPath(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User));
            AddPath(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine));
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
                        foreach (var b in Directory.GetDirectories(d, "bin", SearchOption.AllDirectories)) dirs.Add(b);
            }
            catch { }
        }
        dirs.Add(@"C:\ffmpeg\bin");
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin"));
        foreach (var d in dirs)
        {
            try
            {
                string f = Path.Combine(Environment.ExpandEnvironmentVariables(d.Trim().Trim('"')), exe);
                if (File.Exists(f)) { resolved = f; return f; }
            }
            catch { }
        }
        return null;
    }

    void ReadStderr(Process p)
    {
        try
        {
            string line;
            while ((line = p.StandardError.ReadLine()) != null)
            {
                if (sizeW == 0)
                {
                    var m = sizeRe.Match(line);
                    if (m.Success) { sizeH = int.Parse(m.Groups[2].Value); sizeW = int.Parse(m.Groups[1].Value); }
                }
                if (line.IndexOf("rror", StringComparison.Ordinal) >= 0 || line.IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0)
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
            while (sizeW == 0 && !stopping && !p.HasExited) Thread.Sleep(5);
            int fw = sizeW, fh = sizeH;
            if (fw == 0) return;
            int size = fw * fh * 4;
            var buf = new byte[size];
            while (!stopping)
            {
                int got = 0;
                while (got < size)
                {
                    int n = stdout.Read(buf, got, size - got);
                    if (n <= 0) return;
                    got += n;
                }
                lock (gate)
                {
                    var old = ready;
                    ready = buf; readyW = fw; readyH = fh; readyNew = true;
                    buf = old != null && old.Length == size ? old : new byte[size];
                }
            }
        }
        catch (Exception) { }
        finally
        {
            exited = true;
        }
    }

    public bool Update()
    {
        if (exited && !stopping && proc != null)
        {
            string why = string.IsNullOrEmpty(lastErrLine) ? "akış bitti" : lastErrLine;
            Status = "bağlantı yok: " + why;
        }
        int fw, fh;
        lock (gate)
        {
            if (!readyNew) return false;
            fw = readyW; fh = readyH; readyNew = false;
            if (lastFrame == null || lastFrame.Length != ready.Length) lastFrame = new byte[ready.Length];
            Buffer.BlockCopy(ready, 0, lastFrame, 0, ready.Length);
        }
        var frame = lastFrame;
        if (Texture.width != fw || Texture.height != fh) Texture.Reinitialize(fw, fh, TextureFormat.RGBA32, false);
        Texture.LoadRawTextureData(frame);
        Texture.Apply(false);
        w = fw; h = fh;
        frames++;
        LastFrameTime = Time.unscaledTime;
        Status = $"{fw}x{fh}, {frames} kare";
        return true;
    }
    byte[] lastFrame;

    public void CopyTopDown(Color32[] dst)
    {
        var f = lastFrame;
        if (f == null) return;
        int n = Math.Min(dst.Length, f.Length / 4);
        for (int i = 0, b = 0; i < n; i++, b += 4) dst[i] = new Color32(f[b], f[b + 1], f[b + 2], 255);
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
        if (Texture != null) { UnityEngine.Object.Destroy(Texture); Texture = null; }
        Status = "kapalı";
    }
}
