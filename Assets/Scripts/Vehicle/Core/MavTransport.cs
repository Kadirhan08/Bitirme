using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace VrCommand.Vehicle
{
    public interface IMavTransport : IDisposable
    {
        string Description { get; }
        bool IsOpen { get; }
        string LastError { get; }
        event Action<byte[], int> Received;
        void Start();
        void Send(byte[] data);
    }

    public static class MavTransportFactory
    {
        public static IMavTransport Create(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) throw new ArgumentException("Bağlantı adresi boş");
            string a = address.Trim();
            int c1 = a.IndexOf(':');
            if (c1 < 0) throw new ArgumentException("Adres 'tür:host:port' biçiminde olmalı: " + address);
            string kind = a.Substring(0, c1).ToLowerInvariant();
            string rest = a.Substring(c1 + 1);
            int c2 = rest.LastIndexOf(':');
            if (c2 < 0 || !int.TryParse(rest.Substring(c2 + 1), out int port))
                throw new ArgumentException("Port okunamadı: " + address);
            string host = rest.Substring(0, c2);
            switch (kind)
            {
                case "tcp": return new TcpClientTransport(host, port);
                case "udp":
                case "udpin": return new UdpTransport(host, port, listen: true);
                case "udpout": return new UdpTransport(host, port, listen: false);
                default: throw new ArgumentException("Bilinmeyen bağlantı türü '" + kind + "' (tcp, udp, udpin, udpout)");
            }
        }

        internal static IPAddress Resolve(string host)
        {
            if (string.IsNullOrEmpty(host) || host == "0.0.0.0") return IPAddress.Any;
            if (IPAddress.TryParse(host, out var ip)) return ip;
            foreach (var a in Dns.GetHostAddresses(host))
                if (a.AddressFamily == AddressFamily.InterNetwork) return a;
            throw new ArgumentException("Adres çözülemedi: " + host);
        }
    }

    public class UdpTransport : IMavTransport
    {
        readonly string host; readonly int port; readonly bool listen;
        UdpClient udp;
        IPEndPoint remote;
        Thread thread;
        volatile bool running;
        public event Action<byte[], int> Received;
        public string Description => (listen ? "UDP dinle " : "UDP gönder ") + host + ":" + port;
        public bool IsOpen => udp != null;
        public string LastError { get; private set; }

        public UdpTransport(string host, int port, bool listen) { this.host = host; this.port = port; this.listen = listen; }

        public void Start()
        {
            if (listen)
            {
                udp = new UdpClient(new IPEndPoint(MavTransportFactory.Resolve(host), port));
            }
            else
            {
                udp = new UdpClient(0);
                remote = new IPEndPoint(MavTransportFactory.Resolve(host), port);
            }
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "MAVLink UDP" };
            thread.Start();
        }

        void Loop()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (running)
            {
                try
                {
                    byte[] d = udp.Receive(ref any);
                    if (listen) remote = new IPEndPoint(any.Address, any.Port);
                    Received?.Invoke(d, d.Length);
                }
                catch (SocketException e)
                {
                    if (!running) return;
                    if (e.SocketErrorCode != SocketError.ConnectionReset) { LastError = e.Message; Thread.Sleep(200); }
                }
                catch (ObjectDisposedException) { return; }
            }
        }

        public void Send(byte[] data)
        {
            var r = remote;
            if (udp == null || r == null) return;
            try { udp.Send(data, data.Length, r); }
            catch (Exception e) { LastError = e.Message; }
        }

        public void Dispose()
        {
            running = false;
            try { udp?.Close(); } catch { }
            udp = null;
        }
    }

    public class TcpClientTransport : IMavTransport
    {
        readonly string host; readonly int port;
        TcpClient client;
        NetworkStream stream;
        Thread thread;
        volatile bool running;
        readonly object sendLock = new object();
        public event Action<byte[], int> Received;
        public string Description => "TCP " + host + ":" + port;
        public bool IsOpen => stream != null;
        public string LastError { get; private set; }
        public int ReconnectDelayMs = 2000;

        public TcpClientTransport(string host, int port) { this.host = host; this.port = port; }

        public void Start()
        {
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "MAVLink TCP" };
            thread.Start();
        }

        void Loop()
        {
            var buf = new byte[4096];
            while (running)
            {
                try
                {
                    var c = new TcpClient { NoDelay = true };
                    c.Connect(MavTransportFactory.Resolve(host), port);
                    client = c;
                    stream = c.GetStream();
                    LastError = null;
                    while (running)
                    {
                        int n = stream.Read(buf, 0, buf.Length);
                        if (n <= 0) break;
                        Received?.Invoke(buf, n);
                    }
                }
                catch (Exception e) { if (running) LastError = e.Message; }
                Close();
                if (running) Thread.Sleep(ReconnectDelayMs);
            }
        }

        void Close()
        {
            lock (sendLock)
            {
                try { stream?.Close(); } catch { }
                try { client?.Close(); } catch { }
                stream = null; client = null;
            }
        }

        public void Send(byte[] data)
        {
            lock (sendLock)
            {
                if (stream == null) return;
                try { stream.Write(data, 0, data.Length); }
                catch (Exception e) { LastError = e.Message; }
            }
        }

        public void Dispose()
        {
            running = false;
            Close();
        }
    }
}
