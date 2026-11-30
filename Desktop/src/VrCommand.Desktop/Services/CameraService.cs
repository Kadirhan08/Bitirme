using System;
using System.Collections.Generic;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Util;
using VrCommand.Desktop.Video;

namespace VrCommand.Desktop.Services
{
    /// <summary>
    /// Which video source is on screen (port of CameraMenu's source handling). With no remote camera open the
    /// user sees the "passthrough", as in the Unity app; the desktop has no headset camera, so passthrough is
    /// the built-in 3D room (<c>demo_qr</c>). A USB webcam can be added as a camera with format "v4l2" and url
    /// "/dev/video0".
    /// </summary>
    public sealed class CameraService : IDisposable
    {
        public readonly List<CameraEntry> Entries = new List<CameraEntry>();
        public FfmpegVideoSource Source { get; private set; }
        CameraEntry active;
        /// <summary>The remote camera on screen, or the passthrough room when none is.</summary>
        public CameraEntry Active => active ?? Room;
        /// <summary>The built-in passthrough room (demo_qr).</summary>
        public CameraEntry Room { get; private set; } = new CameraEntry { id = DemoSources.QrId, name = "Passthrough", format = DemoSources.RoomFormat, builtIn = true };
        public bool ShowingRoom => Source == null;
        public int MaxWidth;
        public Action FrameArrived;
        public event Action<string, bool> Message;

        public void Load(AppConfigData cfg)
        {
            Entries.Clear();
            Entries.AddRange(cfg.cameras);
            Entries.AddRange(DemoSources.Create(cfg));
            Room = Entries.Find(IsRoom) ?? Room;
        }

        public static bool IsRoom(CameraEntry c) => c != null && c.format == DemoSources.RoomFormat;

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
            if (IsRoom(c)) return true;   // passthrough: the room is drawn by the app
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
            active = c;
            Message?.Invoke("Bağlanılıyor: " + c.DisplayName, false);
            return true;
        }

        public void Close()
        {
            if (Source != null) { Source.Stop(); Log.Info("[Video] kapatıldı: " + Source.Name); }
            Source = null;
            active = null;
        }

        public double FrameAge => Source != null && Source.FrameCount > 0 ? AppClock.Now - Source.LastFrameTime : double.PositiveInfinity;

        public void Dispose() => Close();
    }
}
