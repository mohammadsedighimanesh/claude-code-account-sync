// Small strict JSON reader/writer. No third-party code.
// It exists (instead of JavaScriptSerializer) because the tool must detect duplicate keys,
// keep exact raw tokens, and reject anything that is not strict RFC 8259 JSON.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SidebarSync.Core
{
    public enum JType { Null, Bool, Number, String, Array, Object }

    public sealed class JsonFormatException : Exception
    {
        public JsonFormatException(string m) : base(m) { }
    }

    public sealed class JNode
    {
        public JType Type;
        public string Raw;                 // exact source text of this value
        public string Str;                 // decoded string value
        public bool Bool;
        public List<JNode> Items;
        public List<KeyValuePair<string, JNode>> Members;

        public JNode Get(string name)
        {
            if (Members == null) return null;
            foreach (var m in Members) if (string.Equals(m.Key, name, StringComparison.Ordinal)) return m.Value;
            return null;
        }
        public string GetString(string name) { var n = Get(name); return n != null && n.Type == JType.String ? n.Str : null; }
        public bool GetBool(string name) { var n = Get(name); return n != null && n.Type == JType.Bool && n.Bool; }
        public long? GetLong(string name) { var n = Get(name); return n == null ? null : n.AsLong(); }
        public long? AsLong()
        {
            long v;
            if (Type == JType.Number && long.TryParse(Raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v)) return v;
            return null;
        }
    }

    public static class Json
    {
        const int MaxDepth = 64;

        public static JNode Parse(string text)
        {
            var p = new Parser { S = text };
            p.Ws();
            var n = p.Value(0);
            p.Ws();
            if (p.I != text.Length) throw new JsonFormatException("trailing data at " + p.I);
            return n;
        }

        sealed class Parser
        {
            public string S; public int I;

            Exception Err(string m) { return new JsonFormatException(m + " at " + I); }
            public void Ws() { while (I < S.Length && (S[I] == ' ' || S[I] == '\t' || S[I] == '\r' || S[I] == '\n')) I++; }

            public JNode Value(int depth)
            {
                if (depth > MaxDepth) throw Err("nesting too deep");
                if (I >= S.Length) throw Err("unexpected end");
                int start = I;
                var n = new JNode();
                char c = S[I];
                if (c == '{')
                {
                    n.Type = JType.Object; n.Members = new List<KeyValuePair<string, JNode>>();
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    I++; Ws();
                    if (I < S.Length && S[I] == '}') I++;
                    else while (true)
                    {
                        Ws();
                        if (I >= S.Length || S[I] != '"') throw Err("expected key");
                        string k = Str();
                        if (!seen.Add(k)) throw Err("duplicate key");
                        Ws(); Expect(':'); Ws();
                        n.Members.Add(new KeyValuePair<string, JNode>(k, Value(depth + 1)));
                        Ws();
                        if (I < S.Length && S[I] == ',') { I++; continue; }
                        Expect('}'); break;
                    }
                }
                else if (c == '[')
                {
                    n.Type = JType.Array; n.Items = new List<JNode>();
                    I++; Ws();
                    if (I < S.Length && S[I] == ']') I++;
                    else while (true)
                    {
                        Ws(); n.Items.Add(Value(depth + 1)); Ws();
                        if (I < S.Length && S[I] == ',') { I++; continue; }
                        Expect(']'); break;
                    }
                }
                else if (c == '"') { n.Type = JType.String; n.Str = Str(); }
                else if (Lit("true")) { n.Type = JType.Bool; n.Bool = true; }
                else if (Lit("false")) { n.Type = JType.Bool; }
                else if (Lit("null")) { n.Type = JType.Null; }
                else { Num(); n.Type = JType.Number; }
                n.Raw = S.Substring(start, I - start);
                return n;
            }

            void Expect(char c) { if (I >= S.Length || S[I] != c) throw Err("expected '" + c + "'"); I++; }
            bool Lit(string w)
            {
                if (string.CompareOrdinal(S, I, w, 0, w.Length) != 0) return false;
                I += w.Length; return true;
            }
            bool Digit() { return I < S.Length && S[I] >= '0' && S[I] <= '9'; }
            void Digits() { if (!Digit()) throw Err("bad number"); while (Digit()) I++; }
            void Num()
            {
                if (S[I] == '-') I++;
                if (Digit() && S[I] == '0') I++; else Digits();
                if (I < S.Length && S[I] == '.') { I++; Digits(); }
                if (I < S.Length && (S[I] == 'e' || S[I] == 'E'))
                {
                    I++;
                    if (I < S.Length && (S[I] == '+' || S[I] == '-')) I++;
                    Digits();
                }
            }
            string Str()
            {
                I++;
                var b = new StringBuilder();
                while (true)
                {
                    if (I >= S.Length) throw Err("unterminated string");
                    char c = S[I++];
                    if (c == '"') return b.ToString();
                    if (c < 0x20) throw Err("control character in string");
                    if (c != '\\') { b.Append(c); continue; }
                    if (I >= S.Length) throw Err("bad escape");
                    c = S[I++];
                    switch (c)
                    {
                        case '"': case '\\': case '/': b.Append(c); break;
                        case 'b': b.Append('\b'); break;
                        case 'f': b.Append('\f'); break;
                        case 'n': b.Append('\n'); break;
                        case 'r': b.Append('\r'); break;
                        case 't': b.Append('\t'); break;
                        case 'u':
                            ushort u;
                            if (I + 4 > S.Length || !ushort.TryParse(S.Substring(I, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out u)) throw Err("bad \\u escape");
                            b.Append((char)u); I += 4; break;
                        default: throw Err("bad escape");
                    }
                }
            }
        }

        public static string Quote(string s)
        {
            if (s == null) return "null";
            var b = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') b.Append('\\').Append(c);
                else if (c < 0x20 || c == '\u2028' || c == '\u2029' || char.IsSurrogate(c)) b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            return b.Append('"').ToString();
        }

        // Builds an object from already-encoded values.
        public static string Object(IEnumerable<KeyValuePair<string, string>> members)
        {
            var b = new StringBuilder("{");
            foreach (var m in members)
            {
                if (b.Length > 1) b.Append(',');
                b.Append(Quote(m.Key)).Append(':').Append(m.Value);
            }
            return b.Append('}').ToString();
        }
        public static string Array(IEnumerable<string> encoded) { return "[" + string.Join(",", encoded) + "]"; }
        public static KeyValuePair<string, string> M(string k, string encoded) { return new KeyValuePair<string, string>(k, encoded); }
        public static string B(bool v) { return v ? "true" : "false"; }
        public static string L(long v) { return v.ToString(CultureInfo.InvariantCulture); }
    }
}
