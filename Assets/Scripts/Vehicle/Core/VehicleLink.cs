using System;
using System.Collections.Generic;
using System.Threading;

namespace VrCommand.Vehicle
{
    public static class MonoClock
    {
        static readonly System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
        public static long Ms => sw.ElapsedMilliseconds + 1;
        public static double Seconds => sw.Elapsed.TotalSeconds;
    }

    public class Telemetry
    {
        public bool HeartbeatSeen;
        public double HeartbeatAge = double.PositiveInfinity;
        public byte SysId, CompId, VehicleType, Autopilot, SystemStatus;
        public bool Armed;
        public uint CustomMode;
        public string Mode = "?";
        public double Lat, Lon;
        public double AltMsl, AltRel;
        public double Vx, Vy, Vz;
        public double HeadingDeg;
        public double GroundSpeed, Climb;
        public double Roll, Pitch, Yaw;
        public double BatteryVoltage = double.NaN;
        public int BatteryRemaining = -1;
        public int GpsFix, Satellites;
        public int LandedState;
        public int Packets, CrcErrors;
        public string LastStatusText = "";
        public string LastAck = "";

        public Telemetry Clone() => (Telemetry)MemberwiseClone();

        public string LandedName => LandedState switch { 1 => "yerde", 2 => "havada", 3 => "kalkıyor", 4 => "iniyor", _ => "?" };
    }

    public static class ArduCopterModes
    {
        static readonly Dictionary<uint, string> names = new Dictionary<uint, string>
        {
            {0,"STABILIZE"},{1,"ACRO"},{2,"ALT_HOLD"},{3,"AUTO"},{4,"GUIDED"},{5,"LOITER"},{6,"RTL"},{7,"CIRCLE"},
            {9,"LAND"},{11,"DRIFT"},{13,"SPORT"},{14,"FLIP"},{15,"AUTOTUNE"},{16,"POSHOLD"},{17,"BRAKE"},{18,"THROW"},
            {19,"AVOID_ADSB"},{20,"GUIDED_NOGPS"},{21,"SMART_RTL"},{22,"FLOWHOLD"},{23,"FOLLOW"},{24,"ZIGZAG"},
            {25,"SYSTEMID"},{26,"AUTOROTATE"},{27,"AUTO_RTL"},
        };
        public static string Name(uint m) => names.TryGetValue(m, out var n) ? n : "MOD " + m;
        public static bool TryParse(string name, out uint mode)
        {
            foreach (var kv in names)
                if (string.Equals(kv.Value, name?.Trim(), StringComparison.OrdinalIgnoreCase)) { mode = kv.Key; return true; }
            mode = 0; return false;
        }
    }

    public class VehicleLink : IDisposable
    {
        public string Address { get; }
        public double HeartbeatTimeout = 3.0;
        public int TelemetryRateHz = 4;
        public byte TargetSys { get; private set; } = 1;
        public byte TargetComp { get; private set; } = 1;
        public string TransportError => transport?.LastError;
        public string TransportDescription => transport?.Description ?? Address;
        public bool Connected => lastHeartbeatTicks != 0 && Seconds(MonoClock.Ms - lastHeartbeatTicks) < HeartbeatTimeout;

        public event Action<string> StatusText;
        public event Action<ushort, byte> CommandAck;

        readonly MavParser parser = new MavParser();
        readonly MavEncoder enc = new MavEncoder();
        readonly List<MavPacket> packets = new List<MavPacket>();
        readonly object telLock = new object();
        readonly Telemetry tel = new Telemetry();
        IMavTransport transport;
        Timer heartbeatTimer;
        long lastHeartbeatTicks;
        long lastStreamRequest;
        bool streamsRequested;

        public VehicleLink(string address) { Address = address; }

        static double Seconds(long ms) => ms / 1000.0;

        public void Start()
        {
            transport = MavTransportFactory.Create(Address);
            transport.Received += OnBytes;
            transport.Start();
            heartbeatTimer = new Timer(_ => Tick(), null, 0, 1000);
        }

        void Tick()
        {
            Send(MavMsg.HEARTBEAT, HeartbeatPayload());
            long now = MonoClock.Ms;
            if (!Connected) streamsRequested = false;
            if (Connected && (!streamsRequested || now - lastStreamRequest > 15000))
            {
                RequestStreams();
                streamsRequested = true;
                lastStreamRequest = now;
            }
        }

        static byte[] HeartbeatPayload()
        {
            var p = new byte[9];
            p[4] = MavConst.MAV_TYPE_GCS; p[5] = MavConst.MAV_AUTOPILOT_INVALID; p[8] = 3;
            return p;
        }

        public void RequestStreams()
        {
            var p = new byte[6];
            Le.Put(p, 0, (ushort)TelemetryRateHz); p[2] = TargetSys; p[3] = TargetComp; p[4] = 0  ; p[5] = 1;
            Send(MavMsg.REQUEST_DATA_STREAM, p);
            float us = 1e6f / Math.Max(1, TelemetryRateHz);
            foreach (uint id in new[] { MavMsg.GLOBAL_POSITION_INT, MavMsg.SYS_STATUS, MavMsg.GPS_RAW_INT, MavMsg.VFR_HUD,
                                        MavMsg.ATTITUDE, MavMsg.EXTENDED_SYS_STATE })
                CommandLong(MavConst.MAV_CMD_SET_MESSAGE_INTERVAL, id, us);
        }

        void OnBytes(byte[] data, int n)
        {
            lock (packets)
            {
                packets.Clear();
                parser.Feed(data, 0, n, packets);
                foreach (var p in packets) Handle(p);
            }
        }

        void Handle(MavPacket p)
        {
            var b = p.Payload;
            string status = null; ushort ackCmd = 0; byte ackRes = 0; bool ack = false;
            lock (telLock)
            {
                tel.Packets = parser.Packets; tel.CrcErrors = parser.CrcErrors;
                switch (p.MsgId)
                {
                    case MavMsg.HEARTBEAT:
                        byte type = b[4];
                        if (type == MavConst.MAV_TYPE_GCS) break;
                        if (p.CompId != 1 && tel.HeartbeatSeen && p.SysId == TargetSys) break;
                        TargetSys = p.SysId; TargetComp = p.CompId;
                        tel.HeartbeatSeen = true;
                        tel.SysId = p.SysId; tel.CompId = p.CompId;
                        tel.CustomMode = Le.U32(b, 0);
                        tel.VehicleType = type; tel.Autopilot = b[5];
                        tel.Armed = (b[6] & MavConst.MAV_MODE_FLAG_SAFETY_ARMED) != 0;
                        tel.SystemStatus = b[7];
                        tel.Mode = ArduCopterModes.Name(tel.CustomMode);
                        lastHeartbeatTicks = MonoClock.Ms;
                        break;
                    case MavMsg.GLOBAL_POSITION_INT:
                        tel.Lat = Le.I32(b, 4) * 1e-7; tel.Lon = Le.I32(b, 8) * 1e-7;
                        tel.AltMsl = Le.I32(b, 12) * 1e-3; tel.AltRel = Le.I32(b, 16) * 1e-3;
                        tel.Vx = Le.I16(b, 20) * 0.01; tel.Vy = Le.I16(b, 22) * 0.01; tel.Vz = Le.I16(b, 24) * 0.01;
                        ushort hdg = Le.U16(b, 26);
                        if (hdg != ushort.MaxValue) tel.HeadingDeg = hdg * 0.01;
                        break;
                    case MavMsg.SYS_STATUS:
                        ushort mv = Le.U16(b, 14);
                        tel.BatteryVoltage = mv == ushort.MaxValue ? double.NaN : mv * 1e-3;
                        tel.BatteryRemaining = (sbyte)b[30];
                        break;
                    case MavMsg.GPS_RAW_INT:
                        tel.GpsFix = b[28]; tel.Satellites = b[29] == 255 ? -1 : b[29];
                        break;
                    case MavMsg.VFR_HUD:
                        tel.GroundSpeed = Le.F32(b, 4); tel.Climb = Le.F32(b, 12);
                        break;
                    case MavMsg.ATTITUDE:
                        tel.Roll = Le.F32(b, 4); tel.Pitch = Le.F32(b, 8); tel.Yaw = Le.F32(b, 12);
                        break;
                    case MavMsg.EXTENDED_SYS_STATE:
                        tel.LandedState = b[1];
                        break;
                    case MavMsg.STATUSTEXT:
                        status = Le.Str(b, 1, 50);
                        tel.LastStatusText = status;
                        break;
                    case MavMsg.COMMAND_ACK:
                        ackCmd = Le.U16(b, 0); ackRes = b[2]; ack = true;
                        tel.LastAck = MavConst.CommandName(ackCmd) + ": " + MavConst.ResultName(ackRes);
                        break;
                }
            }
            if (status != null) StatusText?.Invoke(status);
            if (ack) CommandAck?.Invoke(ackCmd, ackRes);
        }

        public Telemetry Snapshot()
        {
            lock (telLock)
            {
                var t = tel.Clone();
                t.HeartbeatAge = lastHeartbeatTicks == 0 ? double.PositiveInfinity : Seconds(MonoClock.Ms - lastHeartbeatTicks);
                return t;
            }
        }

        public void Send(uint msgId, byte[] payload)
        {
            var t = transport;
            if (t == null) return;
            byte[] frame;
            lock (enc) frame = enc.Encode(msgId, payload);
            t.Send(frame);
        }

        public void CommandLong(ushort cmd, float p1 = 0, float p2 = 0, float p3 = 0, float p4 = 0, float p5 = 0, float p6 = 0, float p7 = 0)
        {
            var p = new byte[33];
            Le.Put(p, 0, p1); Le.Put(p, 4, p2); Le.Put(p, 8, p3); Le.Put(p, 12, p4);
            Le.Put(p, 16, p5); Le.Put(p, 20, p6); Le.Put(p, 24, p7);
            Le.Put(p, 28, cmd); p[30] = TargetSys; p[31] = TargetComp; p[32] = 0;
            Send(MavMsg.COMMAND_LONG, p);
        }

        public bool SetMode(string name)
        {
            if (!ArduCopterModes.TryParse(name, out uint mode)) return false;
            SetMode(mode);
            return true;
        }

        public void SetMode(uint customMode)
        {
            var p = new byte[6];
            Le.Put(p, 0, customMode); p[4] = TargetSys; p[5] = MavConst.MAV_MODE_FLAG_CUSTOM_MODE_ENABLED;
            Send(MavMsg.SET_MODE, p);
            CommandLong(MavConst.MAV_CMD_DO_SET_MODE, MavConst.MAV_MODE_FLAG_CUSTOM_MODE_ENABLED, customMode);
        }

        public void Arm(bool arm, bool force = false) =>
            CommandLong(MavConst.MAV_CMD_COMPONENT_ARM_DISARM, arm ? 1 : 0, force ? 21196 : 0);

        public void Takeoff(float altRel) => CommandLong(MavConst.MAV_CMD_NAV_TAKEOFF, p7: altRel);
        public void Land() => SetMode(9);
        public void Rtl() => SetMode(6);

        public void Velocity(float forward, float right, float down, float yawRate)
        {
            var p = new byte[53];
            Le.Put(p, 0, (uint)MonoClock.Ms);
            Le.Put(p, 16, forward); Le.Put(p, 20, right); Le.Put(p, 24, down);
            Le.Put(p, 44, yawRate);
            Le.Put(p, 48, (ushort)(1 | 2 | 4 | 64 | 128 | 256 | 1024));
            p[50] = TargetSys; p[51] = TargetComp; p[52] = MavConst.MAV_FRAME_BODY_OFFSET_NED;
            Send(MavMsg.SET_POSITION_TARGET_LOCAL_NED, p);
        }

        public void Dispose()
        {
            heartbeatTimer?.Dispose();
            heartbeatTimer = null;
            transport?.Dispose();
            transport = null;
        }
    }
}
