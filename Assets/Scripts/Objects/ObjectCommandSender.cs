using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

public static class ObjectCommandSender
{
    public static ObjectEntry Find(string qr)
    {
        if (string.IsNullOrEmpty(qr)) return null;
        var dev = IotHubBehaviour.Instance?.Hub?.FindByQr(qr);
        if (dev != null) return new ObjectEntry { qr = qr.Trim(), name = dev.DisplayName, type = "iot", command = dev.Id };
        foreach (var o in AppConfig.Data.objects)
            if (string.Equals(o.qr, qr.Trim(), StringComparison.OrdinalIgnoreCase)) return o;
        return null;
    }

    public static readonly ConcurrentQueue<string> Replies = new ConcurrentQueue<string>();

    public static bool Send(ObjectEntry o, out string info)
    {
        string name = string.IsNullOrEmpty(o.name) ? o.qr : o.name;
        switch ((o.type ?? "udp").Trim().ToLowerInvariant())
        {
            case "camera":
                var cm = CameraMenu.Instance;
                if (cm == null) { info = "CameraMenu sahnede yok"; return false; }
                bool ok = cm.Open(o.command);
                info = ok ? name + " açılıyor" : "kamera bulunamadı: " + o.command;
                return ok;
            case "udp":
                return SendUdp(o, name, out info);
            case "iot":
                var im = IotMenu.Instance;
                if (im == null) { info = "IoT menüsü yok (vr_command.json → iot.enabled?)"; return false; }
                bool opened = im.OpenDevice(o.command);
                info = opened ? name + " paneli açıldı" : "IoT cihazı yok ya da kendini tanıtmadı: " + o.command;
                return opened;
            default:
                info = "bilinmeyen nesne türü: " + o.type;
                return false;
        }
    }

    static bool SendUdp(ObjectEntry o, string name, out string info)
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
            }) { IsBackground = true }.Start();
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
