using System.Collections.Concurrent;
using UnityEngine;
using VrCommand.Vehicle;

[DefaultExecutionOrder(80)]
public class VehicleLinkBehaviour : MonoBehaviour
{
    [Tooltip("Boş değilse vr_command.json'daki bağlantı adresinin yerine geçer (ör. udp:0.0.0.0:14550).")]
    public string connectionOverride = "";
    [Tooltip("Editor'de klavyeyle komut: T kalkış, L iniş, Space havada dur, ok tuşları/PgUp/PgDn hareket, Z/X sapma.")]
    public bool keyboardInEditor = true;

    [Header("Durum (salt okunur)")]
    [SerializeField] string connection = "-";
    [SerializeField] bool connected;
    [SerializeField] string mode = "-";
    [SerializeField] bool armed;
    [SerializeField] float altitude;
    [SerializeField] string executor = "-";
    [SerializeField] string lastDecision = "-";

    public static VehicleLinkBehaviour Instance { get; private set; }
    public VehicleLink Link { get; private set; }
    public IntentArbiter Arbiter { get; private set; }
    public IntentExecutor Executor { get; private set; }
    public Telemetry Telemetry { get; private set; } = new Telemetry();
    public string LastMessage { get; private set; } = "";
    public float LastMessageTime { get; private set; } = -10f;
    public string StartError { get; private set; }

    UdpIntentSource udpSource;
    readonly ConcurrentQueue<string> messages = new ConcurrentQueue<string>();

    void Awake() { Instance = this; }

    void Start()
    {
        var cfg = AppConfig.Data.vehicle;
        if (!cfg.enabled) { StartError = "araç bağlantısı kapalı (vr_command.json → vehicle.enabled)"; enabled = false; return; }
        connection = string.IsNullOrWhiteSpace(connectionOverride) ? cfg.connection : connectionOverride;
        try
        {
            Link = new VehicleLink(connection);
            Link.StatusText += s => messages.Enqueue("araç: " + s);
            Link.CommandAck += (c, r) => { if (c != MavConst.MAV_CMD_SET_MESSAGE_INTERVAL) messages.Enqueue(MavConst.CommandName(c) + ": " + MavConst.ResultName(r)); };
            Link.Start();
        }
        catch (System.Exception e)
        {
            StartError = "bağlantı açılamadı: " + e.Message;
            Debug.LogError("[VehicleLink] " + StartError);
            Link = null;
            enabled = false;
            return;
        }
        Arbiter = new IntentArbiter();
        Executor = new IntentExecutor(Link) { TakeoffAlt = cfg.takeoffAlt, Speed = cfg.speed, YawRate = cfg.yawRate, MoveTime = cfg.moveTime };
        Executor.Log += s => messages.Enqueue(s);
        if (cfg.intentUdpPort > 0)
        {
            try { udpSource = new UdpIntentSource(cfg.intentUdpPort); udpSource.Start(); }
            catch (System.Exception e) { Debug.LogWarning("[VehicleLink] Niyet UDP portu açılamadı: " + e.Message); udpSource = null; }
        }
        Debug.Log($"[VehicleLink] {Link.TransportDescription} bağlantısı açıldı" + (udpSource != null ? $", niyet UDP {cfg.intentUdpPort}" : ""));
    }

    public IntentDecision Submit(string word, string source)
    {
        double now = MonoClock.Seconds;
        if (Link == null) return new IntentDecision { Accepted = false, Reason = StartError ?? "bağlantı yok" };
        if (!Link.Connected) return Note(new IntentDecision { Accepted = false, Reason = "araçtan kalp atışı yok" }, word, source);
        var d = Arbiter.Submit(word, now, now);
        if (d.Accepted) Executor.Execute(d.Intent, now);
        return Note(d, word, source);
    }

    public IntentDecision Submit(VehicleIntent intent, string source) => Submit(IntentVocab.Word(intent), source);

    IntentDecision Note(IntentDecision d, string word, string source)
    {
        lastDecision = $"{source}: {word} → {(d.Accepted ? "kabul" : "red (" + d.Reason + ")")}";
        Debug.Log("[VehicleLink] " + lastDecision);
        if (!d.Accepted) Post(word + " reddedildi: " + d.Reason);
        return d;
    }

    void Post(string s) { LastMessage = s; LastMessageTime = Time.unscaledTime; }

    void Update()
    {
        if (Link == null) return;
        double now = MonoClock.Seconds;
        var t = Link.Snapshot();
        Telemetry = t;
        if (Link.Connected) { Arbiter.LinkSeen(now); Arbiter.VehicleState(t.Armed, t.LandedState, now); }
        if (Arbiter.CheckLinkLost(now)) { Post("bağlantı koptu: havada dur istendi"); Executor.Execute(VehicleIntent.Hover, now); }
        Executor.Tick(now);

        if (udpSource != null)
            while (udpSource.Queue.TryDequeue(out var item)) Submit(item.Word, item.Source);
        while (messages.TryDequeue(out var m)) { Post(m); Debug.Log("[VehicleLink] " + m); }

        connected = Link.Connected; mode = t.Mode; armed = t.Armed; altitude = (float)t.AltRel; executor = Executor.State;
        if (keyboardInEditor && Application.isEditor) Keyboard();
    }

    void Keyboard()
    {
        if (Input.GetKeyDown(KeyCode.T)) Submit("takeoff", "klavye");
        if (Input.GetKeyDown(KeyCode.L)) Submit("land", "klavye");
        if (Input.GetKeyDown(KeyCode.Space)) Submit("hover", "klavye");
        if (Input.GetKeyDown(KeyCode.UpArrow)) Submit("forward", "klavye");
        if (Input.GetKeyDown(KeyCode.DownArrow)) Submit("back", "klavye");
        if (Input.GetKeyDown(KeyCode.LeftArrow)) Submit("left", "klavye");
        if (Input.GetKeyDown(KeyCode.RightArrow)) Submit("right", "klavye");
        if (Input.GetKeyDown(KeyCode.PageUp)) Submit("up", "klavye");
        if (Input.GetKeyDown(KeyCode.PageDown)) Submit("down", "klavye");
        if (Input.GetKeyDown(KeyCode.Z)) Submit("yaw_left", "klavye");
        if (Input.GetKeyDown(KeyCode.X)) Submit("yaw_right", "klavye");
    }

    void OnDestroy()
    {
        udpSource?.Dispose();
        Link?.Dispose();
        Link = null;
        if (Instance == this) Instance = null;
    }
}
