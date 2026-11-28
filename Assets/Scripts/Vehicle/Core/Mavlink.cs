using System;
using System.Collections.Generic;
using System.Text;

namespace VrCommand.Vehicle
{
    public struct MavPacket
    {
        public int Version;
        public byte Seq, SysId, CompId;
        public uint MsgId;
        public byte[] Payload;
    }

    public static class MavCrc
    {
        public static ushort Accumulate(byte b, ushort crc)
        {
            byte tmp = (byte)(b ^ (byte)(crc & 0xff));
            tmp ^= (byte)(tmp << 4);
            return (ushort)((crc >> 8) ^ (tmp << 8) ^ (tmp << 3) ^ (tmp >> 4));
        }

        public static ushort Compute(byte[] buf, int offset, int count, ushort crc = 0xffff)
        {
            for (int i = 0; i < count; i++) crc = Accumulate(buf[offset + i], crc);
            return crc;
        }
    }

    public static class MavMsg
    {
        public const uint HEARTBEAT = 0, SYS_STATUS = 1, SET_MODE = 11, GPS_RAW_INT = 24, ATTITUDE = 30,
            GLOBAL_POSITION_INT = 33, REQUEST_DATA_STREAM = 66, VFR_HUD = 74, COMMAND_LONG = 76,
            COMMAND_ACK = 77, SET_POSITION_TARGET_LOCAL_NED = 84, EXTENDED_SYS_STATE = 245, STATUSTEXT = 253;

        public static bool TryGet(uint id, out byte crcExtra, out int len)
        {
            if (MavCrcTable.All.TryGetValue(id, out var v)) { crcExtra = v.crcExtra; len = v.len; return true; }
            crcExtra = 0; len = 0; return false;
        }
    }

    public class MavParser
    {
        readonly List<byte> buf = new List<byte>(512);
        public int CrcErrors { get; private set; }
        public int Packets { get; private set; }

        public void Feed(byte[] data, int offset, int count, List<MavPacket> output)
        {
            for (int i = 0; i < count; i++) buf.Add(data[offset + i]);
            while (TryExtract(out var p, out bool consumed))
                if (p.HasValue) output.Add(p.Value);
                else if (!consumed) break;
        }

        bool TryExtract(out MavPacket? packet, out bool consumed)
        {
            packet = null; consumed = false;
            int start = buf.FindIndex(b => b == 0xFD || b == 0xFE);
            if (start < 0) { buf.Clear(); return false; }
            if (start > 0) buf.RemoveRange(0, start);
            if (buf.Count < 2) return false;
            bool v2 = buf[0] == 0xFD;
            int len = buf[1];
            int header = v2 ? 10 : 6;
            if (buf.Count < header) return false;
            bool signed = v2 && (buf[2] & 0x01) != 0;
            int total = header + len + 2 + (signed ? 13 : 0);
            if (buf.Count < total) return false;

            uint msgId = v2 ? (uint)(buf[7] | (buf[8] << 8) | (buf[9] << 16)) : buf[5];
            consumed = true;
            if (!MavMsg.TryGet(msgId, out byte extra, out int fullLen))
            {
                buf.RemoveAt(0);
                return true;
            }
            var frame = buf.GetRange(0, header + len + 2).ToArray();
            ushort crc = MavCrc.Compute(frame, 1, header - 1 + len);
            crc = MavCrc.Accumulate(extra, crc);
            ushort got = (ushort)(frame[header + len] | (frame[header + len + 1] << 8));
            if (crc != got)
            {
                CrcErrors++;
                buf.RemoveAt(0);
                return true;
            }
            var payload = new byte[Math.Max(len, fullLen)];
            Array.Copy(frame, header, payload, 0, len);
            packet = new MavPacket
            {
                Version = v2 ? 2 : 1,
                Seq = frame[v2 ? 4 : 2],
                SysId = frame[v2 ? 5 : 3],
                CompId = frame[v2 ? 6 : 4],
                MsgId = msgId,
                Payload = payload,
            };
            Packets++;
            buf.RemoveRange(0, total);
            return true;
        }
    }

    public class MavEncoder
    {
        public byte SysId = 255, CompId = 190;
        byte seq;

        public byte[] Encode(uint msgId, byte[] payload)
        {
            if (!MavMsg.TryGet(msgId, out byte extra, out _)) throw new ArgumentException("Bilinmeyen mesaj " + msgId);
            int len = payload.Length;
            while (len > 1 && payload[len - 1] == 0) len--;
            var f = new byte[10 + len + 2];
            f[0] = 0xFD; f[1] = (byte)len; f[2] = 0; f[3] = 0; f[4] = seq++;
            f[5] = SysId; f[6] = CompId;
            f[7] = (byte)msgId; f[8] = (byte)(msgId >> 8); f[9] = (byte)(msgId >> 16);
            Array.Copy(payload, 0, f, 10, len);
            ushort crc = MavCrc.Compute(f, 1, 9 + len);
            crc = MavCrc.Accumulate(extra, crc);
            f[10 + len] = (byte)crc; f[11 + len] = (byte)(crc >> 8);
            return f;
        }
    }

    public static class Le
    {
        public static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        public static int I32(byte[] b, int o) => (int)U32(b, o);
        public static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        public static short I16(byte[] b, int o) => (short)U16(b, o);
        public static float F32(byte[] b, int o) => BitConverter.ToSingle(BitConverter.IsLittleEndian ? b : Rev(b, o, 4), BitConverter.IsLittleEndian ? o : 0);
        static byte[] Rev(byte[] b, int o, int n) { var r = new byte[n]; for (int i = 0; i < n; i++) r[i] = b[o + n - 1 - i]; return r; }

        public static void Put(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        public static void Put(byte[] b, int o, ushort v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); }
        public static void Put(byte[] b, int o, float v)
        {
            var x = BitConverter.GetBytes(v);
            if (!BitConverter.IsLittleEndian) Array.Reverse(x);
            Array.Copy(x, 0, b, o, 4);
        }

        public static string Str(byte[] b, int o, int n)
        {
            int end = o;
            while (end < o + n && b[end] != 0) end++;
            return Encoding.UTF8.GetString(b, o, end - o);
        }
    }

    public static class MavConst
    {
        public const byte MAV_TYPE_GCS = 6, MAV_AUTOPILOT_INVALID = 8, MAV_AUTOPILOT_ARDUPILOTMEGA = 3;
        public const byte MAV_MODE_FLAG_SAFETY_ARMED = 128, MAV_MODE_FLAG_CUSTOM_MODE_ENABLED = 1;
        public const ushort MAV_CMD_NAV_RETURN_TO_LAUNCH = 20, MAV_CMD_NAV_LAND = 21, MAV_CMD_NAV_TAKEOFF = 22,
            MAV_CMD_DO_SET_MODE = 176, MAV_CMD_COMPONENT_ARM_DISARM = 400, MAV_CMD_SET_MESSAGE_INTERVAL = 511;
        public const byte MAV_FRAME_BODY_OFFSET_NED = 9;

        public static string ResultName(byte r) => r switch
        {
            0 => "kabul edildi", 1 => "geçici olarak reddedildi", 2 => "reddedildi", 3 => "desteklenmiyor",
            4 => "başarısız", 5 => "sürüyor", 6 => "iptal edildi", _ => "sonuç " + r,
        };

        public static string CommandName(ushort c) => c switch
        {
            MAV_CMD_NAV_RETURN_TO_LAUNCH => "RTL", MAV_CMD_NAV_LAND => "LAND", MAV_CMD_NAV_TAKEOFF => "TAKEOFF",
            MAV_CMD_DO_SET_MODE => "SET_MODE", MAV_CMD_COMPONENT_ARM_DISARM => "ARM/DISARM",
            MAV_CMD_SET_MESSAGE_INTERVAL => "SET_MESSAGE_INTERVAL", 11 => "SET_MODE (mesaj)", _ => "CMD " + c,
        };
    }
}
