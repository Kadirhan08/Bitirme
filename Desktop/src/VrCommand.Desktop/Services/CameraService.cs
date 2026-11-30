using System;
using System.Collections.Generic;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Util;
using VrCommand.Desktop.Video;

namespace VrCommand.Desktop.Services
{
    /// <summary>
    /// Which video source is on screen (port of CameraMenu's source handling). The desktop has no headset
    /// passthrough, so "Passthrough" becomes "no picture"; a USB webcam can be added as a camera with
    /// format "v4l2" and url "/dev/video0".
    /// </summary>
    public sealed class CameraService : IDisposable
    {
        public readonly List<CameraEntry> Entries = new List<CameraEntry>();
        public FfmpegVideoSource Source { get; private set; }
        public CameraEntry Active { get; private set; }
        public int MaxWidth;
        public Action FrameArrived;
        public event Action<string, bool> Message;

        public void Load(AppConfigData cfg)
        {
            Entries.Clear();
            Entries.AddRange(cfg.cameras);
            Entries.AddRange(DemoSources.Create(cfg));
        }

        public CameraEntry Find(string id) =>
            Entries.Find(c => string.Equals(c.id, id, StringComparison.OrdinalIgnoreCase));

        public bool Open(string id)
        {
            var c = Find(id);
            if (c == null) { Message?.Invoke("Kamera bulunamadı: " + id, true); return false; }
            return Open(c);
        }

        public bool Open(CameraEntry c)
        {
            Close();
            var src = new FfmpegVideoSource(c.DisplayName, c.url, c.format)
            {
                FfmpegPath = string.IsNullOrEmpty(AppConfig.Data.ffmpegPath) ? "ffmpeg" : AppConfig.Data.ffmpegPath,
                ExtraInputArgs = c.extraInputArgs ?? "",
                MaxWidth = MaxWidth,
                FrameArrived = FrameArrived,
            };
            string err = src.Start();
            if (err != null) { Message?.Invoke(err, true); return false; }
            Source = src;
            Active = c;
            Message?.Invoke("Bağlanılıyor: " + c.DisplayName, false);
            return true;
        }

        public void Close()
        {
            if (Source != null) { Source.Stop(); Log.Info("[Video] kapatıldı: " + Source.Name); }
            Source = null;
            Active = null;
        }

        public double FrameAge => Source != null && Source.FrameCount > 0 ? AppClock.Now - Source.LastFrameTime : double.PositiveInfinity;

        public void Dispose() => Close();
    }
}
