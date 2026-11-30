using System.Numerics;
using ImGuiNET;
using VrCommand.Desktop.Services;
using VrCommand.Desktop.Util;
using VrCommand.Vehicle;

namespace VrCommand.Desktop.Ui
{
    /// <summary>Desktop version of Assets/Scripts/Vehicle/DroneMenu.cs: command grid + telemetry overlay.</summary>
    public sealed class DronePanel
    {
        public bool Open;
        public bool ShowTelemetry = true;
        public bool KeyboardShortcuts = true;

        // Same commands and order as DroneMenu (3 per row).
        static readonly (string label, VehicleIntent intent)[] commands =
        {
            ("Kalkış", VehicleIntent.Takeoff), ("Havada dur", VehicleIntent.Hover), ("İniş", VehicleIntent.Land),
            ("İleri", VehicleIntent.Forward), ("Geri", VehicleIntent.Back), ("Eve dön (RTL)", VehicleIntent.Rtl),
            ("Sol", VehicleIntent.Left), ("Sağ", VehicleIntent.Right), ("Yukarı", VehicleIntent.Up),
            ("Sola dön", VehicleIntent.YawLeft), ("Sağa dön", VehicleIntent.YawRight), ("Aşağı", VehicleIntent.Down),
            ("Arm", VehicleIntent.Arm), ("Disarm", VehicleIntent.Disarm),
        };

        public void Draw(DroneService d)
        {
            if (!Open) return;
            var vp = ImGui.GetMainViewport();
            ImGui.SetNextWindowPos(vp.WorkPos + new Vector2(10, vp.WorkSize.Y - 60), ImGuiCond.FirstUseEver, new Vector2(0, 1));
            if (ImGui.Begin("Drone", ref Open, ImGuiWindowFlags.AlwaysAutoResize))
            {
                if (d.Link == null) Txt.Colored(Colors.Gray, "Araç: " + (d.StartError ?? "kapalı"));
                else if (d.Link.Connected) Txt.Colored(Colors.Green, $"BAĞLI  ·  {d.Telemetry.Mode}  ·  {(d.Telemetry.Armed ? "ARM" : "disarm")}  ·  {d.Telemetry.AltRel:F1} m");
                else Txt.Colored(Colors.Orange, "bağlı değil: " + d.Link.TransportDescription);

                float w = ImGui.GetFontSize() * 7.5f;
                for (int i = 0; i < commands.Length; i++)
                {
                    if (i % 3 != 0) ImGui.SameLine();
                    if (ImGui.Button(commands[i].label, new Vector2(w, 0))) d.Submit(commands[i].intent, "fare");
                }
                ImGui.Separator();
                ImGui.Checkbox("Klavye kısayolları", ref KeyboardShortcuts);
                if (ImGui.IsItemHovered()) Txt.Tooltip("T kalkış · L iniş · Boşluk havada dur · oklar hareket · PgUp/PgDn yukarı/aşağı · Z/X sapma");
                ImGui.SameLine();
                ImGui.Checkbox("Telemetri (Tab)", ref ShowTelemetry);
                if (d.IntentPort > 0) Txt.Disabled($"Dış niyet kaynağı (EEG): UDP {d.IntentPort}");
                if (!string.IsNullOrEmpty(d.LastDecision)) Txt.Disabled(d.LastDecision);
            }
            ImGui.End();
        }

        public void DrawTelemetry(DroneService d, float top)
        {
            if (!ShowTelemetry) return;
            ImGui.SetNextWindowPos(new Vector2(10, top), ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(0.55f);
            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize |
                                           ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings;
            if (ImGui.Begin("##telemetry", flags))
            {
                if (d.Link == null) Txt.Colored(Colors.Gray, "Araç: " + (d.StartError ?? "kapalı"));
                else
                {
                    var t = d.Telemetry;
                    if (d.Link.Connected) Txt.Plain($"Araç: BAĞLI  (kalp atışı {t.HeartbeatAge:F1} s, sys {t.SysId})");
                    else
                    {
                        Txt.Colored(Colors.Orange, $"Araç: bağlı değil  ({d.Link.TransportDescription})");
                        string err = d.Link.TransportError;
                        if (!string.IsNullOrEmpty(err)) Txt.Colored(Colors.Orange, err);
                        Txt.Colored(Colors.Orange, t.HeartbeatSeen ? $"son kalp atışı {t.HeartbeatAge:F0} s önce" : "SITL açık mı? (sim_vehicle.py -v ArduCopter)");
                    }
                    if (t.HeartbeatSeen)
                    {
                        Txt.Plain($"{t.Mode}  {(t.Armed ? "ARM" : "disarm")}  {t.LandedName}  irtifa {t.AltRel:F1} m");
                        Txt.Plain($"{t.Lat:F6}, {t.Lon:F6}  yön {t.HeadingDeg:F0}°  hız {t.GroundSpeed:F1} m/s");
                        Txt.Plain($"GPS fix {t.GpsFix}, {t.Satellites} uydu   batarya {(double.IsNaN(t.BatteryVoltage) ? "-" : t.BatteryVoltage.ToString("F1") + " V")}" +
                                   (t.BatteryRemaining >= 0 ? $" %{t.BatteryRemaining}" : ""));
                        Txt.Plain(d.Executor.State);
                    }
                }
                if (AppClock.Now - d.LastMessageTime < 5) Txt.Colored(Colors.Cyan, "» " + d.LastMessage);
            }
            ImGui.End();
        }
    }
}
