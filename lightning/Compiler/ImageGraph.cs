using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using lightningChunk;
using lightningUnit;
using lightningVM;

namespace lightningCompiler
{
    // A tiny JSON reader, for the IDE's image (the playground leaves
    // System.Text.Json out of its download).
    public class JsonNode
    {
        public enum Kind { Object, Array, String, Number, True, False, Null }
        public Kind Type;
        public string Text; // String, Number
        public List<KeyValuePair<string, JsonNode>> Fields; // Object, in order
        public List<JsonNode> Items; // Array

        public JsonNode Get(string p_key)
        {
            if (Fields == null) return null;
            foreach (KeyValuePair<string, JsonNode> f in Fields)
                if (f.Key == p_key) return f.Value;
            return null;
        }
    }

    public static class Json
    {
        public static JsonNode Parse(string p_text)
        {
            int i = 0;
            JsonNode n = Value(p_text, ref i);
            Skip(p_text, ref i);
            if (i != p_text.Length) throw new FormatException("JSON: text after the value");
            return n;
        }

        static void Skip(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\n' || s[i] == '\r' || s[i] == '\t')) i++;
        }

        static JsonNode Value(string s, ref int i)
        {
            Skip(s, ref i);
            if (i >= s.Length) throw new FormatException("JSON: unexpected end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                JsonNode o = new JsonNode { Type = JsonNode.Kind.Object, Fields = new List<KeyValuePair<string, JsonNode>>() };
                Skip(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return o; }
                while (true)
                {
                    Skip(s, ref i);
                    string key = Str(s, ref i);
                    Skip(s, ref i);
                    if (i >= s.Length || s[i] != ':') throw new FormatException("JSON: ':' expected");
                    i++;
                    o.Fields.Add(new KeyValuePair<string, JsonNode>(key, Value(s, ref i)));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == '}') { i++; return o; }
                    throw new FormatException("JSON: ',' or '}' expected");
                }
            }
            if (c == '[')
            {
                i++;
                JsonNode a = new JsonNode { Type = JsonNode.Kind.Array, Items = new List<JsonNode>() };
                Skip(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return a; }
                while (true)
                {
                    a.Items.Add(Value(s, ref i));
                    Skip(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    if (i < s.Length && s[i] == ']') { i++; return a; }
                    throw new FormatException("JSON: ',' or ']' expected");
                }
            }
            if (c == '"') return new JsonNode { Type = JsonNode.Kind.String, Text = Str(s, ref i) };
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return new JsonNode { Type = JsonNode.Kind.True }; }
            if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return new JsonNode { Type = JsonNode.Kind.False }; }
            if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return new JsonNode { Type = JsonNode.Kind.Null }; }
            int start = i;
            while (i < s.Length && ("+-.eE".IndexOf(s[i]) >= 0 || char.IsDigit(s[i]))) i++;
            if (i == start) throw new FormatException("JSON: value expected");
            return new JsonNode { Type = JsonNode.Kind.Number, Text = s.Substring(start, i - start) };
        }

        static string Str(string s, ref int i)
        {
            if (i >= s.Length || s[i] != '"') throw new FormatException("JSON: string expected");
            i++;
            StringBuilder b = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("JSON: unterminated string");
                char c = s[i++];
                if (c == '"') return b.ToString();
                if (c != '\\') { b.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("JSON: bad escape");
                char e = s[i++];
                switch (e)
                {
                    case '"': b.Append('"'); break;
                    case '\\': b.Append('\\'); break;
                    case '/': b.Append('/'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'n': b.Append('\n'); break;
                    case 'r': b.Append('\r'); break;
                    case 't': b.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("JSON: bad escape");
                        b.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException("JSON: bad escape");
                }
            }
        }

        public static void Quote(StringBuilder p_out, string p_text)
        {
            p_out.Append('"');
            foreach (char c in p_text ?? "")
            {
                switch (c)
                {
                    case '"': p_out.Append("\\\""); break;
                    case '\\': p_out.Append("\\\\"); break;
                    case '\n': p_out.Append("\\n"); break;
                    case '\r': p_out.Append("\\r"); break;
                    case '\t': p_out.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                            p_out.Append("\\u").Append(((int)c).ToString("x4"));
                        else
                            p_out.Append(c);
                        break;
                }
            }
            p_out.Append('"');
        }
    }

    // The image's values as a graph, in JSON:
    //   {"nos": [node, ...], "globais": {name: value}, "mostra": {name: text}}
    // A value is {"i": "12"} (an integer, as text), {"f": "0.5"} (a float, or
    // "NaN", "Infinity", "-Infinity"), {"b": true}, {"s": "text"}, {"n": 0}
    // (void), {"fn": key} (a function), {"p": name} (a prelude intrinsic),
    // {"pt": name} (a prelude table) or {"r": k} (node k). A node is
    // {"t": {"l": [values], "m": [[key, value], ...], "x": value or null}} (a
    // table: its list, its map, its prototype), {"c": {"fn": key, "u": [k,
    // ...]}} (a closure and its upvalues' nodes) or {"u": value} (an
    // upvalue). "mostra" is a short text for each value, for the IDE's list.
    public static class Graph
    {
        class Unsupported : Exception { public Unsupported(string m) : base(m) { } }

        public static string Save(Dictionary<string, Unit> p_values, Dictionary<FunctionUnit, string> p_keys, Chunk p_chunk)
        {
            Register(p_chunk);
            List<string> nodes = new List<string>();
            Dictionary<object, int> seen = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            StringBuilder globals = new StringBuilder("{");
            StringBuilder shown = new StringBuilder("{");
            bool first = true;
            foreach (KeyValuePair<string, Unit> g in p_values)
            {
                int checkpoint = nodes.Count;
                string value;
                try
                {
                    value = Value(g.Value, nodes, seen, p_keys, 0);
                }
                catch (Unsupported)
                {
                    // leave this variable out, and whatever it added
                    nodes.RemoveRange(checkpoint, nodes.Count - checkpoint);
                    List<object> drop = new List<object>();
                    foreach (KeyValuePair<object, int> s in seen) if (s.Value >= checkpoint) drop.Add(s.Key);
                    foreach (object o in drop) seen.Remove(o);
                    continue;
                }
                if (!first) { globals.Append(','); shown.Append(','); }
                first = false;
                Json.Quote(globals, g.Key); globals.Append(':').Append(value);
                Json.Quote(shown, g.Key); shown.Append(':'); Json.Quote(shown, Show(g.Value));
            }
            StringBuilder o2 = new StringBuilder("{\"nos\":[");
            for (int i = 0; i < nodes.Count; i++) { if (i > 0) o2.Append(','); o2.Append(nodes[i]); }
            o2.Append("],\"globais\":").Append(globals).Append("},\"mostra\":").Append(shown).Append("}}");
            prelude_tables = null;
            return o2.ToString();
        }

        static string Value(Unit p_value, List<string> p_nodes, Dictionary<object, int> p_seen, Dictionary<FunctionUnit, string> p_keys, int p_depth)
        {
            if (p_depth > 500) throw new Unsupported("too deep");
            StringBuilder b = new StringBuilder();
            switch (p_value.UnitType)
            {
                case UnitType.Integer:
                    b.Append("{\"i\":\"").Append(p_value.integerValue.ToString(CultureInfo.InvariantCulture)).Append("\"}");
                    return b.ToString();
                case UnitType.Float:
                    {
                        double d = p_value.floatValue;
                        string text = double.IsNaN(d) ? "NaN" : double.IsPositiveInfinity(d) ? "Infinity" : double.IsNegativeInfinity(d) ? "-Infinity" : d.ToString("R", CultureInfo.InvariantCulture);
                        b.Append("{\"f\":"); Json.Quote(b, text); b.Append('}');
                        return b.ToString();
                    }
                case UnitType.Boolean:
                    return p_value.boolValue ? "{\"b\":true}" : "{\"b\":false}";
                case UnitType.Void:
                    return "{\"n\":0}";
                case UnitType.String:
                    b.Append("{\"s\":"); Json.Quote(b, p_value.ToString()); b.Append('}');
                    return b.ToString();
                case UnitType.Function:
                    {
                        FunctionUnit f = (FunctionUnit)p_value.heapUnitValue;
                        if (!p_keys.TryGetValue(f, out string key)) throw new Unsupported("function");
                        b.Append("{\"fn\":"); Json.Quote(b, key); b.Append('}');
                        return b.ToString();
                    }
                case UnitType.Intrinsic:
                    b.Append("{\"p\":"); Json.Quote(b, ((IntrinsicUnit)p_value.heapUnitValue).Name); b.Append('}');
                    return b.ToString();
                case UnitType.Table:
                case UnitType.Closure:
                    {
                        object o = p_value.heapUnitValue;
                        if (p_seen.TryGetValue(o, out int k))
                            return "{\"r\":" + k + "}";
                        if (o is TableUnit pt && PreludeTable(pt) is string ptname)
                        {
                            b.Append("{\"pt\":"); Json.Quote(b, ptname); b.Append('}');
                            return b.ToString();
                        }
                        int index = p_nodes.Count;
                        p_nodes.Add(null);
                        p_seen[o] = index;
                        p_nodes[index] = o is TableUnit t ? Table(t, p_nodes, p_seen, p_keys, p_depth) : Closure((ClosureUnit)o, p_nodes, p_seen, p_keys, p_depth);
                        return "{\"r\":" + index + "}";
                    }
                default:
                    throw new Unsupported(p_value.UnitType.ToString());
            }
        }

        static string Table(TableUnit p_table, List<string> p_nodes, Dictionary<object, int> p_seen, Dictionary<FunctionUnit, string> p_keys, int p_depth)
        {
            StringBuilder b = new StringBuilder("{\"t\":{\"l\":[");
            if (p_table.Elements != null)
                for (int i = 0; i < p_table.Elements.Count; i++)
                {
                    if (i > 0) b.Append(',');
                    b.Append(Value(p_table.Elements[i], p_nodes, p_seen, p_keys, p_depth + 1));
                }
            b.Append("],\"m\":[");
            if (p_table.Map != null)
            {
                bool first = true;
                foreach (KeyValuePair<Unit, Unit> e in p_table.Map)
                {
                    if (!first) b.Append(',');
                    first = false;
                    b.Append('[').Append(Value(e.Key, p_nodes, p_seen, p_keys, p_depth + 1)).Append(',')
                     .Append(Value(e.Value, p_nodes, p_seen, p_keys, p_depth + 1)).Append(']');
                }
            }
            b.Append("],\"x\":");
            if (p_table.ExtensionTable == null) b.Append("null");
            else b.Append(Value(new Unit(p_table.ExtensionTable), p_nodes, p_seen, p_keys, p_depth + 1));
            return b.Append("}}").ToString();
        }

        static string Closure(ClosureUnit p_closure, List<string> p_nodes, Dictionary<object, int> p_seen, Dictionary<FunctionUnit, string> p_keys, int p_depth)
        {
            if (!p_keys.TryGetValue(p_closure.Function, out string key)) throw new Unsupported("closure");
            StringBuilder b = new StringBuilder("{\"c\":{\"fn\":");
            Json.Quote(b, key);
            b.Append(",\"u\":[");
            for (int i = 0; i < p_closure.UpValues.Count; i++)
            {
                UpValueUnit u = p_closure.UpValues[i];
                if (i > 0) b.Append(',');
                if (!p_seen.TryGetValue(u, out int k))
                {
                    k = p_nodes.Count;
                    p_nodes.Add(null);
                    p_seen[u] = k;
                    p_nodes[k] = "{\"u\":" + Value(u.UpValue, p_nodes, p_seen, p_keys, p_depth + 1) + "}";
                }
                b.Append(k);
            }
            return b.Append("]}}").ToString();
        }

        [ThreadStatic] static Dictionary<TableUnit, string> prelude_tables;
        static string PreludeTable(TableUnit p_table)
        {
            if (ReferenceEquals(p_table, TableUnit.ClassMethodTable)) return "table";
            if (ReferenceEquals(p_table, StringUnit.ClassMethodTable)) return "string";
            return prelude_tables != null && prelude_tables.TryGetValue(p_table, out string n) ? n : null;
        }

        // the prelude tables of the chunk being saved, so that a variable that
        // holds one (var m = math) is kept as a reference to it
        static void Register(Chunk p_chunk)
        {
            prelude_tables = new Dictionary<TableUnit, string>(ReferenceEqualityComparer.Instance);
            foreach (KeyValuePair<string, TableUnit> t in p_chunk.Prelude.tables)
                prelude_tables[t.Value] = t.Key;
        }

        // a short text for the IDE's list
        public static string Show(Unit p_value)
        {
            string literal = Image.Literal(p_value, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
            if (literal != null && literal.Length <= 120)
                return literal;
            switch (p_value.UnitType)
            {
                case UnitType.Table:
                    {
                        TableUnit t = (TableUnit)p_value.heapUnitValue;
                        string what = t.ElementsSize > 0 && t.MapSize == 0 ? "lista com " + t.ElementsSize + (t.ElementsSize == 1 ? " item" : " itens")
                            : "tabela com " + t.Size + (t.Size == 1 ? " item" : " itens");
                        return t.ExtensionTable != null ? what + ", com protótipo" : what;
                    }
                case UnitType.Closure:
                    return "closure de " + Pretty(((ClosureUnit)p_value.heapUnitValue).Function.Name);
                case UnitType.Function:
                    return "função " + Pretty(((FunctionUnit)p_value.heapUnitValue).Name);
                default:
                    return literal != null ? literal.Substring(0, 117) + "…" : p_value.ToString();
            }
        }

        static string Pretty(string p_name)
        {
            return p_name.StartsWith("lambda@") ? "função anônima" : p_name;
        }

        // ---- putting the values back

        public static void Restore(JsonNode p_state, Chunk p_chunk, VM p_vm, List<string> p_globals, Dictionary<string, FunctionUnit> p_functions)
        {
            JsonNode globals = p_state.Get("globais");
            JsonNode nodes_json = p_state.Get("nos");
            if (globals == null || globals.Type != JsonNode.Kind.Object) return;
            List<JsonNode> nodes = nodes_json != null && nodes_json.Items != null ? nodes_json.Items : new List<JsonNode>();
            Dictionary<string, Unit> prelude_intrinsics = new Dictionary<string, Unit>();
            foreach (IntrinsicUnit i in p_chunk.Prelude.intrinsics) prelude_intrinsics[i.Name] = new Unit(i);

            // which nodes can be made: every function they name exists now and
            // every node they point to can be made too
            int n = nodes.Count;
            bool[] bad = new bool[n];
            List<int>[] refs = new List<int>[n];
            for (int k = 0; k < n; k++)
            {
                refs[k] = new List<int>();
                if (!NodeOk(nodes[k], refs[k], p_functions, prelude_intrinsics, p_chunk, n)) bad[k] = true;
            }
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int k = 0; k < n; k++)
                    if (!bad[k])
                        foreach (int r in refs[k])
                            if (bad[r]) { bad[k] = true; changed = true; break; }
            }

            // make the objects, then fill them (a table can hold itself)
            object[] made = new object[n];
            for (int k = 0; k < n; k++)
            {
                if (bad[k]) continue;
                JsonNode node = nodes[k];
                if (node.Get("t") != null) made[k] = new TableUnit(new List<Unit>(), new Dictionary<Unit, Unit>(UnitKeyComparer.Instance));
                else if (node.Get("u") != null) made[k] = UpValueUnit.Closed(new Unit(UnitType.Void));
                else if (node.Get("c") is JsonNode c) made[k] = new ClosureUnit(p_functions[c.Get("fn").Text], new List<UpValueUnit>());
            }
            Unit Make(JsonNode p_v) => MakeValue(p_v, made, p_functions, prelude_intrinsics, p_chunk);
            for (int k = 0; k < n; k++)
            {
                if (bad[k]) continue;
                JsonNode node = nodes[k];
                if (node.Get("t") is JsonNode t)
                {
                    TableUnit table = (TableUnit)made[k];
                    foreach (JsonNode item in t.Get("l").Items) table.Elements.Add(Make(item));
                    foreach (JsonNode pair in t.Get("m").Items) table.Map[Make(pair.Items[0])] = Make(pair.Items[1]);
                    JsonNode x = t.Get("x");
                    if (x != null && x.Type != JsonNode.Kind.Null)
                    {
                        Unit proto = Make(x);
                        if (proto.UnitType == UnitType.Table) table.ExtensionTable = (TableUnit)proto.heapUnitValue;
                    }
                }
                else if (node.Get("u") is JsonNode u)
                    ((UpValueUnit)made[k]).UpValue = Make(u);
                else if (node.Get("c") is JsonNode c)
                    foreach (JsonNode r in c.Get("u").Items)
                        ((ClosureUnit)made[k]).UpValues.Add((UpValueUnit)made[int.Parse(r.Text, CultureInfo.InvariantCulture)]);
            }

            Dictionary<string, Operand> addresses = p_chunk.GlobalVariablesAddresses;
            foreach (KeyValuePair<string, JsonNode> g in globals.Fields)
            {
                if (!p_globals.Contains(g.Key) || !addresses.TryGetValue(g.Key, out Operand address)) continue;
                List<int> r = new List<int>();
                if (!ValueOk(g.Value, r, p_functions, prelude_intrinsics, p_chunk, n)) continue;
                bool any_bad = false;
                foreach (int k in r) if (bad[k]) any_bad = true;
                if (any_bad) continue;
                p_vm.SetGlobal(address, Make(g.Value));
            }
        }

        static bool NodeOk(JsonNode p_node, List<int> p_refs, Dictionary<string, FunctionUnit> p_functions, Dictionary<string, Unit> p_intrinsics, Chunk p_chunk, int p_n)
        {
            if (p_node == null || p_node.Type != JsonNode.Kind.Object) return false;
            if (p_node.Get("t") is JsonNode t)
            {
                JsonNode l = t.Get("l"), m = t.Get("m"), x = t.Get("x");
                if (l == null || l.Items == null || m == null || m.Items == null) return false;
                foreach (JsonNode i in l.Items) if (!ValueOk(i, p_refs, p_functions, p_intrinsics, p_chunk, p_n)) return false;
                foreach (JsonNode p in m.Items)
                    if (p.Items == null || p.Items.Count != 2 || !ValueOk(p.Items[0], p_refs, p_functions, p_intrinsics, p_chunk, p_n) || !ValueOk(p.Items[1], p_refs, p_functions, p_intrinsics, p_chunk, p_n)) return false;
                if (x != null && x.Type != JsonNode.Kind.Null && !ValueOk(x, p_refs, p_functions, p_intrinsics, p_chunk, p_n)) return false;
                return true;
            }
            if (p_node.Get("u") is JsonNode u) return ValueOk(u, p_refs, p_functions, p_intrinsics, p_chunk, p_n);
            if (p_node.Get("c") is JsonNode c)
            {
                JsonNode fn = c.Get("fn"), ups = c.Get("u");
                if (fn == null || fn.Type != JsonNode.Kind.String || !p_functions.ContainsKey(fn.Text) || ups == null || ups.Items == null) return false;
                foreach (JsonNode r in ups.Items)
                {
                    if (r.Type != JsonNode.Kind.Number || !int.TryParse(r.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) || k < 0 || k >= p_n) return false;
                    p_refs.Add(k);
                }
                return true;
            }
            return false;
        }

        static bool ValueOk(JsonNode p_v, List<int> p_refs, Dictionary<string, FunctionUnit> p_functions, Dictionary<string, Unit> p_intrinsics, Chunk p_chunk, int p_n)
        {
            if (p_v == null || p_v.Type != JsonNode.Kind.Object || p_v.Fields.Count != 1) return false;
            KeyValuePair<string, JsonNode> f = p_v.Fields[0];
            switch (f.Key)
            {
                case "i": return f.Value.Type == JsonNode.Kind.String && long.TryParse(f.Value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _);
                case "f": return f.Value.Type == JsonNode.Kind.String && (f.Value.Text == "NaN" || f.Value.Text == "Infinity" || f.Value.Text == "-Infinity" || double.TryParse(f.Value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
                case "b": return f.Value.Type == JsonNode.Kind.True || f.Value.Type == JsonNode.Kind.False;
                case "s": return f.Value.Type == JsonNode.Kind.String;
                case "n": return true;
                case "fn": return f.Value.Type == JsonNode.Kind.String && p_functions.ContainsKey(f.Value.Text);
                case "p": return f.Value.Type == JsonNode.Kind.String && p_intrinsics.ContainsKey(f.Value.Text);
                case "pt": return f.Value.Type == JsonNode.Kind.String && (f.Value.Text == "table" || f.Value.Text == "string" || p_chunk.Prelude.tables.ContainsKey(f.Value.Text));
                case "r":
                    if (f.Value.Type != JsonNode.Kind.Number || !int.TryParse(f.Value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int k) || k < 0 || k >= p_n) return false;
                    p_refs.Add(k);
                    return true;
                default: return false;
            }
        }

        static Unit MakeValue(JsonNode p_v, object[] p_made, Dictionary<string, FunctionUnit> p_functions, Dictionary<string, Unit> p_intrinsics, Chunk p_chunk)
        {
            KeyValuePair<string, JsonNode> f = p_v.Fields[0];
            switch (f.Key)
            {
                case "i": return new Unit((Integer)long.Parse(f.Value.Text, NumberStyles.Integer, CultureInfo.InvariantCulture));
                case "f":
                    {
                        double d = f.Value.Text == "NaN" ? double.NaN : f.Value.Text == "Infinity" ? double.PositiveInfinity : f.Value.Text == "-Infinity" ? double.NegativeInfinity : double.Parse(f.Value.Text, NumberStyles.Float, CultureInfo.InvariantCulture);
                        return new Unit((Float)d);
                    }
                case "b": return new Unit(f.Value.Type == JsonNode.Kind.True);
                case "s": return new Unit(f.Value.Text);
                case "n": return new Unit(UnitType.Void);
                case "fn": return new Unit(p_functions[f.Value.Text]);
                case "p": return p_intrinsics[f.Value.Text];
                case "pt":
                    if (f.Value.Text == "table") return new Unit(TableUnit.ClassMethodTable);
                    if (f.Value.Text == "string") return new Unit(StringUnit.ClassMethodTable);
                    return new Unit(p_chunk.Prelude.tables[f.Value.Text]);
                default:
                    return new Unit((HeapUnit)p_made[int.Parse(f.Value.Text, CultureInfo.InvariantCulture)]);
            }
        }
    }
}
