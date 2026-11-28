using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;

namespace VrCommand.Iot
{
    public class IotHubOptions
    {
        public int Port = IotProtocol.DefaultHubPort;
        public string SharedKey = "";
        public bool RequireKey = true;
        public bool AutoAccept = false;
        public string HubName = "bitirme-hub";
        public bool Mdns = true;
        public double OfflineFactor = 3;
        public double RemoveAfterSec = 300;
        public string DevicesFile = "";
        public int RetryMs = 300;
        public int MaxAttempts = 4;
    }

    public enum IotApproval { Pending, Accepted, Rejected }

    public class IotDevice
    {
        public string Id = "", Name = "", Type = "", Firmware = "", Qr = "";
        public List<IotCommandSpec> Commands = new List<IotCommandSpec>();
        public Dictionary<string, object> State = new Dictionary<string, object>();
        public IPEndPoint Endpoint;
        public int HeartbeatMs = IotProtocol.DefaultHeartbeatMs;
        public IotApproval Approval;
        public bool Online;
        public double LastSeenMs;
        public double SilentSec;

        public IotCommandSpec FindCommand(string id)
        {
            foreach (var c in Commands) if (c.Id == id) return c;
            return null;
        }

        public IotDevice Clone()
        {
            var d = (IotDevice)MemberwiseClone();
            d.Commands = new List<IotCommandSpec>(Commands);
            d.State = new Dictionary<string, object>(State);
            return d;
        }

        public string DisplayName => string.IsNullOrEmpty(Name) ? Id : Name;
    }

    public enum IotEventKind { ListChanged, DeviceUpdated, PendingApproval, CommandResult, Log, Warning }

    public class IotEvent
    {
        public IotEventKind Kind;
        public string DeviceId = "", CommandId = "", Message = "";
        public long Ref;
        public bool Ok;
        public override string ToString() => $"{Kind} {DeviceId} {CommandId} {(Kind == IotEventKind.CommandResult ? (Ok ? "ok" : "hata") : "")} {Message}".Trim();
    }

    public class IotHub : IDisposable
    {
        public readonly IotHubOptions Options;
        public readonly ConcurrentQueue<IotEvent> Events = new ConcurrentQueue<IotEvent>();
        public string StartError { get; private set; }
        public bool Running => thread != null;
        public string MdnsStatus => mdns != null ? mdns.Status : "kapalı";
        public int Port => sock != null ? ((IPEndPoint)sock.LocalEndPoint).Port : 0;

        class Known { public string Id, Name, Type; public IotApproval Approval; public string FirstSeen, LastSeen, LastIp; }
        class PendingCmd { public long Ref; public string DeviceId, CommandId; public byte[] Frame; public int Attempts; public double NextAt; }

        readonly object sync = new object();
        readonly Dictionary<string, IotDevice> devices = new Dictionary<string, IotDevice>();
        readonly Dictionary<string, Known> known = new Dictionary<string, Known>();
        readonly Dictionary<long, PendingCmd> pending = new Dictionary<long, PendingCmd>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        Socket sock;
        Thread thread;
        volatile bool stop;
        MdnsResponder mdns;
        long nextRef;

        public IotHub(IotHubOptions o) { Options = o ?? new IotHubOptions(); }

        double Now => clock.Elapsed.TotalMilliseconds;

        public bool Start()
        {
            if (thread != null) return true;
            StartError = null;
            LoadKnown();
            try
            {
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    try { sock.IOControl(-1744830452, new byte[] { 0 }, null); } catch { }
                }
                sock.Bind(new IPEndPoint(IPAddress.Any, Options.Port));
                sock.ReceiveTimeout = 100;
            }
            catch (Exception e)
            {
                StartError = $"UDP {Options.Port} açılamadı: {e.Message}";
                sock?.Close(); sock = null;
                return false;
            }
            if (string.IsNullOrEmpty(Options.SharedKey))
                Emit(IotEventKind.Warning, "", Options.RequireKey ? "sharedKey boş ama requireKey açık: hiçbir cihaz kabul edilmez"
                                                                  : "sharedKey boş: mesajlar imzasız (yalnız deneme için)");
            nextRef = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;
            stop = false;
            thread = new Thread(Loop) { IsBackground = true, Name = "IotHub" };
            thread.Start();
            if (Options.Mdns && !string.IsNullOrWhiteSpace(Options.HubName))
            {
                mdns = new MdnsResponder(Options.HubName);
                if (!mdns.Start()) Emit(IotEventKind.Warning, "", "mDNS: " + mdns.Status + " (cihazlar yayınla 'discover' ile yine bulur)");
                else Emit(IotEventKind.Log, "", "mDNS: " + mdns.Status);
            }
            Emit(IotEventKind.Log, "", $"IoT hub UDP {Port} dinliyor ({known.Count} kayıtlı karar)");
            return true;
        }

        public void Stop()
        {
            stop = true;
            mdns?.Stop(); mdns = null;
            try { sock?.Close(); } catch { }
            if (thread != null && thread != Thread.CurrentThread) thread.Join(500);
            thread = null; sock = null;
        }

        public void Dispose() => Stop();

        public List<IotDevice> GetDevices(IotApproval approval = IotApproval.Accepted)
        {
            lock (sync)
            {
                var l = new List<IotDevice>();
                double now = Now;
                foreach (var d in devices.Values)
                    if (d.Approval == approval) { var c = d.Clone(); c.SilentSec = (now - d.LastSeenMs) / 1000.0; l.Add(c); }
                l.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.CurrentCultureIgnoreCase));
                return l;
            }
        }

        public IotDevice GetDevice(string id)
        {
            lock (sync)
            {
                if (!devices.TryGetValue(id ?? "", out var d)) return null;
                var c = d.Clone(); c.SilentSec = (Now - d.LastSeenMs) / 1000.0; return c;
            }
        }

        public IotDevice FindByQr(string qr)
        {
            if (string.IsNullOrWhiteSpace(qr)) return null;
            lock (sync)
                foreach (var d in devices.Values)
                    if (d.Approval == IotApproval.Accepted && string.Equals(d.Qr, qr.Trim(), StringComparison.OrdinalIgnoreCase)) return d.Clone();
            return null;
        }

        public bool Accept(string id) => Decide(id, IotApproval.Accepted);
        public bool Reject(string id) => Decide(id, IotApproval.Rejected);

        bool Decide(string id, IotApproval a)
        {
            lock (sync)
            {
                if (!devices.TryGetValue(id ?? "", out var d)) return false;
                d.Approval = a;
                Remember(d);
                SaveKnown();
                SendRegAck(d);
            }
            Emit(IotEventKind.Log, id, a == IotApproval.Accepted ? "kabul edildi" : "reddedildi");
            Emit(IotEventKind.ListChanged, id, "");
            return true;
        }

        public bool Forget(string id)
        {
            bool had;
            lock (sync)
            {
                had = known.Remove(id ?? "") | devices.Remove(id ?? "");
                if (had) SaveKnown();
            }
            if (had) Emit(IotEventKind.ListChanged, id, "unutuldu");
            return had;
        }

        public long SendCommand(string deviceId, string commandId, object value, out string error)
        {
            lock (sync)
            {
                error = null;
                if (sock == null) { error = "hub çalışmıyor"; return 0; }
                if (!devices.TryGetValue(deviceId ?? "", out var d)) { error = "cihaz yok: " + deviceId; return 0; }
                if (d.Approval != IotApproval.Accepted) { error = d.DisplayName + " onaylı değil"; return 0; }
                if (!d.Online) { error = d.DisplayName + " çevrimdışı"; return 0; }
                var spec = d.FindCommand(commandId);
                if (spec == null) { error = d.DisplayName + ": böyle komut yok (" + commandId + ")"; return 0; }
                if (!spec.Normalize(value, out var v, out error)) return 0;
                long r = ++nextRef;
                var msg = new Dictionary<string, object> { ["t"] = IotProtocol.TCommand, ["ref"] = r, ["cmd"] = commandId };
                if (spec.Type != IotCommandType.Button) msg["value"] = v;
                var p = new PendingCmd { Ref = r, DeviceId = d.Id, CommandId = commandId, Frame = IotProtocol.Frame(Options.SharedKey, msg), NextAt = Now };
                pending[r] = p;
                Transmit(p);
                return r;
            }
        }

        void Loop()
        {
            var buf = new byte[4096];
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            while (!stop)
            {
                int n = 0;
                try { n = sock.ReceiveFrom(buf, ref from); }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut || e.SocketErrorCode == SocketError.ConnectionReset) { }
                catch (ObjectDisposedException) { break; }
                catch (Exception e) { if (!stop) Emit(IotEventKind.Warning, "", "alma hatası: " + e.Message); Thread.Sleep(50); }
                if (n > 0)
                {
                    try { Handle(buf, n, (IPEndPoint)from); }
                    catch (Exception e) { Emit(IotEventKind.Warning, "", $"{from}: mesaj işlenemedi: {e.Message}"); }
                }
                try { Housekeeping(); }
                catch (Exception e) { Emit(IotEventKind.Warning, "", "bakım hatası: " + e.Message); }
            }
        }

        void Handle(byte[] buf, int n, IPEndPoint from)
        {
            var r = IotProtocol.Unframe(buf, n, Options.SharedKey, Options.RequireKey, out var msg);
            if (r != IotProtocol.UnframeResult.Ok)
            {
                if (r != IotProtocol.UnframeResult.BadFormat) Emit(IotEventKind.Warning, "", $"{from.Address}: {(r == IotProtocol.UnframeResult.BadSignature ? "imza tutmuyor (anahtar farklı?)" : "imzasız mesaj")}, yok sayıldı");
                return;
            }
            string t = msg.Str("t");
            string id = msg.Str("id");
            switch (t)
            {
                case IotProtocol.TDiscover:
                    Reply(from, new Dictionary<string, object> { ["t"] = IotProtocol.THub, ["name"] = Options.HubName, ["port"] = Port });
                    return;
                case IotProtocol.TRegister: OnRegister(msg, id, from); return;
                case IotProtocol.THeartbeat: OnHeartbeat(msg, id, from); return;
                case IotProtocol.TState: OnState(msg, id, from); return;
                case IotProtocol.TAck: OnAck(msg, id, from); return;
                case IotProtocol.TBye: OnBye(id); return;
                case IotProtocol.THub: case IotProtocol.TCommand: case IotProtocol.TRegAck: case IotProtocol.THbAck: case IotProtocol.TUnknown:
                    return;
                default:
                    Emit(IotEventKind.Warning, id, $"{from.Address}: bilinmeyen mesaj türü '{t}'");
                    return;
            }
        }

        void OnRegister(Dictionary<string, object> msg, string id, IPEndPoint from)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64)
            {
                Reply(from, new Dictionary<string, object> { ["t"] = IotProtocol.TRegAck, ["status"] = "error", ["msg"] = "geçersiz id" });
                return;
            }
            var cmds = new List<IotCommandSpec>();
            var arr = msg.Arr("commands");
            if (arr != null)
                foreach (var o in arr)
                {
                    var spec = o is Dictionary<string, object> cd ? IotCommandSpec.FromJson(cd, out var err) : null;
                    if (spec == null)
                    {
                        Reply(from, new Dictionary<string, object> { ["t"] = IotProtocol.TRegAck, ["id"] = id, ["status"] = "error", ["msg"] = "şema hatası" });
                        Emit(IotEventKind.Warning, id, "kayıt reddedildi, şema hatası");
                        return;
                    }
                    cmds.Add(spec);
                }

            bool listChanged = false, newPending = false;
            string ipChange = null;
            IotDevice d;
            lock (sync)
            {
                bool isNew = !devices.TryGetValue(id, out d);
                if (isNew) d = devices[id] = new IotDevice { Id = id };
                else if (d.Endpoint != null && !d.Endpoint.Equals(from)) ipChange = $"adres değişti: {d.Endpoint} → {from}";
                d.Name = msg.Str("name", id);
                d.Type = msg.Str("type");
                d.Firmware = msg.Str("fw");
                d.Qr = msg.Str("qr");
                d.Commands = cmds;
                var st = msg.Obj("state");
                if (st != null) d.State = st;
                double hb = msg.Num("hb", IotProtocol.DefaultHeartbeatMs);
                d.HeartbeatMs = (int)Math.Max(100, Math.Min(60000, double.IsNaN(hb) ? IotProtocol.DefaultHeartbeatMs : hb));
                d.Endpoint = from;
                d.LastSeenMs = Now;
                bool wasOnline = d.Online;
                d.Online = true;

                if (known.TryGetValue(id, out var k)) d.Approval = k.Approval;
                else if (Options.AutoAccept) d.Approval = IotApproval.Accepted;
                else d.Approval = IotApproval.Pending;
                newPending = d.Approval == IotApproval.Pending && (isNew || !wasOnline);
                if (d.Approval != IotApproval.Pending) { Remember(d); SaveKnown(); }
                listChanged = true;
                SendRegAck(d);
            }
            if (ipChange != null) Emit(IotEventKind.Log, id, ipChange);
            Emit(IotEventKind.Log, id, $"REGISTER '{d.Name}' ({d.Type}, {cmds.Count} komut) {from} → {d.Approval.ToString().ToLowerInvariant()}");
            if (newPending) Emit(IotEventKind.PendingApproval, id, d.DisplayName);
            if (listChanged) Emit(IotEventKind.ListChanged, id, "");
        }

        void OnHeartbeat(Dictionary<string, object> msg, string id, IPEndPoint from)
        {
            bool cameOnline = false, stateChanged = false;
            string ipChange = null;
            lock (sync)
            {
                if (!devices.TryGetValue(id ?? "", out var d))
                {
                    Reply(from, new Dictionary<string, object> { ["t"] = IotProtocol.TUnknown, ["id"] = id });
                    return;
                }
                if (d.Endpoint != null && !d.Endpoint.Equals(from)) ipChange = $"adres değişti: {d.Endpoint} → {from}";
                d.Endpoint = from;
                d.LastSeenMs = Now;
                if (!d.Online) { d.Online = true; cameOnline = true; }
                var st = msg.Obj("state");
                if (st != null) { stateChanged = Merge(d, st); }
                if (d.Approval == IotApproval.Accepted)
                    Reply(from, new Dictionary<string, object> { ["t"] = IotProtocol.THbAck, ["id"] = id });
                else SendRegAck(d);
            }
            if (ipChange != null) Emit(IotEventKind.Log, id, ipChange);
            if (cameOnline) { Emit(IotEventKind.Log, id, "yeniden çevrimiçi"); Emit(IotEventKind.ListChanged, id, ""); }
            else if (stateChanged) Emit(IotEventKind.DeviceUpdated, id, "");
        }

        void OnState(Dictionary<string, object> msg, string id, IPEndPoint from)
        {
            bool changed;
            lock (sync)
            {
                if (!devices.TryGetValue(id ?? "", out var d) || d.Approval != IotApproval.Accepted) return;
                d.Endpoint = from;
                d.LastSeenMs = Now;
                changed = Merge(d, msg.Obj("state"));
            }
            if (changed) Emit(IotEventKind.DeviceUpdated, id, "durum");
        }

        void OnAck(Dictionary<string, object> msg, string id, IPEndPoint from)
        {
            double rd = msg.Num("ref", -1);
            long r = (long)rd;
            PendingCmd p;
            lock (sync)
            {
                if (!devices.TryGetValue(id ?? "", out var d)) return;
                d.LastSeenMs = Now;
                d.Endpoint = from;
                Merge(d, msg.Obj("state"));
                if (!pending.TryGetValue(r, out p) || p.DeviceId != id) return;
                pending.Remove(r);
            }
            bool ok = msg.Bool("ok", false);
            Events.Enqueue(new IotEvent { Kind = IotEventKind.CommandResult, DeviceId = id, CommandId = p.CommandId, Ref = r, Ok = ok, Message = msg.Str("msg") });
            Emit(IotEventKind.DeviceUpdated, id, "");
        }

        void OnBye(string id)
        {
            lock (sync)
            {
                if (!devices.TryGetValue(id ?? "", out var d)) return;
                d.Online = false;
                d.LastSeenMs = Now - d.HeartbeatMs * Options.OfflineFactor;
            }
            Emit(IotEventKind.Log, id, "kapanıyor (bye)");
            Emit(IotEventKind.ListChanged, id, "");
        }

        static bool Merge(IotDevice d, Dictionary<string, object> st)
        {
            if (st == null) return false;
            bool changed = false;
            foreach (var kv in st)
            {
                if (!d.State.TryGetValue(kv.Key, out var old) || !Equals(old, kv.Value)) changed = true;
                d.State[kv.Key] = kv.Value;
            }
            return changed;
        }

        void Housekeeping()
        {
            var evs = new List<IotEvent>();
            lock (sync)
            {
                double now = Now;
                List<long> drop = null;
                foreach (var p in pending.Values)
                {
                    if (now < p.NextAt) continue;
                    if (p.Attempts >= Options.MaxAttempts)
                    {
                        (drop ??= new List<long>()).Add(p.Ref);
                        evs.Add(new IotEvent { Kind = IotEventKind.CommandResult, DeviceId = p.DeviceId, CommandId = p.CommandId, Ref = p.Ref, Ok = false, Message = "cevap yok (zaman aşımı)" });
                        continue;
                    }
                    Transmit(p);
                }
                if (drop != null) foreach (var r in drop) pending.Remove(r);

                List<string> remove = null;
                foreach (var d in devices.Values)
                {
                    double silent = now - d.LastSeenMs;
                    if (d.Online && silent > d.HeartbeatMs * Options.OfflineFactor)
                    {
                        d.Online = false;
                        evs.Add(new IotEvent { Kind = IotEventKind.Log, DeviceId = d.Id, Message = $"çevrimdışı ({silent / 1000:F1} s sessiz)" });
                        evs.Add(new IotEvent { Kind = IotEventKind.ListChanged, DeviceId = d.Id });
                    }
                    if (silent > Options.RemoveAfterSec * 1000) (remove ??= new List<string>()).Add(d.Id);
                }
                if (remove != null)
                    foreach (var id in remove)
                    {
                        if (devices.TryGetValue(id, out var d) && d.Approval == IotApproval.Accepted) { Remember(d); SaveKnown(); }
                        devices.Remove(id);
                        evs.Add(new IotEvent { Kind = IotEventKind.Log, DeviceId = id, Message = "uzun süre sessiz, listeden çıkarıldı" });
                        evs.Add(new IotEvent { Kind = IotEventKind.ListChanged, DeviceId = id });
                    }
            }
            foreach (var e in evs) Events.Enqueue(e);
        }

        void Transmit(PendingCmd p)
        {
            p.Attempts++;
            p.NextAt = Now + Options.RetryMs;
            if (devices.TryGetValue(p.DeviceId, out var d) && d.Endpoint != null) Send(p.Frame, d.Endpoint);
        }

        void SendRegAck(IotDevice d)
        {
            if (d.Endpoint == null) return;
            Reply(d.Endpoint, new Dictionary<string, object>
            {
                ["t"] = IotProtocol.TRegAck, ["id"] = d.Id,
                ["status"] = d.Approval == IotApproval.Accepted ? "accepted" : d.Approval == IotApproval.Rejected ? "rejected" : "pending",
            });
        }

        void Reply(IPEndPoint to, Dictionary<string, object> msg) => Send(IotProtocol.Frame(Options.SharedKey, msg), to);

        void Send(byte[] frame, IPEndPoint to)
        {
            try { sock?.SendTo(frame, to); }
            catch (Exception e) { Events.Enqueue(new IotEvent { Kind = IotEventKind.Warning, Message = $"{to}: gönderilemedi: {e.Message}" }); }
        }

        void Emit(IotEventKind k, string id, string m) => Events.Enqueue(new IotEvent { Kind = k, DeviceId = id ?? "", Message = m ?? "" });

        void Remember(IotDevice d)
        {
            if (d.Approval == IotApproval.Pending) return;
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            if (!known.TryGetValue(d.Id, out var k)) known[d.Id] = k = new Known { Id = d.Id, FirstSeen = now };
            k.Name = d.Name; k.Type = d.Type; k.Approval = d.Approval; k.LastSeen = now;
            k.LastIp = d.Endpoint != null ? d.Endpoint.ToString() : k.LastIp;
        }

        void LoadKnown()
        {
            known.Clear();
            string f = Options.DevicesFile;
            if (string.IsNullOrEmpty(f) || !File.Exists(f)) return;
            try
            {
                var root = MiniJson.ParseObject(File.ReadAllText(f));
                var arr = root.Arr("devices");
                if (arr == null) return;
                foreach (var o in arr)
                {
                    if (!(o is Dictionary<string, object> d)) continue;
                    var k = new Known
                    {
                        Id = d.Str("id"), Name = d.Str("name"), Type = d.Str("type"),
                        Approval = d.Str("approval") == "rejected" ? IotApproval.Rejected : IotApproval.Accepted,
                        FirstSeen = d.Str("firstSeen"), LastSeen = d.Str("lastSeen"), LastIp = d.Str("lastIp"),
                    };
                    if (k.Id != "") known[k.Id] = k;
                }
            }
            catch (Exception e) { Emit(IotEventKind.Warning, "", $"{Path.GetFileName(f)} okunamadı ({e.Message}); onaylar yeniden sorulacak"); }
        }

        void SaveKnown()
        {
            string f = Options.DevicesFile;
            if (string.IsNullOrEmpty(f)) return;
            var list = new List<object>();
            foreach (var k in known.Values)
                list.Add(new Dictionary<string, object>
                {
                    ["id"] = k.Id, ["name"] = k.Name ?? "", ["type"] = k.Type ?? "",
                    ["approval"] = k.Approval == IotApproval.Rejected ? "rejected" : "accepted",
                    ["firstSeen"] = k.FirstSeen ?? "", ["lastSeen"] = k.LastSeen ?? "", ["lastIp"] = k.LastIp ?? "",
                });
            var root = new Dictionary<string, object>
            {
                ["_aciklama"] = "vr_command IoT hub onayları (otomatik yazılır). Bir cihazı yeniden sormak için girişini sil.",
                ["devices"] = list,
            };
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(f));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string tmp = f + ".tmp";
                File.WriteAllText(tmp, MiniJson.Serialize(root).Replace("},{", "},\n    {").Replace("[{", "[\n    {").Replace("}]", "}\n  ]"));
                if (File.Exists(f)) File.Delete(f);
                File.Move(tmp, f);
            }
            catch (Exception e) { Events.Enqueue(new IotEvent { Kind = IotEventKind.Warning, Message = $"{f} yazılamadı: {e.Message}" }); }
        }
    }
}
