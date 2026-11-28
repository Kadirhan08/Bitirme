using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace VrCommand.Iot
{
    public class MdnsResponder
    {
        static readonly IPAddress Group = IPAddress.Parse("224.0.0.251");
        const int MdnsPort = 5353;

        public readonly string HostName;
        public string Status { get; private set; } = "başlamadı";
        public int Answered { get; private set; }

        Socket sock;
        Thread thread;
        volatile bool stop;

        public MdnsResponder(string name)
        {
            name = (name ?? "").Trim().TrimEnd('.');
            if (name.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 6);
            HostName = name;
        }

        public bool Start()
        {
            try
            {
                sock = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                sock.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                sock.Bind(new IPEndPoint(IPAddress.Any, MdnsPort));
                int joined = 0;
                foreach (var (local, _) in LocalAddresses())
                {
                    try { sock.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, local)); joined++; }
                    catch { }
                }
                if (joined == 0) sock.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(Group, IPAddress.Any));
                sock.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 255);
                sock.ReceiveTimeout = 200;
            }
            catch (Exception e)
            {
                Status = "UDP 5353 açılamadı: " + e.Message;
                try { sock?.Close(); } catch { }
                sock = null;
                return false;
            }
            stop = false;
            thread = new Thread(Loop) { IsBackground = true, Name = "mDNS" };
            thread.Start();
            Status = HostName + ".local yanıtlanıyor";
            return true;
        }

        public void Stop()
        {
            stop = true;
            try { sock?.Close(); } catch { }
            thread?.Join(500);
            thread = null; sock = null;
        }

        void Loop()
        {
            var buf = new byte[9000];
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            while (!stop)
            {
                int n;
                try { n = sock.ReceiveFrom(buf, ref from); }
                catch (SocketException) { continue; }
                catch (ObjectDisposedException) { break; }
                catch { Thread.Sleep(50); continue; }
                try { HandleQuery(buf, n, (IPEndPoint)from); } catch {   }
            }
        }

        void HandleQuery(byte[] b, int n, IPEndPoint from)
        {
            if (n < 12) return;
            ushort id = (ushort)(b[0] << 8 | b[1]);
            ushort flags = (ushort)(b[2] << 8 | b[3]);
            if ((flags & 0x8000) != 0) return;
            int qd = b[4] << 8 | b[5];
            int pos = 12;
            string want = HostName + ".local";
            for (int q = 0; q < qd; q++)
            {
                string name = ReadName(b, n, ref pos);
                if (pos + 4 > n) return;
                int qtype = b[pos] << 8 | b[pos + 1];
                int qclass = b[pos + 2] << 8 | b[pos + 3];
                pos += 4;
                if (!string.Equals(name, want, StringComparison.OrdinalIgnoreCase)) continue;
                if (qtype != 1 && qtype != 255) continue;
                bool unicastQ = (qclass & 0x8000) != 0;
                bool legacy = from.Port != MdnsPort;
                var local = PickLocal(from.Address);
                if (local == null) return;
                byte[] resp = BuildAnswer(legacy ? id : (ushort)0, legacy, local);
                if (legacy || unicastQ) sock.SendTo(resp, from);
                if (!legacy)
                {
                    try { sock.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes()); } catch { }
                    sock.SendTo(resp, new IPEndPoint(Group, MdnsPort));
                }
                Answered++;
                return;
            }
        }

        byte[] BuildAnswer(ushort id, bool legacy, IPAddress ip)
        {
            var o = new List<byte>(64);
            void U16(int v) { o.Add((byte)(v >> 8)); o.Add((byte)v); }
            void Name()
            {
                foreach (var label in new[] { HostName, "local" })
                {
                    var lb = Encoding.UTF8.GetBytes(label);
                    o.Add((byte)lb.Length); o.AddRange(lb);
                }
                o.Add(0);
            }
            U16(id); U16(0x8400);
            U16(legacy ? 1 : 0); U16(1); U16(0); U16(0);
            if (legacy) { Name(); U16(1); U16(1); }
            Name();
            U16(1);
            U16(legacy ? 0x0001 : 0x8001);
            U16(0); U16(legacy ? 10 : 120);
            U16(4);
            o.AddRange(ip.GetAddressBytes());
            return o.ToArray();
        }

        static string ReadName(byte[] b, int n, ref int pos)
        {
            var sb = new StringBuilder();
            int p = pos, jumps = 0;
            bool jumped = false;
            while (true)
            {
                if (p >= n) throw new FormatException();
                int len = b[p];
                if ((len & 0xC0) == 0xC0)
                {
                    if (p + 1 >= n || ++jumps > 20) throw new FormatException();
                    if (!jumped) pos = p + 2;
                    jumped = true;
                    p = (len & 0x3F) << 8 | b[p + 1];
                    continue;
                }
                p++;
                if (len == 0) break;
                if (p + len > n) throw new FormatException();
                if (sb.Length > 0) sb.Append('.');
                sb.Append(Encoding.UTF8.GetString(b, p, len));
                p += len;
            }
            if (!jumped) pos = p;
            return sb.ToString();
        }

        static IPAddress PickLocal(IPAddress remote)
        {
            IPAddress first = null;
            byte[] r = remote.GetAddressBytes();
            foreach (var (ip, mask) in LocalAddresses())
            {
                if (first == null) first = ip;
                if (mask == null) continue;
                byte[] a = ip.GetAddressBytes(), m = mask.GetAddressBytes();
                bool same = true;
                for (int i = 0; i < 4; i++) if ((a[i] & m[i]) != (r[i] & m[i])) { same = false; break; }
                if (same) return ip;
            }
            if (IPAddress.IsLoopback(remote)) return IPAddress.Loopback;
            return first;
        }

        static IEnumerable<(IPAddress ip, IPAddress mask)> LocalAddresses()
        {
            NetworkInterface[] nics;
            try { nics = NetworkInterface.GetAllNetworkInterfaces(); } catch { yield break; }
            foreach (var nic in nics)
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                IPInterfaceProperties props;
                try { props = nic.GetIPProperties(); } catch { continue; }
                foreach (var u in props.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    IPAddress mask = null;
                    try { mask = u.IPv4Mask; } catch { }
                    yield return (u.Address, mask);
                }
            }
        }
    }
}
