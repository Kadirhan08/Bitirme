using System;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Util;
using VrCommand.Iot;

namespace VrCommand.Desktop.Services
{
    /// <summary>Desktop port of Assets/Scripts/Iot/IotHubBehaviour.cs (the hub itself is the shared Core).</summary>
    public sealed class IotService : IDisposable
    {
        public IotHub Hub { get; private set; }
        public string StartError { get; private set; }
        public string Status { get; private set; } = "-";

        public event Action ListChanged;
        public event Action<string> DeviceUpdated;
        public event Action<IotEvent> CommandResult;
        public event Action<string, bool> Message;

        public void Start(IotConfig c)
        {
            if (!c.enabled) { StartError = "IoT kapalı (vr_command.json → iot.enabled)"; Status = StartError; return; }
            Hub = new IotHub(new IotHubOptions
            {
                Port = c.port, SharedKey = c.sharedKey ?? "", RequireKey = c.requireKey, AutoAccept = c.autoAccept,
                HubName = c.hubName, Mdns = c.mdns, OfflineFactor = c.offlineFactor, RemoveAfterSec = c.removeAfterSec,
                DevicesFile = AppConfig.Resolve(c.devicesFile) ?? "",
            });
            if (!Hub.Start())
            {
                StartError = Hub.StartError;
                Status = StartError;
                Log.Error("[IoT] " + StartError);
                Hub = null;
                return;
            }
            Status = $"UDP {Hub.Port}, mDNS: {Hub.MdnsStatus}";
            Log.Info("[IoT] hub açıldı: " + Status);
        }

        /// <summary>Main thread, every loop: drains hub events. Returns true if anything happened.</summary>
        public bool Update()
        {
            if (Hub == null) return false;
            bool any = false, list = false;
            while (Hub.Events.TryDequeue(out var e))
            {
                any = true;
                switch (e.Kind)
                {
                    case IotEventKind.ListChanged: list = true; break;
                    case IotEventKind.DeviceUpdated: DeviceUpdated?.Invoke(e.DeviceId); break;
                    case IotEventKind.PendingApproval:
                        list = true;
                        Message?.Invoke("Yeni cihaz: " + e.Message + " (IoT → onayla)", false);
                        break;
                    case IotEventKind.CommandResult:
                        CommandResult?.Invoke(e);
                        DeviceUpdated?.Invoke(e.DeviceId);
                        break;
                    case IotEventKind.Warning:
                        Log.Warn("[IoT] " + Describe(e));
                        Message?.Invoke(Describe(e), true);
                        break;
                    default:
                        Log.Info("[IoT] " + Describe(e));
                        break;
                }
            }
            if (list) ListChanged?.Invoke();
            return any;
        }

        public string Describe(IotEvent e)
        {
            if (string.IsNullOrEmpty(e.DeviceId)) return e.Message;
            var d = Hub?.GetDevice(e.DeviceId);
            return (d != null ? d.DisplayName : e.DeviceId) + ": " + e.Message;
        }

        public void Dispose()
        {
            Hub?.Stop();
            Hub = null;
        }
    }
}
