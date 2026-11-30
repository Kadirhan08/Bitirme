using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using VrCommand.Desktop.Config;

namespace VrCommand.Desktop.Services
{
    /// <summary>
    /// What happens when a QR code is selected. Port of Assets/Scripts/Objects/ObjectCommandSender.cs:
    /// an IoT device that announced this QR wins, then vr_command.json → objects (udp / camera / iot).
    /// </summary>
    public sealed class ObjectActions
    {
        readonly Func<string, ObjectEntry> findIotByQr;
        readonly Func<string, bool> openCamera;
        readonly Func<string, bool> openIotDevice;

        /// <summary>False when the IoT hub is off (iot.enabled false or failed to start).</summary>
        public Func<bool> IotEnabled = () => true;

        /// <summary>vr_command.json → objects (replaceable for tests).</summary>
        public Func<ObjectEntry[]> ConfigObjects = () => AppConfig.Data.objects;

        /// <summary>Replies from UDP devices (background threads → main thread).</summary>
        public readonly ConcurrentQueue<string> Replies = new ConcurrentQueue<string>();

        public ObjectActions(Func<string, ObjectEntry> findIotByQr, Func<string, bool> openCamera, Func<string, bool> openIotDevice)
        {
            this.findIotByQr = findIotByQr;
            this.openCamera = openCamera;
            this.openIotDevice = openIotDevice;
        }

        public ObjectEntry Find(string qr)
        {
            if (string.IsNullOrEmpty(qr)) return null;
            var dev = findIotByQr?.Invoke(qr.Trim());
            if (dev != null) return dev;
            foreach (var o in ConfigObjects())
                if (string.Equals(o.qr, qr.Trim(), StringComparison.OrdinalIgnoreCase)) return o;
            return null;
        }

        public bool Send(ObjectEntry o, out string info)
        {
            string name = o.DisplayName;
            switch ((o.type ?? "udp").Trim().ToLowerInvariant())
            {
                case "camera":
                {
                    bool ok = openCamera(o.command);
                    info = ok ? name + " açılıyor" : "kamera bulunamadı: " + o.command;
                    return ok;
                }
                case "udp":
                    return SendUdp(o, name, out info);
                case "iot":
                {
                    if (!IotEnabled()) { info = "IoT menüsü yok (vr_command.json → iot.enabled?)"; return false; }
                    bool ok = openIotDevice(o.command);
                    info = ok ? name + " paneli açıldı" : "IoT cihazı yok ya da kendini tanıtmadı: " + o.command;
                    return ok;
                }
                default:
                    info = "bilinmeyen nesne türü: " + o.type;
                    return false;
            }
        }

        bool SendUdp(ObjectEntry o, string name, out string info)
        {
            try
            {
                IPAddress ip;
                bool broadcast = string.IsNullOrWhiteSpace(o.host);
                if (broadcast) ip = IPAddress.Broadcast;
                else if (!IPAddress.TryParse(o.host, out ip))
                {
                    ip = null;
                    foreach (var a in Dns.GetHostAddresses(o.host))
                        if (a.AddressFamily == AddressFamily.InterNetwork) { ip = a; break; }
                    if (ip == null) { info = o.host + " çözülemedi"; return false; }
                }
                var udp = new UdpClient(0) { EnableBroadcast = true };
                byte[] d = Encoding.UTF8.GetBytes(o.command ?? "");
                udp.Send(d, d.Length, new IPEndPoint(ip, o.port));
                new Thread(() =>
                {
                    try
                    {
                        udp.Client.ReceiveTimeout = 1000;
                        var from = new IPEndPoint(IPAddress.Any, 0);
                        var r = udp.Receive(ref from);
                        Replies.Enqueue(name + " (" + from.Address + "): " + Encoding.UTF8.GetString(r).Trim());
                    }
                    catch (SocketException) { Replies.Enqueue(name + ": cevap yok (ESP32 açık ve aynı ağda mı?)"); }
                    catch (Exception) { }
                    finally { udp.Close(); }
                }) { IsBackground = true, Name = "udp reply" }.Start();
                info = $"{name} ← '{o.command}' ({(broadcast ? "yayın" : ip.ToString())}:{o.port})";
                return true;
            }
            catch (Exception e)
            {
                info = name + " gönderilemedi: " + e.Message;
                return false;
            }
        }
    }
}
