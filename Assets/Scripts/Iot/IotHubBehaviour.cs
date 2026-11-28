using System;
using System.IO;
using UnityEngine;
using VrCommand.Iot;

[DefaultExecutionOrder(70)]
public class IotHubBehaviour : MonoBehaviour
{
    [Header("Durum (salt okunur)")]
    [SerializeField] string status = "-";
    [SerializeField] int deviceCount;
    [SerializeField] int pendingCount;

    public static IotHubBehaviour Instance { get; private set; }
    public IotHub Hub { get; private set; }
    public string StartError { get; private set; }

    public event Action ListChanged;
    public event Action<string> DeviceUpdated;
    public event Action<string> PendingApproval;
    public event Action<IotEvent> CommandResult;
    public event Action<string, bool> Message;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (FindObjectOfType<IotHubBehaviour>() != null || FindObjectOfType<CameraMenu>() == null) return;
        if (!AppConfig.Data.iot.enabled) { Debug.Log("[IoT] kapalı (vr_command.json → iot.enabled)"); return; }
        var go = new GameObject("IoT");
        go.AddComponent<IotHubBehaviour>();
        if (FindObjectOfType<IotMenu>() == null) go.AddComponent<IotMenu>();
    }

    void Awake() { Instance = this; }

    void Start()
    {
        var c = AppConfig.Data.iot;
        if (!c.enabled) { StartError = "IoT kapalı (vr_command.json → iot.enabled)"; status = StartError; enabled = false; return; }
        string file = c.devicesFile;
        if (!string.IsNullOrWhiteSpace(file) && !Path.IsPathRooted(file)) file = Path.Combine(Application.streamingAssetsPath, file);
        Hub = new IotHub(new IotHubOptions
        {
            Port = c.port, SharedKey = c.sharedKey ?? "", RequireKey = c.requireKey, AutoAccept = c.autoAccept,
            HubName = c.hubName, Mdns = c.mdns, OfflineFactor = c.offlineFactor, RemoveAfterSec = c.removeAfterSec,
            DevicesFile = file ?? "",
        });
        if (!Hub.Start())
        {
            StartError = Hub.StartError;
            status = StartError;
            Debug.LogError("[IoT] " + StartError);
            Hub = null;
            return;
        }
        status = $"UDP {Hub.Port}, mDNS: {Hub.MdnsStatus}";
        Debug.Log("[IoT] hub açıldı: " + status);
    }

    void Update()
    {
        if (Hub == null) return;
        bool list = false;
        while (Hub.Events.TryDequeue(out var e))
        {
            switch (e.Kind)
            {
                case IotEventKind.ListChanged: list = true; break;
                case IotEventKind.DeviceUpdated: DeviceUpdated?.Invoke(e.DeviceId); break;
                case IotEventKind.PendingApproval:
                    list = true;
                    PendingApproval?.Invoke(e.Message);
                    Message?.Invoke("Yeni cihaz: " + e.Message + " (IoT → onayla)", false);
                    break;
                case IotEventKind.CommandResult:
                    CommandResult?.Invoke(e);
                    DeviceUpdated?.Invoke(e.DeviceId);
                    break;
                case IotEventKind.Warning:
                    Debug.LogWarning("[IoT] " + Describe(e));
                    Message?.Invoke(Describe(e), true);
                    break;
                default:
                    Debug.Log("[IoT] " + Describe(e));
                    break;
            }
        }
        if (list)
        {
            deviceCount = Hub.GetDevices().Count;
            pendingCount = Hub.GetDevices(IotApproval.Pending).Count;
            ListChanged?.Invoke();
        }
    }

    string Describe(IotEvent e)
    {
        if (string.IsNullOrEmpty(e.DeviceId)) return e.Message;
        var d = Hub?.GetDevice(e.DeviceId);
        return (d != null ? d.DisplayName : e.DeviceId) + ": " + e.Message;
    }

    void OnDestroy()
    {
        Hub?.Stop();
        Hub = null;
        if (Instance == this) Instance = null;
    }

    void OnApplicationQuit() { Hub?.Stop(); }
}
