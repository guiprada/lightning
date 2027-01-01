using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using lightningAST;
using lightningChunk;
using lightningPrelude;
using lightningUnit;
using lightningVM;

namespace lightningCompiler
{
    // An image, in the Smalltalk sense, for the browser IDE: the program's
    // definitions (functions and global variables, as source, in order) and
    // the values its global variables hold, kept between runs.
    //
    // Each run compiles the definitions and runs them, puts back the values
    // the image keeps (so a run sees what the last one left), runs the
    // snippet from the workspace, and reads the values back.
    //
    // The values are kept as a graph (see Graph below), so a table that two
    // variables share stays one table, a table can hold itself, and closures
    // keep their captured variables: a counter made by a function that
    // returns a closure goes on counting in the next run. A function is kept
    // as a reference to its definition: a global function by its name, a
    // lambda by where it is in its definition, so editing that definition
    // drops the closures made from the old text (the variable then gets
    // what the definitions give it). Values of other kinds (Option, Result,
    // tasks, wrapped .NET objects, the prelude's own tables) are not kept.
    public static class Image
    {
        public class Result
        {
            public bool Ok;
            public string Error = "";
            public string Value = "";
            // the state, as JSON: {"nos": [...], "globais": {name: value},
            // "mostra": {name: short text}} (see Graph)
            public string State = "{\"nos\":[],\"globais\":{},\"mostra\":{}}";
            // the definitions' globals, in order, with what each holds
            // ("função", "variável")
            public List<KeyValuePair<string, string>> Names = new List<KeyValuePair<string, string>>();
        }

        const string RestoreName = "__imagem_restaura";

        // p_definitions: each definition's source, in order. p_state: the JSON
        // a previous run gave (Result.State), or null. p_beforeRun gets the
        // chunk before the VM starts (the playground attaches its wasm
        // functions there).
        public static Result Run(List<string> p_definitions, string p_state, string p_snippet, Action<Chunk> p_beforeRun = null)
        {
            Result result = new Result();
            p_definitions ??= new List<string>();
            string all = string.Join("\n", p_definitions);
            Chunk defs = Compile(all, "imagem", Library(null), out string error);
            if (defs == null)
            {
                result.Error = "nas definições: " + error;
                return result;
            }
            List<string> globals = Globals(defs);
            // the variables, which the image keeps (a function comes from its definition)
            List<string> variables = globals.FindAll(g => !IsFunction(defs, g));

            // where each definition starts in the program (1-based lines), so a
            // lambda's key does not change when another definition does
            List<int> starts = new List<int>();
            List<string> hashes = new List<string>();
            int line = 1;
            foreach (string d in p_definitions)
            {
                starts.Add(line);
                hashes.Add(Hash(d));
                line += CountLines(d) + 1;
            }

            // the program: definitions, the call that puts the kept values
            // back, the snippet
            string program = all + "\n" + RestoreName + "()\n";
            int before_snippet = CountLines(program);
            program += (p_snippet ?? "") + "\n";

            JsonNode state = null;
            if (!string.IsNullOrWhiteSpace(p_state))
            {
                try { state = Json.Parse(p_state); }
                catch (FormatException) { state = null; }
            }
            Chunk chunk = null;
            Unit Restore(VM p_vm)
            {
                if (state != null)
                    Graph.Restore(state, chunk, p_vm, variables, Functions(chunk, starts, hashes));
                return new Unit(UnitType.Void);
            }
            chunk = Compile(program, "imagem", Library(Restore), out error);
            if (chunk == null)
            {
                result.Error = "na área de trabalho: " + Relative(error, before_snippet);
                return result;
            }
            p_beforeRun?.Invoke(chunk);
            VM vm = new VM(chunk);
            ResultUnit run = vm.ProtectedRun();
            if (run.E != null)
                result.Error = Relative(run.E.Message, before_snippet);
            else
            {
                result.Ok = true;
                result.Value = run.HasValue ? run.Value.ToString() : "";
            }
            // what the variables hold now
            Dictionary<string, Operand> addresses = chunk.GlobalVariablesAddresses;
            Dictionary<string, Unit> values = new Dictionary<string, Unit>();
            foreach (string name in globals)
            {
                if (!addresses.TryGetValue(name, out Operand address))
                    continue;
                bool function = IsFunction(defs, name);
                result.Names.Add(new KeyValuePair<string, string>(name, function ? "função" : "variável"));
                if (function)
                    continue;
                try { values[name] = vm.JitGlobal(address); }
                catch (Exception) { }
            }
            result.State = Graph.Save(values, FunctionKeys(chunk, starts, hashes), chunk);
            return result;
        }

        static Library Library(Func<VM, Unit> p_restore)
        {
            Library lib = Prelude.GetPrelude();
            // always there, so the definitions compile to the same addresses
            lib.intrinsics.Add(new IntrinsicUnit(RestoreName, p_restore ?? (vm => new Unit(UnitType.Void)), 0));
            return lib;
        }

        // FNV-1a of a definition's text
        static string Hash(string p_text)
        {
            uint h = 2166136261;
            foreach (char c in p_text) { h ^= c; h *= 16777619; }
            return h.ToString("x8");
        }

        // a function's key: "f:name" for a named function, "l:<hash of its
        // definition>:<line in it>,<column>" for a lambda
        static string Key(FunctionUnit p_function, List<int> p_starts, List<string> p_hashes)
        {
            string name = p_function.Name;
            if (!name.StartsWith("lambda@"))
                return "f:" + name;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(name, @"\((\d+),(\d+)\)$");
            if (!m.Success)
                return null;
            int line = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            for (int i = p_starts.Count - 1; i >= 0; i--)
                if (line >= p_starts[i])
                    return "l:" + p_hashes[i] + ":" + (line - p_starts[i]) + "," + m.Groups[2].Value;
            return null;
        }

        static Dictionary<FunctionUnit, string> FunctionKeys(Chunk p_chunk, List<int> p_starts, List<string> p_hashes)
        {
            Dictionary<FunctionUnit, string> keys = new Dictionary<FunctionUnit, string>(ReferenceEqualityComparer.Instance);
            foreach (Unit d in p_chunk.GetData)
            {
                // a lambda that captures is kept in the data as a closure template
                FunctionUnit f = d.UnitType == UnitType.Function ? (FunctionUnit)d.heapUnitValue
                    : d.UnitType == UnitType.Closure ? ((ClosureUnit)d.heapUnitValue).Function : null;
                if (f == null) continue;
                string k = Key(f, p_starts, p_hashes);
                if (k != null) keys[f] = k;
            }
            return keys;
        }

        static Dictionary<string, FunctionUnit> Functions(Chunk p_chunk, List<int> p_starts, List<string> p_hashes)
        {
            Dictionary<string, FunctionUnit> functions = new Dictionary<string, FunctionUnit>();
            foreach (KeyValuePair<FunctionUnit, string> f in FunctionKeys(p_chunk, p_starts, p_hashes))
                functions.TryAdd(f.Value, f.Key);
            return functions;
        }

        static int CountLines(string p_text)
        {
            int n = 0;
            foreach (char c in p_text)
                if (c == '\n') n++;
            return n;
        }

        // positions in the snippet, counted from its own first line
        static string Relative(string p_error, int p_offset)
        {
            if (p_error == null)
                return null;
            return System.Text.RegularExpressions.Regex.Replace(p_error, @"\((\d+),(\d+)\)", m =>
            {
                int line = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                return line > p_offset ? "(linha " + (line - p_offset) + ", coluna " + m.Groups[2].Value + ")" : m.Value;
            });
        }

        // the program's own globals (after the prelude's), in declaration order
        static List<string> Globals(Chunk p_chunk)
        {
            int prelude = p_chunk.Prelude.intrinsics.Count + p_chunk.Prelude.tables.Count;
            List<KeyValuePair<string, Operand>> own = new List<KeyValuePair<string, Operand>>();
            foreach (KeyValuePair<string, Operand> g in p_chunk.GlobalVariablesAddresses)
                if (g.Value >= prelude)
                    own.Add(g);
            own.Sort((a, b) => a.Value.CompareTo(b.Value));
            List<string> names = new List<string>();
            foreach (KeyValuePair<string, Operand> g in own)
                names.Add(g.Key);
            return names;
        }

        static bool IsFunction(Chunk p_chunk, string p_name)
        {
            foreach (Unit d in p_chunk.GetData)
                if ((d.UnitType == UnitType.Function && ((FunctionUnit)d.heapUnitValue).Name == p_name) ||
                    (d.UnitType == UnitType.Closure && ((ClosureUnit)d.heapUnitValue).Function.Name == p_name))
                    return true;
            return false;
        }

        // A Celeste literal that gives back p_value, or null when there is none.
        public static string Literal(Unit p_value, int p_depth, HashSet<object> p_seen)
        {
            if (p_depth > 32)
                return null;
            switch (p_value.UnitType)
            {
                case UnitType.Integer:
                    if (p_value.integerValue == long.MinValue)
                        return "(-9223372036854775807 - 1)";
                    return p_value.integerValue.ToString(CultureInfo.InvariantCulture);
                case UnitType.Float:
                    {
                        double d = p_value.floatValue;
                        if (double.IsNaN(d) || double.IsInfinity(d))
                            return null;
                        string text = d.ToString("R", CultureInfo.InvariantCulture);
                        if (text.Contains("E"))
                            return null;
                        if (!text.Contains("."))
                            text += ".0";
                        return text.StartsWith("-") ? "(" + text + ")" : text;
                    }
                case UnitType.Boolean:
                    return p_value.boolValue ? "true" : "false";
                case UnitType.String:
                    return Quote(p_value.ToString());
                case UnitType.Table:
                    {
                        TableUnit table = (TableUnit)p_value.heapUnitValue;
                        if (table.ExtensionTable != null || !p_seen.Add(table))
                            return null;
                        try
                        {
                            bool has_list = table.ElementsSize > 0, has_map = table.MapSize > 0;
                            if (has_list && has_map)
                                return null;
                            StringBuilder s = new StringBuilder("[");
                            if (has_map)
                            {
                                bool first = true;
                                foreach (KeyValuePair<Unit, Unit> entry in table.Map)
                                {
                                    string key;
                                    if (entry.Key.UnitType == UnitType.String) key = Quote(entry.Key.ToString());
                                    else if (entry.Key.UnitType == UnitType.Integer && entry.Key.integerValue >= 0) key = entry.Key.integerValue.ToString(CultureInfo.InvariantCulture);
                                    else return null;
                                    string value = Literal(entry.Value, p_depth + 1, p_seen);
                                    if (value == null) return null;
                                    if (!first) s.Append(", ");
                                    s.Append(key).Append(": ").Append(value);
                                    first = false;
                                }
                            }
                            else if (has_list)
                            {
                                for (int i = 0; i < table.Elements.Count; i++)
                                {
                                    string value = Literal(table.Elements[i], p_depth + 1, p_seen);
                                    if (value == null) return null;
                                    if (i > 0) s.Append(", ");
                                    s.Append(value);
                                }
                            }
                            else
                                return "[]";
                            return s.Append(']').ToString();
                        }
                        finally
                        {
                            p_seen.Remove(table);
                        }
                    }
                default:
                    return null;
            }
        }

        static string Quote(string p_text)
        {
            StringBuilder s = new StringBuilder("\"");
            foreach (char c in p_text)
            {
                switch (c)
                {
                    case '\\': s.Append("\\\\"); break;
                    case '"': s.Append("\\\""); break;
                    case '\n': s.Append("\\n"); break;
                    case '\r': s.Append("\\r"); break;
                    case '\t': s.Append("\\t"); break;
                    default: s.Append(c); break;
                }
            }
            return s.Append('"').ToString();
        }

        public static Chunk Compile(string p_source, string p_name, out string p_error)
        {
            return Compile(p_source, p_name, Prelude.GetPrelude(), out p_error);
        }

        public static Chunk Compile(string p_source, string p_name, Library p_library, out string p_error)
        {
            p_error = null;
            Scanner scanner = new Scanner(p_source, p_name);
            List<Token> tokens = scanner.Tokens;
            if (!scanner.HasScanned)
            {
                p_error = "Scanner Error! " + string.Join("; ", scanner.Errors);
                return null;
            }
            Parser parser = new Parser(tokens, p_name);
            Node program = parser.ParsedTree;
            if (!parser.HasParsed)
            {
                p_error = "Parser Error! " + string.Join("; ", parser.Errors);
                return null;
            }
            Compiler compiler = new Compiler(program, p_name, p_library);
            Chunk chunk = compiler.Chunk;
            if (chunk == null || !compiler.HasChunked)
            {
                p_error = "Compiler Error! " + string.Join("; ", compiler.Errors);
                return null;
            }
            return chunk;
        }
    }
}
