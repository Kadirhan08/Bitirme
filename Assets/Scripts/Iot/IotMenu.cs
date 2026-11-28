using System.Collections.Generic;
using UnityEngine;
using VrCommand.Iot;

[DefaultExecutionOrder(91)]
public class IotMenu : MonoBehaviour
{
    [Header("HUD yerleşimi (derece; yaw sağa +, pitch yukarı +)")]
    public float buttonYaw = 26f;
    public float buttonPitch = -3f;
    public float listYaw = 4f;
    public float listPitch = 12f;
    [Tooltip("Panel genişliği (derece)")]
    public float panelWidth = 30f;
    public float rowHeight = 4.2f;
    public float rowGap = 1f;
    [Tooltip("Listede bir sayfadaki en çok satır")]
    public int maxRows = 6;

    [Header("Durum (salt okunur)")]
    [SerializeField] string view = "kapalı";
    [SerializeField] string selected = "-";

    public static IotMenu Instance { get; private set; }

    enum View { Closed, List, Device, Approve }
    View current = View.Closed;
    string deviceId;
    string schemaSignature = "";
    int page;

    GazeButton button;
    HudMenu menu;
    TextMesh statusText, titleText;
    readonly List<System.Action> refreshers = new List<System.Action>();
    readonly List<GazeButton> commandButtons = new List<GazeButton>();
    IotHubBehaviour hubB;

    void Awake() { Instance = this; }

    void Start()
    {
        var hud = HeadHud.Ensure();
        button = hud.CreateButton("IotButton", "IoT", buttonYaw, buttonPitch, 13f, 4.5f);
        button.Selected += () => { if (current == View.Closed) ShowList(); else Close(); };
        statusText = hud.CreateText("IotStatus", buttonYaw, buttonPitch - 3.8f, TextAnchor.UpperCenter, 0.9f);
        menu = new HudMenu(hud, "IotMenu");
        hubB = IotHubBehaviour.Instance != null ? IotHubBehaviour.Instance : FindObjectOfType<IotHubBehaviour>();
        if (hubB != null)
        {
            hubB.ListChanged += OnListChanged;
            hubB.DeviceUpdated += OnDeviceUpdated;
            hubB.CommandResult += OnCommandResult;
            hubB.Message += (m, warn) => Toast(m, warn ? Color.yellow : Color.cyan);
        }
        RefreshButton();
    }

    IotHub Hub => hubB != null ? hubB.Hub : null;

    public void Close()
    {
        if (menu == null) return;
        menu.Show(false);
        current = View.Closed;
        view = "kapalı";
        if (button != null) button.Active = false;
    }

    void Open(View v)
    {
        CameraMenu.Instance?.ShowList(false);
        DroneMenu.Instance?.CloseMenu();
        current = v;
        view = v.ToString();
        menu.Show(true);
        button.Active = true;
    }

    public void ShowList()
    {
        Open(View.List);
        deviceId = null;
        BuildList();
    }

    void BuildList()
    {
        menu.Clear();
        refreshers.Clear();
        commandButtons.Clear();
        float w = 24f;
        var rows = new List<(string label, System.Action act, bool interactable)>();
        var hub = Hub;
        if (hub == null)
        {
            string err = hubB != null && hubB.StartError != null ? hubB.StartError : "IoT hub kapalı";
            rows.Add((Wrap(err, 30), null, false));
        }
        else
        {
            foreach (var d in hub.GetDevices(IotApproval.Pending))
            {
                var id = d.Id;
                rows.Add(("Yeni: " + d.DisplayName + " (onayla?)", () => ShowApprove(id), true));
            }
            foreach (var d in hub.GetDevices())
            {
                var id = d.Id;
                rows.Add((d.DisplayName + (d.Online ? "" : "  · çevrimdışı"), () => ShowDevice(id), true));
            }
            if (rows.Count == 0) rows.Add(("Kendini tanıtan cihaz yok", null, false));
        }
        int pages = Mathf.Max(1, (rows.Count + maxRows - 1) / maxRows);
        page = Mathf.Clamp(page, 0, pages - 1);
        int i = 0;
        for (int r = page * maxRows; r < Mathf.Min(rows.Count, (page + 1) * maxRows); r++)
        {
            var row = rows[r];
            var b = menu.Add(row.label, row.act, i++, 1, listYaw, listPitch, w, rowHeight, rowGap);
            b.Interactable = row.interactable;
        }
        if (pages > 1) menu.Add($"Sonraki sayfa ({page + 1}/{pages})", () => { page = (page + 1) % pages; BuildList(); }, i++, 1, listYaw, listPitch, w, rowHeight, rowGap);
        menu.Add("Listeyi kapat", Close, i, 1, listYaw, listPitch, w, rowHeight, rowGap);
    }

    void ShowApprove(string id)
    {
        var d = Hub?.GetDevice(id);
        if (d == null) { ShowList(); return; }
        Open(View.Approve);
        deviceId = id;
        selected = d.DisplayName;
        menu.Clear();
        refreshers.Clear();
        commandButtons.Clear();
        var labels = new List<string>();
        foreach (var c in d.Commands) labels.Add(c.Label);
        var t = menu.AddText("IotApproveTitle", listYaw, listPitch + 2.8f, TextAnchor.LowerCenter, 1f);
        t.text = $"Yeni cihaz: {d.DisplayName}\n{d.Type}  ·  {d.Id}  ·  {d.Endpoint?.Address}\n" + Wrap("Komutlar: " + string.Join(", ", labels), 44);
        t.color = Color.yellow;
        float half = (panelWidth - rowGap) / 2f;
        float x0 = listYaw - panelWidth / 2f + half / 2f;
        menu.AddAt("Kabul et", () => { Hub?.Accept(id); Toast(d.DisplayName + " kabul edildi", Color.green); ShowDevice(id); }, x0, listPitch, half, rowHeight);
        menu.AddAt("Reddet", () => { Hub?.Reject(id); Toast(d.DisplayName + " reddedildi", new Color(1f, 0.5f, 0.2f)); ShowList(); }, x0 + half + rowGap, listPitch, half, rowHeight);
        menu.AddAt("◂ Geri", ShowList, listYaw, listPitch - (rowHeight + rowGap), panelWidth, rowHeight);
    }

    public bool OpenDevice(string id)
    {
        var d = Hub?.GetDevice(id);
        if (d == null) { Toast("IoT cihazı yok: " + id, Color.red); return false; }
        if (d.Approval == IotApproval.Pending) ShowApprove(id);
        else ShowDevice(id);
        return true;
    }

    void ShowDevice(string id)
    {
        var d = Hub?.GetDevice(id);
        if (d == null || d.Approval != IotApproval.Accepted) { ShowList(); return; }
        Open(View.Device);
        deviceId = id;
        selected = d.DisplayName;
        schemaSignature = Signature(d);
        menu.Clear();
        refreshers.Clear();
        commandButtons.Clear();

        titleText = menu.AddText("IotTitle", listYaw, listPitch + 2.8f, TextAnchor.LowerCenter, 1.05f);
        refreshers.Add(() =>
        {
            var x = Hub?.GetDevice(id);
            if (x == null) return;
            titleText.text = x.DisplayName + (x.Online ? "" : "  (çevrimdışı)");
            titleText.color = x.Online ? Color.white : new Color(1f, 0.6f, 0.3f);
        });

        float W = panelWidth, H = rowHeight, step = rowHeight + rowGap;
        float left = listYaw - W / 2f;
        float pitch = listPitch;
        int shown = 0;
        foreach (var spec0 in d.Commands)
        {
            if (shown >= 7) { Toast(d.DisplayName + ": ilk 7 komut gösteriliyor", Color.yellow); break; }
            var spec = spec0;
            switch (spec.Type)
            {
                case IotCommandType.Button:
                {
                    var b = menu.AddAt(spec.Label, () => Send(id, spec, null), listYaw, pitch, W, H);
                    commandButtons.Add(b);
                    break;
                }
                case IotCommandType.Toggle:
                {
                    GazeButton b = null;
                    b = menu.AddAt(spec.Label, () => Send(id, spec, !(Current(id, spec) is bool on && on)), listYaw, pitch, W, H);
                    commandButtons.Add(b);
                    refreshers.Add(() =>
                    {
                        var v = Current(id, spec);
                        b.Label = spec.Label + ": " + spec.Format(v);
                        b.Active = v is bool on && on;
                    });
                    break;
                }
                case IotCommandType.Slider:
                {
                    float bw = 7f, mid = W - 2 * bw - 2 * rowGap;
                    var minus = menu.AddAt("−", () => Send(id, spec, Num(id, spec) - spec.Step), left + bw / 2f, pitch, bw, H);
                    var plus = menu.AddAt("+", () => Send(id, spec, Num(id, spec) + spec.Step), left + W - bw / 2f, pitch, bw, H);
                    var val = menu.AddText("IotVal_" + spec.Id, left + bw + rowGap + mid / 2f, pitch, TextAnchor.MiddleCenter, 1.15f);
                    commandButtons.Add(minus); commandButtons.Add(plus);
                    refreshers.Add(() =>
                    {
                        double v = Num(id, spec);
                        val.text = spec.Label + ": " + spec.Format(v);
                        minus.Interactable = v > spec.Min + 1e-9 && IsOnline(id);
                        plus.Interactable = v < spec.Max - 1e-9 && IsOnline(id);
                    });
                    break;
                }
                case IotCommandType.Enum:
                {
                    GazeButton b = null;
                    b = menu.AddAt(spec.Label, () =>
                    {
                        int k = spec.Options.IndexOf(Current(id, spec) as string);
                        Send(id, spec, spec.Options[(k + 1) % spec.Options.Count]);
                    }, listYaw, pitch, W, H);
                    commandButtons.Add(b);
                    refreshers.Add(() => b.Label = spec.Label + ": " + spec.Format(Current(id, spec)) + "  ▸");
                    break;
                }
            }
            pitch -= step;
            shown++;
        }
        if (d.Commands.Count == 0)
        {
            var t = menu.AddText("IotNoCmd", listYaw, pitch, TextAnchor.MiddleCenter, 1f);
            t.text = "Cihaz komut bildirmedi";
            pitch -= step;
        }
        float half = (W - rowGap) / 2f;
        menu.AddAt("◂ Liste", ShowList, left + half / 2f, pitch, half, H);
        menu.AddAt("Kapat", Close, left + half + rowGap + half / 2f, pitch, half, H);
        RefreshDevice();
    }

    static string Signature(IotDevice d)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in d.Commands) sb.Append(MiniJson.Serialize(c.ToJson())).Append('|');
        return sb.ToString();
    }

    object Current(string id, IotCommandSpec spec)
    {
        var d = Hub?.GetDevice(id);
        return d != null && d.State.TryGetValue(spec.Id, out var v) ? v : null;
    }

    double Num(string id, IotCommandSpec spec) => Current(id, spec) is double x ? x : spec.Min;

    bool IsOnline(string id) { var d = Hub?.GetDevice(id); return d != null && d.Online; }

    void RefreshDevice()
    {
        bool online = IsOnline(deviceId);
        foreach (var b in commandButtons) b.Interactable = online;
        foreach (var r in refreshers) r();
    }

    void Send(string id, IotCommandSpec spec, object value)
    {
        var hub = Hub;
        if (hub == null) { Toast("IoT hub kapalı", Color.red); return; }
        long r = hub.SendCommand(id, spec.Id, value, out string err);
        if (r == 0) { Toast(err, Color.red); return; }
        Toast(spec.Label + (spec.Type == IotCommandType.Button ? "" : " → " + spec.Format(spec.Normalize(value, out var nv, out _) ? nv : value)) + " gönderildi…", Color.cyan);
    }

    void OnListChanged()
    {
        RefreshButton();
        switch (current)
        {
            case View.List: BuildList(); break;
            case View.Approve:
            {
                var d = Hub?.GetDevice(deviceId);
                if (d == null) ShowList();
                else if (d.Approval == IotApproval.Accepted) ShowDevice(deviceId);
                break;
            }
            case View.Device:
            {
                var d = Hub?.GetDevice(deviceId);
                if (d == null) { Toast(selected + " listeden çıktı", new Color(1f, 0.5f, 0.2f)); ShowList(); }
                else if (Signature(d) != schemaSignature) ShowDevice(deviceId);
                else RefreshDevice();
                break;
            }
        }
    }

    void OnDeviceUpdated(string id)
    {
        if (current == View.Device && id == deviceId) RefreshDevice();
    }

    void OnCommandResult(IotEvent e)
    {
        var d = Hub?.GetDevice(e.DeviceId);
        string name = d != null ? d.DisplayName : e.DeviceId;
        var spec = d?.FindCommand(e.CommandId);
        string label = spec != null ? spec.Label : e.CommandId;
        if (e.Ok)
        {
            string v = spec != null && spec.Type != IotCommandType.Button && d.State.TryGetValue(spec.Id, out var x) ? ": " + spec.Format(x) : " çalıştı";
            Toast("✓ " + name + " · " + label + v, Color.green);
        }
        else Toast("✗ " + name + " · " + label + ": " + (string.IsNullOrEmpty(e.Message) ? "hata" : e.Message), Color.red);
    }

    void RefreshButton()
    {
        if (button == null) return;
        var hub = Hub;
        if (hub == null) { button.Label = "IoT"; return; }
        int n = hub.GetDevices().Count, p = hub.GetDevices(IotApproval.Pending).Count;
        button.Label = p > 0 ? $"IoT · {p} yeni" : n > 0 ? $"IoT ({n})" : "IoT";
    }

    string toast; Color toastColor; float toastUntil;
    public void Toast(string msg, Color c) { toast = Wrap(msg, 40); toastColor = c; toastUntil = Time.unscaledTime + 3f; Debug.Log("[IotMenu] " + msg); }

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

    float nextPoll;
    void Update()
    {
        if (statusText == null) return;
        if (current == View.Device && Time.unscaledTime > nextPoll) { nextPoll = Time.unscaledTime + 1f; RefreshDevice(); }
        if (Time.unscaledTime < toastUntil) { statusText.text = toast; statusText.color = toastColor; }
        else statusText.text = "";
    }

    void OnDestroy()
    {
        if (hubB != null)
        {
            hubB.ListChanged -= OnListChanged;
            hubB.DeviceUpdated -= OnDeviceUpdated;
            hubB.CommandResult -= OnCommandResult;
        }
        if (Instance == this) Instance = null;
    }
}
