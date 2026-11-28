using UnityEngine;
using VrCommand.Vehicle;

public class DroneMenu : MonoBehaviour
{
    [Header("HUD yerleşimi (derece)")]
    public float buttonYaw = 26f;
    public float buttonPitch = 7f;
    public float telemetryYaw = -32f;
    public float telemetryPitch = 18f;
    public float menuYaw = -14f;
    public float menuPitch = 8f;
    [Tooltip("Telemetri yazısını göster (T değil: Tab ile aç/kapat)")]
    public bool showTelemetry = true;
    public KeyCode telemetryKey = KeyCode.Tab;

    public static DroneMenu Instance { get; private set; }
    GazeButton button;
    HudMenu menu;
    TextMesh telemetryText;

    static readonly (string label, VehicleIntent intent)[] commands =
    {
        ("Kalkış", VehicleIntent.Takeoff), ("Havada dur", VehicleIntent.Hover), ("İniş", VehicleIntent.Land),
        ("İleri", VehicleIntent.Forward), ("Geri", VehicleIntent.Back), ("Eve dön (RTL)", VehicleIntent.Rtl),
        ("Sol", VehicleIntent.Left), ("Sağ", VehicleIntent.Right), ("Yukarı", VehicleIntent.Up),
        ("Sola dön", VehicleIntent.YawLeft), ("Sağa dön", VehicleIntent.YawRight), ("Aşağı", VehicleIntent.Down),
        ("Arm", VehicleIntent.Arm), ("Disarm", VehicleIntent.Disarm),
    };

    void Awake() { Instance = this; }

    void Start()
    {
        var hud = HeadHud.Ensure();
        telemetryText = hud.CreateText("Telemetry", telemetryYaw, telemetryPitch, TextAnchor.UpperLeft, 0.85f);
        button = hud.CreateButton("DroneButton", "Drone", buttonYaw, buttonPitch, 13f, 4.5f);
        button.Selected += () => { if (menu.Visible) CloseMenu(); else OpenMenu(); };
        menu = new HudMenu(hud, "DroneCommands");
        int i = 0;
        foreach (var c in commands)
        {
            var intent = c.intent;
            menu.Add(c.label, () => Send(intent), i++, 3, menuYaw, menuPitch, 13f, 4.2f, 1f);
        }
        menu.Add("Menüyü kapat", CloseMenu, i, 3, menuYaw, menuPitch, 13f, 4.2f, 1f);
    }

    public void OpenMenu()
    {
        CameraMenu.Instance?.ShowList(false);
        IotMenu.Instance?.Close();
        menu.Show(true);
        button.Active = true;
    }

    public void CloseMenu()
    {
        if (menu == null) return;
        menu.Show(false);
        if (button != null) button.Active = false;
    }

    void Send(VehicleIntent intent)
    {
        var v = VehicleLinkBehaviour.Instance;
        if (v == null) { Debug.LogWarning("[DroneMenu] Sahnede VehicleLinkBehaviour yok"); return; }
        v.Submit(intent, "bakış");
    }

    void Update()
    {
        if (Input.GetKeyDown(telemetryKey)) showTelemetry = !showTelemetry;
        telemetryText.gameObject.SetActive(showTelemetry);
        if (!showTelemetry) return;
        var v = VehicleLinkBehaviour.Instance;
        if (v == null || !v.isActiveAndEnabled || v.Link == null)
        {
            telemetryText.text = "Araç: " + (v != null && v.StartError != null ? v.StartError : "VehicleLinkBehaviour yok");
            telemetryText.color = Color.gray;
            return;
        }
        var t = v.Telemetry;
        string head;
        if (v.Link.Connected)
        {
            head = $"Araç: BAĞLI  (kalp atışı {t.HeartbeatAge:F1} s, sys {t.SysId})";
            telemetryText.color = Color.white;
        }
        else
        {
            string err = v.Link.TransportError;
            head = $"Araç: bağlı değil  ({v.Link.TransportDescription})" + (string.IsNullOrEmpty(err) ? "" : "\n" + err) +
                   (t.HeartbeatSeen ? $"\nson kalp atışı {t.HeartbeatAge:F0} s önce" : "\nSITL açık mı? (sitl\\start_sitl.cmd)");
            telemetryText.color = new Color(1f, 0.6f, 0.3f);
        }
        string body = t.HeartbeatSeen
            ? $"\n{t.Mode}  {(t.Armed ? "ARM" : "disarm")}  {t.LandedName}  irtifa {t.AltRel:F1} m" +
              $"\n{t.Lat:F6}, {t.Lon:F6}  yön {t.HeadingDeg:F0}°  hız {t.GroundSpeed:F1} m/s" +
              $"\nGPS fix {t.GpsFix}, {t.Satellites} uydu   batarya {(double.IsNaN(t.BatteryVoltage) ? "-" : t.BatteryVoltage.ToString("F1") + " V")}" +
              (t.BatteryRemaining >= 0 ? $" %{t.BatteryRemaining}" : "") +
              $"\n{v.Executor.State}"
            : "";
        string msg = Time.unscaledTime - v.LastMessageTime < 5f ? "\n» " + v.LastMessage : "";
        telemetryText.text = head + body + msg;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }
}
