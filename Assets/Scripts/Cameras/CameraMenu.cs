using UnityEngine;

[DefaultExecutionOrder(90)]
public class CameraMenu : MonoBehaviour
{
    [Header("HUD yerleşimi (derece; yaw sağa +, pitch yukarı +)")]
    public float buttonYaw = 26f;
    public float buttonPitch = 17f;
    public float listYaw = 4f;
    public float listPitch = 12f;
    [Tooltip("Görüntü bu kadar saniye gelmezse durum satırında uyarı")]
    public float staleAfter = 2f;

    [Header("Durum (salt okunur)")]
    [SerializeField] string active = "Passthrough";
    [SerializeField] string sourceStatus = "-";

    public static CameraMenu Instance { get; private set; }
    GazeButton button;
    HudMenu list;
    TextMesh statusText;
    FfmpegVideoSource source;
    CameraEntry activeEntry;

    void Awake() { Instance = this; }

    void Start()
    {
        var hud = HeadHud.Ensure();
        button = hud.CreateButton("CameraButton", "Kameralar", buttonYaw, buttonPitch, 13f, 4.5f);
        button.Selected += () => ShowList(!list.Visible);
        statusText = hud.CreateText("CameraStatus", buttonYaw, buttonPitch - 3.8f, TextAnchor.UpperCenter, 0.9f);
        list = new HudMenu(hud, "CameraList");
        BuildList();
        GazeOnCameraFeed.ViewChanged += OnViewChanged;
        if (AppConfig.LoadError != null) Toast(AppConfig.LoadError, Color.yellow);
    }

    void BuildList()
    {
        list.Clear();
        int i = 0;
        list.Add("Passthrough (gözlük)", ShowPassthrough, i++, 1, listYaw, listPitch, 24f, 4.2f, 1f);
        foreach (var cam in AppConfig.Data.cameras)
        {
            var c = cam;
            list.Add(string.IsNullOrEmpty(c.name) ? c.id : c.name, () => Open(c), i++, 1, listYaw, listPitch, 24f, 4.2f, 1f);
        }
        list.Add("Listeyi kapat", () => ShowList(false), i, 1, listYaw, listPitch, 24f, 4.2f, 1f);
        RefreshActive();
    }

    public void ShowList(bool on)
    {
        if (on) { DroneMenu.Instance?.CloseMenu(); IotMenu.Instance?.Close(); }
        list.Show(on);
        button.Active = on;
    }

    public bool Open(string id)
    {
        var c = AppConfig.FindCamera(id);
        if (c == null) { Toast("Kamera bulunamadı: " + id, Color.red); return false; }
        Open(c);
        return true;
    }

    public void Open(CameraEntry c)
    {
        ShowList(false);
        var feed = GazeOnCameraFeed.Instance;
        if (feed == null) { Toast("GazeOnCameraFeed sahnede yok", Color.red); return; }
        StopSource();
        source = new FfmpegVideoSource(string.IsNullOrEmpty(c.name) ? c.id : c.name, c.url, c.format)
        {
            FfmpegPath = string.IsNullOrEmpty(AppConfig.Data.ffmpegPath) ? "ffmpeg" : AppConfig.Data.ffmpegPath,
            ExtraInputArgs = c.extraInputArgs ?? "",
        };
        string err = source.Start();
        if (err != null) { Toast(err, Color.red); source = null; return; }
        activeEntry = c;
        feed.ShowRemote(source, c.hfov, source.Name);
        Toast("Bağlanılıyor: " + source.Name, Color.cyan);
        RefreshActive();
    }

    public void ShowPassthrough()
    {
        ShowList(false);
        var feed = GazeOnCameraFeed.Instance;
        if (feed != null) feed.ShowPassthrough();
        else StopSource();
        if (feed != null && !feed.HasPassthrough) Toast("Gözlük kamerası açılamadı (SteamVR → Ayarlar → Kamera)", Color.yellow);
    }

    void OnViewChanged(GazeOnCameraFeed.View v)
    {
        if (v == GazeOnCameraFeed.View.Headset) StopSource();
        RefreshActive();
    }

    void StopSource()
    {
        if (source != null) { source.Stop(); source = null; }
        activeEntry = null;
        RefreshActive();
    }

    void RefreshActive()
    {
        active = activeEntry != null ? activeEntry.name : "Passthrough";
        if (list == null) return;
        for (int i = 0; i < list.Buttons.Count; i++)
        {
            var b = list.Buttons[i];
            int camIndex = i - 1;
            b.Active = activeEntry == null ? i == 0
                     : camIndex >= 0 && camIndex < AppConfig.Data.cameras.Length && AppConfig.Data.cameras[camIndex] == activeEntry;
        }
    }

    string toast; Color toastColor; float toastUntil;
    public void Toast(string msg, Color c) { toast = Wrap(msg, 42); toastColor = c; toastUntil = Time.unscaledTime + 3f; Debug.Log("[CameraMenu] " + msg); }

    static string Wrap(string s, int width)
    {
        if (string.IsNullOrEmpty(s) || s.Length <= width) return s;
        var sb = new System.Text.StringBuilder();
        int col = 0;
        foreach (var word in s.Split(' '))
        {
            if (col > 0 && col + 1 + word.Length > width) { sb.Append('\n'); col = 0; }
            else if (col > 0) { sb.Append(' '); col++; }
            sb.Append(word); col += word.Length;
        }
        return sb.ToString();
    }

    void Update()
    {
        var feed = GazeOnCameraFeed.Instance;
        string line;
        Color color = Color.white;
        if (source != null)
        {
            sourceStatus = source.Status;
            float age = feed != null ? feed.RemoteFrameAge : float.PositiveInfinity;
            if (source.FrameCount == 0) { line = source.Name + "\n" + Wrap(source.Status, 42); color = Color.yellow; }
            else if (age > staleAfter) { line = source.Name + ": görüntü gelmiyor (" + age.ToString("F0") + " s)\n" + Wrap(source.Status, 42); color = new Color(1f, 0.5f, 0.2f); }
            else line = source.Name;
        }
        else { sourceStatus = "-"; line = "Passthrough"; }
        if (Time.unscaledTime < toastUntil) { line = toast + "\n" + line; color = toastColor; }
        statusText.text = line;
        statusText.color = color;
    }

    void OnDestroy()
    {
        GazeOnCameraFeed.ViewChanged -= OnViewChanged;
        StopSource();
        if (Instance == this) Instance = null;
    }

    void OnApplicationQuit() { StopSource(); }
}
