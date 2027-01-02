using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace NJFLab.Viewer
{
    /// <summary>
    /// JSON of any shape, because JsonUtility only does classes that are known beforehand. An object is a Dictionary, a list is a List,
    /// and the rest is a string, double, bool or null.
    /// </summary>
    public static class Json
    {
        public static Dictionary<string, object> Of(params (string Name, object Value)[] parts) => parts.ToDictionary(p => p.Name, p => p.Value);

        /// <summary>A part of an object, or null if it isn't there or something else.</summary>
        public static T Get<T>(this object from, string name) where T : class => from is Dictionary<string, object> o && o.TryGetValue(name, out object v) ? v as T : null;

        public static string Write(object value)
        {
            var to = new StringBuilder();
            Write(to, value);
            return to.ToString();
        }

        static void Write(StringBuilder to, object value)
        {
            bool first = true;
            void Next() { if (!first) to.Append(','); first = false; }
            switch (value)
            {
                case null: to.Append("null"); break;
                case bool b: to.Append(b ? "true" : "false"); break;
                case string s: Text(to, s); break;
                case Dictionary<string, object> o:
                    to.Append('{');
                    foreach (var part in o) { Next(); Text(to, part.Key); to.Append(':'); Write(to, part.Value); }
                    to.Append('}');
                    break;
                case System.Collections.IEnumerable l:
                    to.Append('[');
                    foreach (object part in l) { Next(); Write(to, part); }
                    to.Append(']');
                    break;
                case IConvertible n:
                    double d = value is float f ? Math.Round(f, 4) : n.ToDouble(CultureInfo.InvariantCulture);
                    to.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture));
                    break;
                default: throw new ArgumentException($"{value.GetType().Name} can't be JSON");
            }
        }

        static void Text(StringBuilder to, string s)
        {
            to.Append('"');
            foreach (char c in s)
                if (c == '"' || c == '\\') to.Append('\\').Append(c);
                else if (c < ' ') to.Append("\\u").Append(((int)c).ToString("x4"));
                else to.Append(c);
            to.Append('"');
        }

        public static object Read(string text)
        {
            int at = 0;
            object value = Value(text, ref at, 0);
            Space(text, ref at);
            return at == text.Length ? value : throw Wrong(at);
        }

        static FormatException Wrong(int at) => new($"This isn't JSON, at place {at}");
        static void Space(string s, ref int at) { while (at < s.Length && char.IsWhiteSpace(s[at])) at++; }
        static bool Is(string s, ref int at, string word)
        {
            if (string.CompareOrdinal(s, at, word, 0, word.Length) != 0) return false;
            at += word.Length;
            return true;
        }

        static object Value(string s, ref int at, int deep)
        {
            Space(s, ref at);
            if (at >= s.Length || deep > 100) throw Wrong(at);
            if (s[at] == '"') return String(s, ref at);
            if (Is(s, ref at, "true")) return true;
            if (Is(s, ref at, "false")) return false;
            if (Is(s, ref at, "null")) return null;
            if (s[at] == '{' || s[at] == '[')
            {
                bool named = s[at++] == '{';
                string end = named ? "}" : "]";
                var o = new Dictionary<string, object>();
                var l = new List<object>();
                Space(s, ref at);
                if (Is(s, ref at, end)) return named ? o : l;
                while (true)
                {
                    if (named)
                    {
                        Space(s, ref at);
                        string name = String(s, ref at);
                        Space(s, ref at);
                        if (!Is(s, ref at, ":")) throw Wrong(at);
                        o[name] = Value(s, ref at, deep + 1);
                    }
                    else l.Add(Value(s, ref at, deep + 1));
                    Space(s, ref at);
                    if (Is(s, ref at, end)) return named ? o : l;
                    if (!Is(s, ref at, ",")) throw Wrong(at);
                }
            }
            int from = at;
            while (at < s.Length && (char.IsDigit(s[at]) || "+-.eE".IndexOf(s[at]) >= 0)) at++;
            return double.TryParse(s.Substring(from, at - from), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : throw Wrong(from);
        }

        static string String(string s, ref int at)
        {
            if (!Is(s, ref at, "\"")) throw Wrong(at);
            var made = new StringBuilder();
            for (; at < s.Length; at++)
            {
                char c = s[at];
                if (c == '"') { at++; return made.ToString(); }
                if (c != '\\') { made.Append(c); continue; }
                if (++at >= s.Length) break;
                int known = "nrtbf".IndexOf(s[at]);
                if (known >= 0) made.Append("\n\r\t\b\f"[known]);
                else if (s[at] != 'u') made.Append(s[at]);
                else
                {
                    if (at + 4 >= s.Length || !ushort.TryParse(s.Substring(at + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code)) throw Wrong(at);
                    made.Append((char)code);
                    at += 4;
                }
            }
            throw Wrong(at);
        }
    }
}
