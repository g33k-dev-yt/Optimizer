using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Optimizer
{
    /// <summary>
    /// Tiny dependency-free JSON reader/writer. Objects become Dictionary&lt;string, object&gt;,
    /// arrays List&lt;object&gt;, numbers double, plus string / bool / null.
    /// </summary>
    public static class MiniJson
    {
        public const int MaxDepth = 24;

        // ---------------------------------------------------------------- writing

        public static string Quote(string s)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('"');
            if (s != null)
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string FormatBool(bool b) { return b ? "true" : "false"; }

        public static string FormatNumber(double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) return "0";
            if (d == Math.Floor(d) && Math.Abs(d) < 1e15) return ((long)d).ToString(CultureInfo.InvariantCulture);
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        // ---------------------------------------------------------------- reading

        public static bool TryParse(string text, out object value, out string error)
        {
            value = null;
            error = "";
            if (text == null) { error = "Empty input"; return false; }
            int i = 0;
            try
            {
                SkipWs(text, ref i);
                if (i >= text.Length) { error = "Empty input"; return false; }
                value = ParseValue(text, ref i, 0);
                SkipWs(text, ref i);
                if (i < text.Length) { error = "Unexpected characters after the JSON value"; return false; }
                return true;
            }
            catch (FormatException ex)
            {
                error = ex.Message;
                value = null;
                return false;
            }
        }

        static void SkipWs(string t, ref int i)
        {
            while (i < t.Length)
            {
                char c = t[i];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\uFEFF') i++;
                else break;
            }
        }

        static object ParseValue(string t, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("JSON is nested too deeply");
            SkipWs(t, ref i);
            if (i >= t.Length) throw new FormatException("Unexpected end of JSON");
            char c = t[i];
            if (c == '{') return ParseObject(t, ref i, depth + 1);
            if (c == '[') return ParseArray(t, ref i, depth + 1);
            if (c == '"') return ParseString(t, ref i);
            if (c == 't')
            {
                Expect(t, ref i, "true");
                return true;
            }
            if (c == 'f')
            {
                Expect(t, ref i, "false");
                return false;
            }
            if (c == 'n')
            {
                Expect(t, ref i, "null");
                return null;
            }
            return ParseNumber(t, ref i);
        }

        static void Expect(string t, ref int i, string word)
        {
            if (i + word.Length > t.Length || string.CompareOrdinal(t, i, word, 0, word.Length) != 0)
                throw new FormatException("Invalid value in JSON");
            i += word.Length;
        }

        static Dictionary<string, object> ParseObject(string t, ref int i, int depth)
        {
            Dictionary<string, object> map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++; // {
            SkipWs(t, ref i);
            if (i < t.Length && t[i] == '}') { i++; return map; }
            while (true)
            {
                SkipWs(t, ref i);
                if (i >= t.Length || t[i] != '"') throw new FormatException("Expected a property name in JSON");
                string key = ParseString(t, ref i);
                SkipWs(t, ref i);
                if (i >= t.Length || t[i] != ':') throw new FormatException("Expected ':' in JSON");
                i++;
                object v = ParseValue(t, ref i, depth);
                map[key] = v;
                SkipWs(t, ref i);
                if (i >= t.Length) throw new FormatException("Unexpected end of JSON object");
                if (t[i] == ',') { i++; continue; }
                if (t[i] == '}') { i++; return map; }
                throw new FormatException("Expected ',' or '}' in JSON");
            }
        }

        static List<object> ParseArray(string t, ref int i, int depth)
        {
            List<object> list = new List<object>();
            i++; // [
            SkipWs(t, ref i);
            if (i < t.Length && t[i] == ']') { i++; return list; }
            while (true)
            {
                list.Add(ParseValue(t, ref i, depth));
                SkipWs(t, ref i);
                if (i >= t.Length) throw new FormatException("Unexpected end of JSON array");
                if (t[i] == ',') { i++; continue; }
                if (t[i] == ']') { i++; return list; }
                throw new FormatException("Expected ',' or ']' in JSON");
            }
        }

        static string ParseString(string t, ref int i)
        {
            StringBuilder sb = new StringBuilder();
            i++; // opening quote
            while (i < t.Length)
            {
                char c = t[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= t.Length) break;
                char e = t[i++];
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
                        if (i + 4 > t.Length) throw new FormatException("Bad \\u escape in JSON");
                        int code;
                        if (!int.TryParse(t.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                            throw new FormatException("Bad \\u escape in JSON");
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default:
                        throw new FormatException("Unknown escape in JSON string");
                }
            }
            throw new FormatException("Unterminated string in JSON");
        }

        static double ParseNumber(string t, ref int i)
        {
            int start = i;
            if (i < t.Length && (t[i] == '-' || t[i] == '+')) i++;
            while (i < t.Length)
            {
                char c = t[i];
                if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') i++;
                else break;
            }
            if (i == start) throw new FormatException("Invalid value in JSON");
            string s = t.Substring(start, i - start);
            double d;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("Invalid number in JSON: " + s);
            return d;
        }

        // ---------------------------------------------------------------- convenience

        public static bool TryGetObject(object value, string key, out Dictionary<string, object> map)
        {
            map = null;
            Dictionary<string, object> root = value as Dictionary<string, object>;
            if (root == null) return false;
            object o;
            if (!root.TryGetValue(key, out o)) return false;
            map = o as Dictionary<string, object>;
            return map != null;
        }

        public static string AsString(object value)
        {
            if (value == null) return null;
            if (value is string) return (string)value;
            if (value is bool) return ((bool)value) ? "true" : "false";
            if (value is double) return FormatNumber((double)value);
            return null;
        }
    }
}
