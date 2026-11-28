using System;
using System.Collections.Concurrent;
using VrCommand.Desktop.Config;
using VrCommand.Desktop.Util;
using VrCommand.Vehicle;

namespace VrCommand.Desktop.Services
{
    /// <summary>Desktop port of Assets/Scripts/Vehicle/VehicleLinkBehaviour.cs (logic unchanged; Core is shared).</summary>
    public sealed class DroneService : IDisposable
    {
        public VehicleLink Link { get; private set; }
        public IntentArbiter Arbiter { get; private set; }
        public IntentExecutor Executor { get; private set; }
        public Telemetry Telemetry { get; private set; } = new Telemetry();
        public string LastMessage { get; private set; } = "";
        public double LastMessageTime { get; private set; } = double.NegativeInfinity;
        public string LastDecision { get; private set; } = "";
        public string StartError { get; private set; }
        public int IntentPort => udpSource?.Port ?? 0;
        /// <summary>Raised on the main thread for messages worth a toast.</summary>
        public event Action<string, bool> Message;

        UdpIntentSource udpSource;
        readonly ConcurrentQueue<string> messages = new ConcurrentQueue<string>();

        public void Start(VehicleConfig cfg, string connectionOverride = null)
        {
            if (!cfg.enabled) { StartError = "araç bağlantısı kapalı (vr_command.json → vehicle.enabled)"; return; }
            string connection = string.IsNullOrWhiteSpace(connectionOverride) ? cfg.connection : connectionOverride;
            try
            {
                Link = new VehicleLink(connection);
                Link.StatusText += s => messages.Enqueue("araç: " + s);
                Link.CommandAck += (c, r) => { if (c != MavConst.MAV_CMD_SET_MESSAGE_INTERVAL) messages.Enqueue(MavConst.CommandName(c) + ": " + MavConst.ResultName(r)); };
                Link.Start();
            }
            catch (Exception e)
            {
                StartError = "bağlantı açılamadı: " + e.Message;
                Log.Error("[Drone] " + StartError);
                Link = null;
                return;
            }
            Arbiter = new IntentArbiter();
            Executor = new IntentExecutor(Link) { TakeoffAlt = cfg.takeoffAlt, Speed = cfg.speed, YawRate = cfg.yawRate, MoveTime = cfg.moveTime };
            Executor.Log += s => messages.Enqueue(s);
            if (cfg.intentUdpPort > 0)
            {
                try { udpSource = new UdpIntentSource(cfg.intentUdpPort); udpSource.Start(); }
                catch (Exception e) { Log.Warn("[Drone] niyet UDP portu açılamadı: " + e.Message); udpSource = null; }
            }
            Log.Info($"[Drone] {Link.TransportDescription} bağlantısı açıldı" + (udpSource != null ? $", niyet UDP {cfg.intentUdpPort}" : ""));
        }

        public IntentDecision Submit(string word, string source)
        {
            double now = MonoClock.Seconds;
            if (Link == null) return Note(new IntentDecision { Accepted = false, Reason = StartError ?? "bağlantı yok" }, word, source);
            if (!Link.Connected) return Note(new IntentDecision { Accepted = false, Reason = "araçtan kalp atışı yok" }, word, source);
            var d = Arbiter.Submit(word, now, now);
            if (d.Accepted) Executor.Execute(d.Intent, now);
            return Note(d, word, source);
        }

        public IntentDecision Submit(VehicleIntent intent, string source) => Submit(IntentVocab.Word(intent), source);

        IntentDecision Note(IntentDecision d, string word, string source)
        {
            LastDecision = $"{source}: {word} → {(d.Accepted ? "kabul" : "red (" + d.Reason + ")")}";
            Log.Info("[Drone] " + LastDecision);
            if (!d.Accepted) Post(word + " reddedildi: " + d.Reason, true);
            return d;
        }

        void Post(string s, bool warn)
        {
            LastMessage = s;
            LastMessageTime = AppClock.Now;
            Message?.Invoke(s, warn);
        }

        /// <summary>Main thread, every loop. Returns true if anything changed.</summary>
        public bool Update()
        {
            if (Link == null) return false;
            bool changed = false;
            double now = MonoClock.Seconds;
            var t = Link.Snapshot();
            Telemetry = t;
            if (Link.Connected) { Arbiter.LinkSeen(now); Arbiter.VehicleState(t.Armed, t.LandedState, now); }
            if (Arbiter.CheckLinkLost(now)) { Post("bağlantı koptu: havada dur istendi", true); Executor.Execute(VehicleIntent.Hover, now); changed = true; }
            Executor.Tick(now);
            if (udpSource != null)
                while (udpSource.Queue.TryDequeue(out var item)) { Submit(item.Word, item.Source); changed = true; }
            while (messages.TryDequeue(out var m)) { Post(m, false); Log.Info("[Drone] " + m); changed = true; }
            return changed;
        }

        public void Dispose()
        {
            udpSource?.Dispose();
            udpSource = null;
            Link?.Dispose();
            Link = null;
        }
    }
}
