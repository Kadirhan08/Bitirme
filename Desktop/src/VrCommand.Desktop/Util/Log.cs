using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace VrCommand.Desktop.Util
{
    public enum LogLevel { Info, Warn, Error }

    /// <summary>Console + in-memory ring buffer shown in the log panel. Thread-safe.</summary>
    public static class Log
    {
        public struct Entry { public double Time; public LogLevel Level; public string Text; }

        const int Capacity = 400;
        static readonly Entry[] ring = new Entry[Capacity];
        static int head, count;
        static readonly object gate = new object();
        public static int Version { get; private set; }
        public static bool Quiet;

        public static void Info(string s) => Write(LogLevel.Info, s);
        public static void Warn(string s) => Write(LogLevel.Warn, s);
        public static void Error(string s) => Write(LogLevel.Error, s);

        static void Write(LogLevel level, string s)
        {
            lock (gate)
            {
                ring[head] = new Entry { Time = AppClock.Now, Level = level, Text = s };
                head = (head + 1) % Capacity;
                if (count < Capacity) count++;
                Version++;
            }
            if (Quiet && level == LogLevel.Info) return;
            var w = level == LogLevel.Info ? Console.Out : Console.Error;
            w.WriteLine($"{AppClock.Now,8:F2} {(level == LogLevel.Info ? "" : level.ToString().ToUpperInvariant() + " ")}{s}");
        }

        public static void CopyTo(List<Entry> dst)
        {
            lock (gate)
            {
                dst.Clear();
                for (int i = 0; i < count; i++) dst.Add(ring[(head - count + i + Capacity) % Capacity]);
            }
        }
    }

    /// <summary>Seconds since start, monotonic. Desktop counterpart of Unity's Time.unscaledTime.</summary>
    public static class AppClock
    {
        static readonly Stopwatch sw = Stopwatch.StartNew();
        public static double Now => sw.Elapsed.TotalSeconds;
    }
}
