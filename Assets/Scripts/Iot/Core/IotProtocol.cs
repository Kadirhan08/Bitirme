using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace VrCommand.Iot
{
    public static class IotProtocol
    {
        public const string Magic = "VRC1";
        public const int DefaultHubPort = 4200;
        public const int DefaultDevicePort = 4210;
        public const int DefaultHeartbeatMs = 2000;

        public const string TDiscover = "discover";
        public const string THub = "hub";
        public const string TRegister = "register";
        public const string TRegAck = "reg_ack";
        public const string THeartbeat = "hb";
        public const string THbAck = "hb_ack";
        public const string TUnknown = "unknown";
        public const string TCommand = "cmd";
        public const string TAck = "ack";
        public const string TState = "state";
        public const string TBye = "bye";

        public static string Sign(string key, string json)
        {
            if (string.IsNullOrEmpty(key)) return "-";
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(key)))
            {
                var mac = h.ComputeHash(Encoding.UTF8.GetBytes(json));
                var sb = new StringBuilder(64);
                foreach (var b in mac) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        public static byte[] Frame(string key, Dictionary<string, object> msg)
        {
            string json = MiniJson.Serialize(msg);
            return Encoding.UTF8.GetBytes(Magic + " " + Sign(key, json) + "\n" + json);
        }

        public enum UnframeResult { Ok, BadFormat, BadSignature, Unsigned }

        public static UnframeResult Unframe(byte[] data, int len, string key, bool requireKey, out Dictionary<string, object> msg)
        {
            msg = null;
            string s;
            try { s = Encoding.UTF8.GetString(data, 0, len); } catch { return UnframeResult.BadFormat; }
            int nl = s.IndexOf('\n');
            if (nl < 0 || !s.StartsWith(Magic + " ", StringComparison.Ordinal)) return UnframeResult.BadFormat;
            string sig = s.Substring(Magic.Length + 1, nl - Magic.Length - 1).Trim();
            string json = s.Substring(nl + 1);
            bool keyed = !string.IsNullOrEmpty(key);
            if (sig == "-")
            {
                if (keyed && requireKey) return UnframeResult.Unsigned;
            }
            else if (keyed)
            {
                if (!FixedEquals(sig.ToLowerInvariant(), Sign(key, json))) return UnframeResult.BadSignature;
            }
            else if (requireKey) return UnframeResult.Unsigned;
            try { msg = MiniJson.ParseObject(json); }
            catch { return UnframeResult.BadFormat; }
            return UnframeResult.Ok;
        }

        static bool FixedEquals(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }

    public enum IotCommandType { Button, Toggle, Slider, Enum }

    public class IotCommandSpec
    {
        public string Id = "";
        public string Label = "";
        public IotCommandType Type = IotCommandType.Button;
        public double Min = 0, Max = 100, Step = 1;
        public string Unit = "";
        public List<string> Options = new List<string>();

        public static IotCommandSpec FromJson(Dictionary<string, object> d, out string error)
        {
            error = null;
            var c = new IotCommandSpec { Id = d.Str("id"), Label = d.Str("label"), Unit = d.Str("unit") };
            if (string.IsNullOrWhiteSpace(c.Id)) { error = "komutta 'id' yok"; return null; }
            if (string.IsNullOrWhiteSpace(c.Label)) c.Label = c.Id;
            switch (d.Str("type", "button").ToLowerInvariant())
            {
                case "button": c.Type = IotCommandType.Button; break;
                case "toggle": c.Type = IotCommandType.Toggle; break;
                case "slider":
                    c.Type = IotCommandType.Slider;
                    c.Min = d.Num("min", 0); c.Max = d.Num("max", 100); c.Step = d.Num("step", 1);
                    if (!(c.Max > c.Min)) { error = c.Id + ": max > min olmalı"; return null; }
                    if (!(c.Step > 0)) c.Step = (c.Max - c.Min) / 10.0;
                    break;
                case "enum":
                    c.Type = IotCommandType.Enum;
                    var opts = d.Arr("options");
                    if (opts != null) foreach (var o in opts) if (o != null) c.Options.Add(Convert.ToString(o, CultureInfo.InvariantCulture));
                    if (c.Options.Count == 0) { error = c.Id + ": enum için 'options' boş"; return null; }
                    break;
                default: error = c.Id + ": bilinmeyen tür " + d.Str("type"); return null;
            }
            return c;
        }

        public Dictionary<string, object> ToJson()
        {
            var d = new Dictionary<string, object> { ["id"] = Id, ["label"] = Label, ["type"] = Type.ToString().ToLowerInvariant() };
            if (Type == IotCommandType.Slider) { d["min"] = Min; d["max"] = Max; d["step"] = Step; }
            if (Type == IotCommandType.Enum) d["options"] = new List<object>(Options);
            if (!string.IsNullOrEmpty(Unit)) d["unit"] = Unit;
            return d;
        }

        public bool Normalize(object value, out object normalized, out string error)
        {
            normalized = null; error = null;
            switch (Type)
            {
                case IotCommandType.Button: return true;
                case IotCommandType.Toggle:
                    if (value is bool b) { normalized = b; return true; }
                    if (value is string s && bool.TryParse(s, out b)) { normalized = b; return true; }
                    error = Id + ": true/false bekleniyordu"; return false;
                case IotCommandType.Slider:
                    double x;
                    try { x = Convert.ToDouble(value, CultureInfo.InvariantCulture); }
                    catch { error = Id + ": sayı bekleniyordu"; return false; }
                    if (double.IsNaN(x)) { error = Id + ": sayı bekleniyordu"; return false; }
                    x = Math.Round((x - Min) / Step) * Step + Min;
                    normalized = Math.Max(Min, Math.Min(Max, Math.Round(x, 6)));
                    return true;
                case IotCommandType.Enum:
                    string v = Convert.ToString(value, CultureInfo.InvariantCulture);
                    foreach (var o in Options) if (o == v) { normalized = o; return true; }
                    error = Id + ": '" + v + "' seçeneklerde yok"; return false;
            }
            error = "bilinmeyen tür"; return false;
        }

        public string Format(object value)
        {
            switch (Type)
            {
                case IotCommandType.Toggle: return value is bool b ? (b ? "AÇIK" : "KAPALI") : "?";
                case IotCommandType.Slider:
                    if (!(value is double d)) return "?";
                    string n = Step >= 1 && Math.Abs(d - Math.Round(d)) < 1e-9 ? d.ToString("0", CultureInfo.InvariantCulture) : d.ToString("0.##", CultureInfo.InvariantCulture);
                    return string.IsNullOrEmpty(Unit) ? n : n + " " + Unit;
                case IotCommandType.Enum: return value == null ? "?" : Convert.ToString(value, CultureInfo.InvariantCulture);
                default: return "";
            }
        }
    }
}
