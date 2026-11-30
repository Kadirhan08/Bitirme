using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using VrCommand.Desktop.Services;
using VrCommand.Desktop.Util;

namespace VrCommand.Desktop.Ui
{
    /// <summary>Desktop version of Assets/Scripts/Cameras/CameraMenu.cs.</summary>
    public sealed class CameraPanel
    {
        public bool Open;
        public float StaleAfter = 2f;

        public void Draw(CameraService cams)
        {
            if (!Open) return;
            var vp = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(vp.WorkPos + new Vector2(vp.WorkSize.X - 10, 10), ImGuiCond.FirstUseEver, new Vector2(1, 0));
            if (ImGui.Begin("Kameralar", ref Open, ImGuiWindowFlags.AlwaysAutoResize))
            {
                // Unity's camera list starts with "Passthrough (gözlük)"; here passthrough is the built-in room.
                if (ImGui.Selectable(cams.Room.DisplayName + "  [V]", cams.ShowingRoom)) cams.Close();
                if (ImGui.IsItemHovered()) Txt.Tooltip("Gözlüğün kendi kamerası yerine sanal oda: masadaki cihazların üstünde QR kodları var");
                bool builtInHeader = false;
                foreach (var c in cams.Entries)
                {
                    if (c == cams.Room) continue;
                    if (c.builtIn && !builtInHeader) { ImGui.SeparatorText("Yerleşik"); builtInHeader = true; }
                    if (ImGui.Selectable(c.DisplayName + "##" + c.id, cams.Active == c)) cams.Open(c);
                    if (ImGui.IsItemHovered()) Txt.Tooltip($"{(string.IsNullOrEmpty(c.format) ? "" : c.format + "  ")}{c.url}");
                }
                ImGui.Separator();
                var src = cams.Source;
                if (src == null) Txt.Disabled("Passthrough (sanal oda): W A S D ile yürü, QR'a bak ve tıkla");
                else
                {
                    double age = cams.FrameAge;
                    if (src.FrameCount == 0) Txt.Colored(Colors.Yellow, src.Name + ": " + src.Status);
                    else if (age > StaleAfter) Txt.Colored(Colors.Orange, $"{src.Name}: görüntü gelmiyor ({age:F0} s) · {src.Status}");
                    else Txt.Plain(src.Name + ": " + src.Status);
                    if (ImGui.CollapsingHeader("ffmpeg komutu")) { ImGui.PushTextWrapPos(ImGui.GetFontSize() * 36); Txt.Disabled(src.CommandLine); ImGui.PopTextWrapPos(); }
                }
                Txt.Disabled("USB kamera: cameras → { \"format\": \"v4l2\", \"url\": \"/dev/video0\" }");
            }
            ImGui.End();
        }
    }

    public sealed class LogPanel
    {
        public bool Open;
        readonly List<Log.Entry> entries = new List<Log.Entry>();
        int seenVersion = -1;

        public void Draw()
        {
            if (!Open) return;
            ImGui.SetNextWindowSize(new Vector2(720, 260), ImGuiCond.FirstUseEver);
            var vp = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize - new Vector2(10, 60), ImGuiCond.FirstUseEver, new Vector2(1, 1));
            if (ImGui.Begin("Günlük", ref Open))
            {
                bool changed = Log.Version != seenVersion;
                if (changed) { Log.CopyTo(entries); seenVersion = Log.Version; }
                foreach (var e in entries)
                {
                    var col = e.Level == LogLevel.Error ? Colors.Red : e.Level == LogLevel.Warn ? Colors.Yellow : Colors.White;
                    Txt.Colored(col, $"{e.Time,7:F1}  {e.Text}");
                }
                if (changed && ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 40) ImGui.SetScrollHereY(1f);
            }
            ImGui.End();
        }
    }
}
