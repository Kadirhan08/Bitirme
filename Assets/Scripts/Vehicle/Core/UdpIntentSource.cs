using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace VrCommand.Vehicle
{
    public class UdpIntentSource : IDisposable
    {
        public struct Item { public string Word, Source; public double ReceivedAt; }

        public readonly ConcurrentQueue<Item> Queue = new ConcurrentQueue<Item>();
        public string LastError { get; private set; }
        public int Port { get; }
        UdpClient udp;
        Thread thread;
        volatile bool running;
        static readonly Regex cmdRe = new Regex("\"command\"\\s*:\\s*\"([^\"]+)\"");
        static readonly Regex srcRe = new Regex("\"source\"\\s*:\\s*\"([^\"]+)\"");

        public UdpIntentSource(int port) { Port = port; }

        public void Start()
        {
            udp = new UdpClient(new IPEndPoint(IPAddress.Any, Port));
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "Intent UDP" };
            thread.Start();
        }

        void Loop()
        {
            var any = new IPEndPoint(IPAddress.Any, 0);
            while (running)
            {
                try
                {
                    var d = udp.Receive(ref any);
                    string s = Encoding.UTF8.GetString(d).Trim();
                    string word = s, source = "udp:" + any.Address;
                    if (s.StartsWith("{"))
                    {
                        var m = cmdRe.Match(s);
                        if (!m.Success) continue;
                        word = m.Groups[1].Value;
                        var ms = srcRe.Match(s);
                        if (ms.Success) source = ms.Groups[1].Value;
                    }
                    Queue.Enqueue(new Item { Word = word, Source = source, ReceivedAt = MonoClock.Seconds });
                }
                catch (SocketException e) { if (!running) return; if (e.SocketErrorCode != SocketError.ConnectionReset) LastError = e.Message; }
                catch (ObjectDisposedException) { return; }
            }
        }

        public void Dispose()
        {
            running = false;
            try { udp?.Close(); } catch { }
        }
    }
}
