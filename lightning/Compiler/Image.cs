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
    // Each run compiles the definitions, then sets the variables to the
    // values the image keeps (so a run sees what the last one left), then
    // runs the snippet from the workspace; afterwards the values are read
    // back. Values that can be written as Celeste literals are kept:
    // integers, floats, strings, booleans, and lists and tables of those
    // (tables with string, integer or name keys). Functions are kept as
    // their definitions; other values (closures, tables with a prototype,
    // cycles) go back to what the definitions give them.
    public static class Image
    {
        public class Result
        {
            public bool Ok;
            public string Error = "";
            public string Value = "";
            // global variable -> its value as a Celeste literal (only the
            // ones that can be written)
            public Dictionary<string, string> State = new Dictionary<string, string>();
            // the definitions' globals, in order, with what each holds
            // ("função", "variável")
            public List<KeyValuePair<string, string>> Names = new List<KeyValuePair<string, string>>();
        }

        // Compiles and runs; p_beforeRun gets the chunk before the VM starts
        // (the playground attaches its wasm functions there).
        public static Result Run(string p_definitions, Dictionary<string, string> p_state, string p_snippet, Action<Chunk> p_beforeRun = null)
        {
            Result result = new Result();
            Chunk defs = Compile(p_definitions ?? "", "imagem", out string error);
            if (defs == null)
            {
                result.Error = "nas definições: " + error;
                return result;
            }
            List<string> globals = Globals(defs);

            // the program: definitions, the kept values, the snippet
            StringBuilder program = new StringBuilder(p_definitions ?? "");
            program.Append('\n');
            if (p_state != null)
                foreach (string name in globals)
                    if (p_state.TryGetValue(name, out string literal) && IsFunction(defs, name) == false)
                        program.Append(name).Append(" = ").Append(literal).Append('\n');
            int before_snippet = CountLines(program.ToString());
            program.Append(p_snippet ?? "").Append('\n');

            Chunk chunk = Compile(program.ToString(), "imagem", out error);
            if (chunk == null)
                error = Relative(error, before_snippet);
            if (chunk == null)
            {
                // a kept value that no longer fits the definitions: run without them
                StringBuilder plain = new StringBuilder(p_definitions ?? "");
                plain.Append('\n').Append(p_snippet ?? "").Append('\n');
                chunk = Compile(plain.ToString(), "imagem", out string plain_error);
                if (chunk == null)
                {
                    result.Error = "na área de trabalho: " + error;
                    return result;
                }
            }
            p_beforeRun?.Invoke(chunk);
            VM vm = new VM(chunk);
            ResultUnit run = vm.ProtectedRun();
            if (run.E != null)
                result.Error = run.E.Message;
            else
            {
                result.Ok = true;
                result.Value = run.HasValue ? run.Value.ToString() : "";
            }
            // what the variables hold now
            Dictionary<string, Operand> addresses = chunk.GlobalVariablesAddresses;
            foreach (string name in globals)
            {
                if (!addresses.TryGetValue(name, out Operand address))
                    continue;
                bool function = IsFunction(defs, name);
                result.Names.Add(new KeyValuePair<string, string>(name, function ? "função" : "variável"));
                if (function)
                    continue;
                Unit value;
                try { value = vm.JitGlobal(address); }
                catch (Exception) { continue; }
                string literal = Literal(value, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
                if (literal != null)
                    result.State[name] = literal;
            }
            return result;
        }

        // the program's own globals (after the prelude's), in declaration order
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
            Compiler compiler = new Compiler(program, p_name, Prelude.GetPrelude());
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
