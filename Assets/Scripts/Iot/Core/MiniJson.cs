using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace VrCommand.Iot
{
    public static class MiniJson
    {
        public static object Parse(string s)
        {
            var p = new Parser(s);
            p.Ws();
            var v = p.Value();
            p.Ws();
            if (p.i != s.Length) throw new FormatException("JSON sonunda fazladan karakter (konum " + p.i + ")");
            return v;
        }

        public static Dictionary<string, object> ParseObject(string s) =>
            Parse(s) as Dictionary<string, object> ?? throw new FormatException("JSON nesnesi bekleniyordu");

        class Parser
        {
            readonly string s;
            public int i;
            public Parser(string s) { this.s = s ?? throw new FormatException("boş JSON"); }

            public void Ws() { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
            char Peek() => i < s.Length ? s[i] : throw new FormatException("JSON beklenmedik sonda bitti");
            void Expect(char c) { if (Peek() != c) throw new FormatException($"'{c}' bekleniyordu (konum {i})"); i++; }

            public object Value()
            {
                char c = Peek();
                switch (c)
                {
                    case '{': return Obj();
                    case '[': return Arr();
                    case '"': return Str();
                    case 't': Word("true"); return true;
                    case 'f': Word("false"); return false;
                    case 'n': Word("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return Num();
                        throw new FormatException($"beklenmedik karakter '{c}' (konum {i})");
                }
            }

            void Word(string w)
            {
                if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) throw new FormatException($"'{w}' bekleniyordu (konum {i})");
                i += w.Length;
            }

            Dictionary<string, object> Obj()
            {
                Expect('{');
                var d = new Dictionary<string, object>();
                Ws();
                if (Peek() == '}') { i++; return d; }
                while (true)
                {
                    Ws();
                    string k = Str();
                    Ws(); Expect(':'); Ws();
                    d[k] = Value();
                    Ws();
                    if (Peek() == ',') { i++; continue; }
                    Expect('}');
                    return d;
                }
            }

            List<object> Arr()
            {
                Expect('[');
                var l = new List<object>();
                Ws();
                if (Peek() == ']') { i++; return l; }
                while (true)
                {
                    Ws();
                    l.Add(Value());
                    Ws();
                    if (Peek() == ',') { i++; continue; }
                    Expect(']');
                    return l;
                }
            }

            string Str()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Peek(); i++;
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }
                    char e = Peek(); i++;
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw new FormatException("yarım \\u kaçışı");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber));
                            i += 4;
                            break;
                        default: throw new FormatException($"geçersiz kaçış \\{e}");
                    }
                }
            }

            double Num()
            {
                int st = i;
                if (s[i] == '-') i++;
                while (i < s.Length && "0123456789.eE+-".IndexOf(s[i]) >= 0) i++;
                return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }

        public static string Serialize(object v)
        {
            var sb = new StringBuilder();
            Write(sb, v);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string str: WriteStr(sb, str); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: WriteNum(sb, d); break;
                case float f: WriteNum(sb, f); break;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case long n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case IDictionary<string, object> d:
                    sb.Append('{');
                    bool first = true;
                    foreach (var kv in d)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteStr(sb, kv.Key); sb.Append(':'); Write(sb, kv.Value);
                    }
                    sb.Append('}');
                    break;
                case IEnumerable e:
                    sb.Append('[');
                    bool f1 = true;
                    foreach (var x in e) { if (!f1) sb.Append(','); f1 = false; Write(sb, x); }
                    sb.Append(']');
                    break;
                default:
                    if (v is IConvertible c) WriteNum(sb, c.ToDouble(CultureInfo.InvariantCulture));
                    else WriteStr(sb, v.ToString());
                    break;
            }
        }

        static void WriteNum(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) { sb.Append("null"); return; }
            if (Math.Abs(d - Math.Round(d)) < 1e-9 && Math.Abs(d) < 1e15) sb.Append(((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture));
            else sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        static void WriteStr(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        public static string Str(this Dictionary<string, object> d, string k, string def = "") =>
            d != null && d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : def;

        public static double Num(this Dictionary<string, object> d, string k, double def = double.NaN) =>
            d != null && d.TryGetValue(k, out var v) && v is double x ? x : def;

        public static bool Bool(this Dictionary<string, object> d, string k, bool def = false) =>
            d != null && d.TryGetValue(k, out var v) && v is bool b ? b : def;

        public static Dictionary<string, object> Obj(this Dictionary<string, object> d, string k) =>
            d != null && d.TryGetValue(k, out var v) ? v as Dictionary<string, object> : null;

        public static List<object> Arr(this Dictionary<string, object> d, string k) =>
            d != null && d.TryGetValue(k, out var v) ? v as List<object> : null;
    }
}
